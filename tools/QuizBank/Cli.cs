using QuizBank.App;
using QuizBank.Checks;
using QuizBank.Links;
using QuizBank.Model;
using QuizBank.Recheck;
using QuizBank.Solving;
using QuizBank.Validation;

namespace QuizBank;

public static class Cli
{
    private const string Usage = """
        Usage: quizbank <command> [--root <repo-root>] [options]

        Commands:
          validate      Gate 1: check roadmaps, concepts and questions against the schemas, against each
                        other and against the lint rules.
                          --denylist <file>   Names that must not appear (default: private/denylist.txt).
          run-checks    Gate 2: run each question's check. Database checks get PostgreSQL 16 from
                        QUIZTIME_PG, or from a Docker container started for the run.
          check-links   Open every source link and check that the page and its anchor exist.
          solver-input  Gate 3: print what the blind solver may see of each question <id>: area, level,
                        targets, stem, code and options. Never the answer, explanation or sources.
          recheck-report
                        Turn the saved output of a run-checks and a check-links run into the weekly re-check's
                        issue text: the questions to quarantine, what wasn't checked, and the error lines.
                          --checks <file>     What run-checks printed, stderr included.
                          --links <file>      What check-links printed, stderr included.
                          --run-url <url>     The workflow run to link to.
          build-app-data
                        Write the roadmap app's JSON, one file per roadmap with its reviewed questions,
                        to app/data/reviewed/.
                          --preview           Add the verified questions and write to app/data/preview/,
                                              for trying the app locally. Never deployed.

          run-checks and check-links cover every question, or only:
                          <id>...                   these questions
                          --changed-since <git-ref> questions changed since the merge base with the ref
                                                    (all of them when the tools, build files or CI changed)

        Without --root, the repo root is the nearest directory at or above the current one
        that holds schema/question.schema.json.

        Exit codes: 0 passed, 1 found errors, 2 bad usage or environment, 130 cancelled (Ctrl+C).
        """;

    private sealed record Options(
        string Root, string? Denylist, string? ChangedSince, IReadOnlyList<string> Ids, RecheckInput? Recheck, bool Preview);

    /// <summary>What recheck-report reads: the files with the tools' output, and the run they come from.</summary>
    private sealed record RecheckInput(string Checks, string Links, string RunUrl);

    /// <param name="httpHandler">The link checker's HTTP handler; tests pass a fake one.</param>
    /// <param name="cancellationToken">Cancelled on Ctrl+C. The run stops, cleans up and exits with 130.</param>
    public static async Task<int> RunAsync(
        string[] args, TextWriter stdout, TextWriter stderr, HttpMessageHandler? httpHandler = null, CancellationToken cancellationToken = default)
    {
        if (args is ["-h" or "--help" or "help"])
        {
            await stdout.WriteLineAsync(Usage);
            return 0;
        }

        if (args is not [("validate" or "run-checks" or "check-links" or "solver-input" or "recheck-report" or "build-app-data") and var command, .. var rest])
            return UsageError(stderr, args is [] ? null : $"Unknown command '{args[0]}'.");

        if (rest.Any(arg => arg is "-h" or "--help"))
        {
            await stdout.WriteLineAsync(Usage);
            return 0;
        }

        var (options, error) = Parse(command, rest);
        if (options is null) return UsageError(stderr, error);

        try
        {
            return command switch
            {
                "validate" => Validate(options, stdout),
                "run-checks" => await RunChecksAsync(options, stdout, stderr, cancellationToken),
                "solver-input" => await SolverInputAsync(options, stdout, cancellationToken),
                "recheck-report" => await RecheckReportAsync(options, stdout, cancellationToken),
                "build-app-data" => await BuildAppDataAsync(options, stdout, cancellationToken),
                _ => await CheckLinksAsync(options, stdout, httpHandler, cancellationToken),
            };
        }
        catch (EnvironmentException e)
        {
            await stderr.WriteLineAsync(e.Message);
            return 2;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync($"{command}: cancelled.");
            return 130;
        }
    }

    private static (Options? Options, string? Error) Parse(string command, string[] rest)
    {
        string? root = null, denylist = null, changedSince = null, checks = null, links = null, runUrl = null;
        var preview = false;
        var ids = new List<string>();
        for (var i = 0; i < rest.Length; i++)
        {
            var hasValue = i + 1 < rest.Length && !string.IsNullOrWhiteSpace(rest[i + 1]);
            switch (rest[i])
            {
                case "--root":
                    if (!hasValue) return (null, "Option '--root' requires a value.");
                    root = rest[++i];
                    break;
                case "--denylist" when command == "validate":
                    if (!hasValue) return (null, "Option '--denylist' requires a value.");
                    denylist = Path.GetFullPath(rest[++i]);
                    break;
                case "--changed-since" when command is "run-checks" or "check-links":
                    if (!hasValue) return (null, "Option '--changed-since' requires a value.");
                    changedSince = rest[++i];
                    break;
                case "--checks" when command == "recheck-report":
                    if (!hasValue) return (null, "Option '--checks' requires a value.");
                    checks = rest[++i];
                    break;
                case "--links" when command == "recheck-report":
                    if (!hasValue) return (null, "Option '--links' requires a value.");
                    links = rest[++i];
                    break;
                case "--run-url" when command == "recheck-report":
                    if (!hasValue) return (null, "Option '--run-url' requires a value.");
                    runUrl = rest[++i];
                    break;
                case "--preview" when command == "build-app-data":
                    preview = true;
                    break;
                case var id when command is not ("validate" or "recheck-report" or "build-app-data") && !id.StartsWith('-'):
                    ids.Add(id);
                    break;
                default:
                    return (null, $"Unknown argument '{rest[i]}'.");
            }
        }

        if (changedSince is not null && ids.Count > 0) return (null, "Pass question ids or --changed-since, not both.");
        if (command == "solver-input" && ids.Count == 0) return (null, "Pass the ids of the questions to print.");

        var recheck = checks is not null && links is not null && runUrl is not null ? new RecheckInput(checks, links, runUrl) : null;
        if (command == "recheck-report" && recheck is null) return (null, "Pass --checks, --links and --run-url.");

        root = root is null ? RepoRoot.Find(Directory.GetCurrentDirectory()) : Path.GetFullPath(root);
        if (root is null || !RepoRoot.IsRoot(root))
            return (null, "Could not find the repo root (a directory with schema/question.schema.json). Pass --root.");

        return (new Options(root, denylist, changedSince, ids, recheck, preview), null);
    }

    private static int Validate(Options options, TextWriter stdout)
    {
        var report = BankValidator.Validate(options.Root, options.Denylist);
        foreach (var error in report.Errors) stdout.WriteLine(error);

        var counts = $"{Count(report.Roadmaps, "roadmap")} ({Count(report.Nodes, "node")}), " +
                     $"{Count(report.Concepts, "concept")}, {Count(report.Questions, "question")}";
        var denylist = report.DenylistChecked ? "" : "; no denylist found, so names were not checked";
        stdout.WriteLine(report.IsValid
            ? $"validate: OK, {counts}{denylist}"
            : $"validate: {Count(report.Errors.Count, "error")} in {counts}{denylist}");
        return report.IsValid ? 0 : 1;
    }

    private static async Task<int> RunChecksAsync(Options options, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        var jobs = CheckRunner.Jobs(options.Root, await SelectAsync(options, cancellationToken));
        if (jobs.Count == 0)
        {
            await stdout.WriteLineAsync("run-checks: OK, no checks selected");
            return 0;
        }

        await using var server = jobs.Any(job => job.NeedsDatabase) ? await PostgresServer.StartAsync(stderr, cancellationToken) : null;
        var results = await CheckRunner.RunAsync(options.Root, jobs, server, cancellationToken);

        foreach (var result in results)
        {
            if (result.Passed) await stdout.WriteLineAsync(result.PassLine);
            foreach (var error in result.Errors) await stdout.WriteLineAsync(error.ToString());
            foreach (var line in result.Output) await stdout.WriteLineAsync($"    {line}");
        }

        var failed = results.Count(r => !r.Passed);
        var kinds = $"{jobs.Count(j => j.Kind == CheckKind.Run)} run, {jobs.Count(j => j.Kind == CheckKind.Sql)} sql";
        await stdout.WriteLineAsync(failed == 0
            ? $"run-checks: OK, {Count(jobs.Count, "check")} ({kinds})"
            : $"run-checks: {failed} of {Count(jobs.Count, "check")} failed ({kinds})");
        return failed == 0 ? 0 : 1;
    }

    private static async Task<int> CheckLinksAsync(
        Options options, TextWriter stdout, HttpMessageHandler? httpHandler, CancellationToken cancellationToken)
    {
        var questions = (await SelectAsync(options, cancellationToken)).Where(q => q.Value.Status != QuestionStatus.Retired).ToList();

        using var defaultHandler = httpHandler is null ? LinkChecker.CreateDefaultHandler() : null;
        var report = await new LinkChecker(httpHandler ?? defaultHandler!).CheckAsync(questions, cancellationToken);
        foreach (var error in report.Errors) await stdout.WriteLineAsync(error.ToString());

        var counts = $"{Count(report.Links, "link")} in {Count(report.Questions, "question")}";
        await stdout.WriteLineAsync(report.IsValid
            ? $"check-links: OK, {counts}"
            : $"check-links: {report.Errors.Count} broken of {counts}");
        return report.IsValid ? 0 : 1;
    }

    private static async Task<int> SolverInputAsync(Options options, TextWriter stdout, CancellationToken cancellationToken)
    {
        var questions = await SelectAsync(options, cancellationToken);
        await stdout.WriteAsync(string.Join("\n", questions.Select(q => SolverInput.Render(q.Value))));
        return 0;
    }

    private static async Task<int> RecheckReportAsync(Options options, TextWriter stdout, CancellationToken cancellationToken)
    {
        var input = options.Recheck!;
        ToolOutput[] outputs =
        [
            ToolOutput.Parse("run-checks", await ReadOutputAsync(input.Checks, cancellationToken)),
            ToolOutput.Parse("check-links", await ReadOutputAsync(input.Links, cancellationToken)),
        ];

        // An invalid bank stops both tools, and the report has to say so instead of failing too. It names no questions
        // then, so it needs no statuses, and ids may not be unique.
        var bank = BankValidator.Validate(options.Root);
        var statuses = bank.IsValid ? bank.QuestionFiles.ToDictionary(file => file.Value.Id, file => file.Value.Status) : [];
        await stdout.WriteAsync(RecheckReport.Render(outputs, statuses, input.RunUrl));
        return 0;
    }

    private static async Task<int> BuildAppDataAsync(Options options, TextWriter stdout, CancellationToken cancellationToken)
    {
        var report = ValidBank(options.Root);
        var folder = $"app/data/{(options.Preview ? "preview" : "reviewed")}";
        var directory = Directory.CreateDirectory(Path.Combine(options.Root, folder)).FullName;
        foreach (var file in report.RoadmapFiles)
        {
            var roadmap = AppData.Build(file.Value, report.QuestionFiles.Select(q => q.Value), options.Preview);
            await File.WriteAllTextAsync(Path.Combine(directory, $"{roadmap.Id}.json"), AppData.ToJson(roadmap), cancellationToken);

            var questions = roadmap.Nodes.Sum(node => node.Questions.Count);
            await stdout.WriteLineAsync(
                $"build-app-data: OK, {folder}/{roadmap.Id}.json: {Count(roadmap.Nodes.Count, "node")}, " +
                (options.Preview
                    ? $"{Count(questions, "verified or reviewed question")} (local preview only)"
                    : Count(questions, "reviewed question")));
        }

        return 0;
    }

    /// <summary>A tool's saved output; empty when there is no file, because the workflow never got to run the tool.</summary>
    private static Task<string> ReadOutputAsync(string path, CancellationToken cancellationToken) =>
        File.Exists(path) ? File.ReadAllTextAsync(path, cancellationToken) : Task.FromResult("");

    /// <summary>The questions a run-checks, check-links or solver-input run covers. The bank must pass validation first.</summary>
    private static async Task<IReadOnlyList<BankFile<Question>>> SelectAsync(Options options, CancellationToken cancellationToken)
    {
        var report = ValidBank(options.Root);
        if (options.Ids.Count > 0)
        {
            try
            {
                return QuestionSelection.ByIds(report.QuestionFiles, options.Ids);
            }
            catch (ArgumentException e)
            {
                throw new EnvironmentException(e.Message);
            }
        }

        if (options.ChangedSince is null) return report.QuestionFiles;
        var changed = await QuestionSelection.ChangedFilesAsync(options.Root, options.ChangedSince, cancellationToken);
        return QuestionSelection.ByChangedFiles(report.QuestionFiles, changed);
    }

    /// <summary>The validated bank. The tools that run on top of validation refuse one with errors.</summary>
    private static ValidationReport ValidBank(string root)
    {
        var report = BankValidator.Validate(root);
        return report.IsValid
            ? report
            : throw new EnvironmentException($"tools/validate reports {Count(report.Errors.Count, "error")}; fix them first.");
    }

    private static int UsageError(TextWriter stderr, string? message)
    {
        if (message is not null) stderr.WriteLine(message);
        stderr.WriteLine(Usage);
        return 2;
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}
