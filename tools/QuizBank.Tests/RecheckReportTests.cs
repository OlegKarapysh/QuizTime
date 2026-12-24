using System.Net;
using QuizBank.Checks;
using QuizBank.Links;
using QuizBank.Validation;

namespace QuizBank.Tests;

/// <summary>
/// The weekly re-check's report. It reads what run-checks and check-links print, so these tests feed it the real
/// tools' output wherever they can: a reworded message must fail here, not list a sound question for quarantine.
/// </summary>
public sealed class RecheckReportTests : IDisposable
{
    private const string RunUrl = "https://github.com/OlegKarapysh/QuizTime/actions/runs/1";
    private const string Url = "https://learn.microsoft.com/dotnet/api/system.string.intern?view=net-10.0";
    private const string ChecksOk = "PASS csharp-001: printed True\nrun-checks: OK, 1 check (1 run, 0 sql)\n";
    private const string LinksOk = "check-links: OK, 1 link in 1 question\n";
    private const string CheckFailed = "checks/csharp-001/check.cs: FAIL csharp-001: printed False; expected True\nrun-checks: 1 of 1 check failed (1 run, 0 sql)\n";

    private static readonly CheckJob Job = new("csharp-001", CheckKind.Run, TestRepo.CheckPath, NeedsDatabase: false);

    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    // Questions to quarantine

    [Fact]
    public async Task Question_with_a_failed_check_and_a_broken_link_is_listed_once()
    {
        _repo.Write(TestRepo.CheckPath, "Console.Error.WriteLine(\"FAIL csharp-001: printed False; expected True\");\nreturn 1;\n");
        using var notFound = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var (checksExit, checks) = await RunToolAsync("run-checks");
        var (linksExit, links) = await RunToolAsync("check-links", notFound);

        var report = await ReportAsync(checks, links);

        Assert.Equal((1, 1), (checksExit, linksExit));
        Assert.Equal(
            $"""
            The weekly re-check of `main` failed: [open the run]({RunUrl}).

            ## Questions to quarantine

            - [ ] `csharp-001` (draft): run-checks, check-links

            Confirm each failure first. Then fix the question, or set `status: quarantined` with `quarantine: {"{ reason, date }"}`.

            ## run-checks

            ```text
            checks/csharp-001/check.cs: FAIL csharp-001: printed False; expected True
            run-checks: 1 of 1 check failed (1 run, 0 sql)
            ```

            ## check-links

            ```text
            {TestRepo.QuestionPath}:{_repo.LineOf(TestRepo.QuestionPath, "url:")}:10: '{Url}' returned HTTP 404 Not Found.
            check-links: 1 broken of 1 link in 1 question
            ```

            Close this issue once everything in it is dealt with. While it's open, later runs that fail add a comment here.

            """,
            report);
    }

    [Fact]
    public async Task Quarantined_question_is_not_listed_again()
    {
        _repo.Replace(TestRepo.QuestionPath, "status: draft", "quarantine: { reason: Prints False since 10.0.2, date: 2026-11-02 }\nstatus: quarantined");

        var report = await ReportAsync(CheckFailed, LinksOk);

        Assert.Contains("## Questions to quarantine\n\nNone.\n", report);
        Assert.Contains("## Already quarantined\n\nStill failing; fix or retire them.\n\n- `csharp-001`: run-checks\n", report);
    }

    [Fact]
    public async Task Output_of_a_failing_sql_check_is_left_out()
    {
        var checks = "checks/csharp-001/check.sql:9:1: FAIL csharp-001: the output differs. The full output follows.\n" +
                     "    checks/csharp-002/check.sql: a value\nrun-checks: 1 of 1 check failed (0 run, 1 sql)\n";

        var report = await ReportAsync(checks, LinksOk);

        Assert.Contains("The full output follows.\nrun-checks: 1 of 1 check failed", report);
        Assert.DoesNotContain("csharp-002", report);
    }

    [Fact]
    public async Task Passing_tools_show_only_their_summary()
    {
        _repo.Write(TestRepo.CheckPath, "Console.WriteLine(\"PASS csharp-001: printed True\");\nreturn 0;\n");
        using var found = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html></html>") });
        var (_, checks) = await RunToolAsync("run-checks");
        var (_, links) = await RunToolAsync("check-links", found);

        var report = await ReportAsync(checks, links);

        Assert.Equal((ChecksOk, LinksOk), (checks, links));
        Assert.Contains("## Questions to quarantine\n\nNone.\n\n## run-checks\n\n```text\nrun-checks: OK, 1 check (1 run, 0 sql)\n```\n", report);
        Assert.Contains("## check-links\n\n```text\ncheck-links: OK, 1 link in 1 question\n```\n", report);
    }

    // Environment failures

    [Fact]
    public async Task Tool_that_exits_with_2_lists_no_questions()
    {
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: e");
        var (exitCode, checks) = await RunToolAsync("run-checks");

        var report = await ReportAsync(checks, LinksOk);

        Assert.Equal(2, exitCode);
        Assert.Contains("## Questions to quarantine\n\nNone.\n", report);
        Assert.Contains("\n- Every question: run-checks didn't finish.\n", report);
        Assert.Contains("## run-checks\n\n```text\ntools/validate reports 1 error; fix them first.\n```\n", report);
        Assert.Contains("## check-links\n\n```text\ncheck-links: OK, 1 link in 1 question\n```\n", report);
    }

    [Fact]
    public async Task Tool_that_did_not_build_lists_no_questions()
    {
        // dotnet run exits with 1 here, the same as for a failed check.
        var report = await ReportAsync("/repo/tools/QuizBank/Cli.cs(1,24): error CS0103: The name 'x' does not exist\n\nThe build failed. Fix the build errors and run again.\n", LinksOk);

        Assert.Contains("## Questions to quarantine\n\nNone.\n", report);
        Assert.Contains("\n- Every question: run-checks didn't finish.\n", report);
        Assert.Contains("The build failed. Fix the build errors and run again.\n```\n", report);
    }

    [Fact]
    public async Task Tool_stopped_before_its_summary_lists_no_questions()
    {
        var report = await ReportAsync(CheckFailed.Split('\n')[0] + "\n", LinksOk);

        Assert.Contains("## Questions to quarantine\n\nNone.\n", report);
        Assert.DoesNotContain("`csharp-001`", report);
    }

    [Fact]
    public async Task Tool_that_never_ran_is_reported()
    {
        var report = await ReportAsync(checks: null, LinksOk);

        Assert.Contains("\n- Every question: run-checks didn't finish.\n", report);
        Assert.Contains("## run-checks\n\n```text\n(no output)\n```\n", report);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Unreachable_page_is_no_reason_to_quarantine(HttpStatusCode status)
    {
        using var handler = new FakeHandler(_ => new HttpResponseMessage(status));
        var checker = new LinkChecker(handler, (_, _) => Task.CompletedTask);
        var error = Assert.Single((await checker.CheckAsync(_repo.Questions(), TestContext.Current.CancellationToken)).Errors);

        var report = await ReportAsync(ChecksOk, $"{error}\ncheck-links: 1 broken of 1 link in 1 question\n");

        AssertNotChecked(report, "check-links", error);
    }

    [Fact]
    public async Task Lost_database_connection_is_no_reason_to_quarantine()
    {
        _repo.UseSqlCheck("SELECT 1;\n-- --- expected ---\n-- ?column?\n-- 1\n-- --- end expected ---\n");
        var job = new CheckJob("csharp-001", CheckKind.Sql, TestRepo.SqlCheckPath, NeedsDatabase: true);
        var result = await SqlCheck.RunAsync(job, _repo.Root, "Host=127.0.0.1;Port=1;Username=x;Pooling=false", TestContext.Current.CancellationToken);
        var error = Assert.Single(result.Errors);

        var report = await ReportAsync($"{error}\nrun-checks: 1 of 1 check failed (0 run, 1 sql)\n", LinksOk);

        AssertNotChecked(report, "run-checks", error);
    }

    [Fact]
    public async Task Unreachable_NuGet_is_no_reason_to_quarantine()
    {
        var stdout = "/repo/checks/csharp-001/check.cs : error NU1301: Unable to load the service index for source https://api.nuget.org/v3/index.json.\n";
        var error = Assert.Single(DotnetCheck.Interpret(Job, new ProcessResult(1, stdout, "The build failed.", TimedOut: false)).Errors);

        var report = await ReportAsync($"{error}\nrun-checks: 1 of 1 check failed (1 run, 0 sql)\n", LinksOk);

        AssertNotChecked(report, "run-checks", error);
    }

    [Fact]
    public async Task Failed_check_counts_even_when_a_page_was_unreachable()
    {
        var links = $"{TestRepo.QuestionPath}:29:10: '{Url}' failed 9 times; the last attempt got HTTP 429 Too Many Requests.\ncheck-links: 1 broken of 1 link in 1 question\n";

        var report = await ReportAsync(CheckFailed, links);

        Assert.Contains("- [ ] `csharp-001` (draft): run-checks\n", report);
        Assert.Contains("\n- `csharp-001`: check-links\n", report);
    }

    // The issue text

    [Fact]
    public async Task Long_output_is_cut_to_fit_an_issue()
    {
        var line = $"{TestRepo.QuestionPath}:29:10: '{Url}' returned HTTP 404 Not Found.\n";
        var links = string.Concat(Enumerable.Repeat(line, 1000)) + "check-links: 1000 broken of 1000 links in 1 question\n";

        var report = await ReportAsync(CheckFailed, links);

        // GitHub refuses an issue or a comment above 65,536 characters.
        Assert.InRange(report.Length, 10_000, 40_000);
        Assert.Matches(@"\n\(\d+ more lines in the run's log\)\ncheck-links: 1000 broken of 1000 links in 1 question\n```\n", report);
    }

    [Fact]
    public async Task Backticks_in_the_output_do_not_end_the_code_block()
    {
        var checks = CheckFailed.Replace("printed False", "printed ```");

        var report = await ReportAsync(checks, LinksOk);

        Assert.Contains("````text\nchecks/csharp-001/check.cs: FAIL csharp-001: printed ```; expected True\nrun-checks: 1 of 1 check failed (1 run, 0 sql)\n````\n", report);
    }

    private static void AssertNotChecked(string report, string tool, Diagnostic error)
    {
        Assert.Contains("## Questions to quarantine\n\nNone.\n", report);
        Assert.Contains($"\n- `csharp-001`: {tool}\n", report);
        Assert.Contains($"\n{error}\n", report);
    }

    /// <summary>Runs a tool on the sample bank and returns what the workflow saves: stdout and stderr together.</summary>
    private async Task<(int ExitCode, string Output)> RunToolAsync(string tool, HttpMessageHandler? httpHandler = null)
    {
        var output = new StringWriter { NewLine = "\n" };
        var exitCode = await Cli.RunAsync([tool, "--root", _repo.Root], output, output, httpHandler, TestContext.Current.CancellationToken);
        return (exitCode, output.ToString());
    }

    private async Task<string> ReportAsync(string? checks, string? links)
    {
        if (checks is not null) _repo.Write("run-checks.txt", checks);
        if (links is not null) _repo.Write("check-links.txt", links);
        var stdout = new StringWriter { NewLine = "\n" };
        var stderr = new StringWriter { NewLine = "\n" };

        var exitCode = await Cli.RunAsync(
            ["recheck-report", "--root", _repo.Root, "--checks", Path.Combine(_repo.Root, "run-checks.txt"),
                "--links", Path.Combine(_repo.Root, "check-links.txt"), "--run-url", RunUrl],
            stdout, stderr, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((0, ""), (exitCode, stderr.ToString()));
        return stdout.ToString();
    }
}
