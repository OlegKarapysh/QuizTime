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
                        Write the roadmap app's JSON, one file per roadmap with its verified and reviewed
                        questions, to app/data/.

          run-checks and check-links cover every question, or only:
                          <id>...                   these questions
                          --changed-since <git-ref> questions changed since the merge base with the ref
                                                    (all of them when the tools, build files or CI changed)

        Without --root, the repo root is the nearest directory at or above the current one
        that holds schema/question.schema.json.

        Exit codes: 0 passed, 1 found errors, 2 bad usage or environment, 130 cancelled (Ctrl+C).
        """;

    /// <summary>Every command by name, with the options it takes besides --root. Each option has a value.</summary>
    private static readonly Dictionary<string, Command> Commands = new()
    {
        ["validate"] = new(ValidateAsync, ["--denylist"]),
        ["run-checks"] = new(RunChecksAsync, ["--changed-since"], TakesIds: true),
        ["check-links"] = new(CheckLinksAsync, ["--changed-since"], TakesIds: true),
        ["solver-input"] = new(SolverInputAsync, [], TakesIds: true),
        ["recheck-report"] = new(RecheckReportAsync, ["--checks", "--links", "--run-url"]),
        ["build-app-data"] = new(BuildAppDataAsync, []),
    };

    private sealed record Command(Func<Arguments, Context, Task<int>> RunAsync, string[] Options, bool TakesIds = false);

    /// <summary>What a command was called with.</summary>
    private sealed record Arguments(string Root, IReadOnlyDictionary<string, string> Options, IReadOnlyList<string> Ids)
    {
        public string? Option(string name) => Options.GetValueOrDefault(name);
    }

    /// <summary>What a command runs in: where it writes, and what cancels it.</summary>
    private sealed record Context(TextWriter Stdout, TextWriter Stderr, HttpMessageHandler? HttpHandler, CancellationToken CancellationToken);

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

        if (args is not [var name, .. var rest]) return UsageError(stderr, null);
        if (!Commands.TryGetValue(name, out var command)) return UsageError(stderr, $"Unknown command '{name}'.");

        if (rest.Any(arg => arg is "-h" or "--help"))
        {
            await stdout.WriteLineAsync(Usage);
            return 0;
        }

        var (arguments, error) = Parse(name, command, rest);
        if (arguments is null) return UsageError(stderr, error);

        try
        {
            return await command.RunAsync(arguments, new Context(stdout, stderr, httpHandler, cancellationToken));
        }
        catch (EnvironmentException e)
        {
            await stderr.WriteLineAsync(e.Message);
            return 2;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync($"{name}: cancelled.");
            return 130;
        }
    }

    private static (Arguments? Arguments, string? Error) Parse(string name, Command command, string[] rest)
    {
        var options = new Dictionary<string, string>();
        var ids = new List<string>();
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg == "--root" || command.Options.Contains(arg))
            {
                if (i + 1 == rest.Length || string.IsNullOrWhiteSpace(rest[i + 1])) return (null, $"Option '{arg}' requires a value.");
                options[arg] = rest[++i];
            }
            else if (command.TakesIds && !arg.StartsWith('-')) ids.Add(arg);
            else return (null, $"Unknown argument '{arg}'.");
        }

        if (options.ContainsKey("--changed-since") && ids.Count > 0) return (null, "Pass question ids or --changed-since, not both.");
        if (name == "solver-input" && ids.Count == 0) return (null, "Pass the ids of the questions to print.");
        if (name == "recheck-report" && !command.Options.All(options.ContainsKey)) return (null, "Pass --checks, --links and --run-url.");

        var root = options.TryGetValue("--root", out var path) ? Path.GetFullPath(path) : RepoRoot.Find(Directory.GetCurrentDirectory());
        if (root is null || !RepoRoot.IsRoot(root))
            return (null, "Could not find the repo root (a directory with schema/question.schema.json). Pass --root.");

        return (new Arguments(root, options, ids), null);
    }

    private static async Task<int> ValidateAsync(Arguments arguments, Context context)
    {
        var denylistPath = arguments.Option("--denylist") is { } path ? Path.GetFullPath(path) : null;
        var report = BankValidator.Validate(arguments.Root, denylistPath);
        foreach (var error in report.Errors) await context.Stdout.WriteLineAsync(error.ToString());

        var counts = $"{Text.Count(report.Roadmaps, "roadmap")} ({Text.Count(report.Nodes, "node")}), " +
                     $"{Text.Count(report.Concepts, "concept")}, {Text.Count(report.Questions, "question")}";
        var denylist = report.DenylistChecked ? "" : "; no denylist found, so names were not checked";
        await context.Stdout.WriteLineAsync(report.IsValid
            ? $"validate: OK, {counts}{denylist}"
            : $"validate: {Text.Count(report.Errors.Count, "error")} in {counts}{denylist}");
        return report.IsValid ? 0 : 1;
    }

    private static async Task<int> RunChecksAsync(Arguments arguments, Context context)
    {
        var jobs = CheckRunner.Jobs(arguments.Root, await SelectAsync(arguments, context.CancellationToken));
        if (jobs.Count == 0)
        {
            await context.Stdout.WriteLineAsync("run-checks: OK, no checks selected");
            return 0;
        }

        await using var server = jobs.Any(job => job.NeedsDatabase) ? await PostgresServer.StartAsync(context.Stderr, context.CancellationToken) : null;
        var results = await CheckRunner.RunAsync(arguments.Root, jobs, server, context.CancellationToken);

        foreach (var result in results)
        {
            if (result.Passed) await context.Stdout.WriteLineAsync(result.PassLine);
            foreach (var error in result.Errors) await context.Stdout.WriteLineAsync(error.ToString());
            foreach (var line in result.Output) await context.Stdout.WriteLineAsync($"    {line}");
        }

        var failed = results.Count(r => !r.Passed);
        var kinds = $"{jobs.Count(j => j.Kind == CheckKind.Run)} run, {jobs.Count(j => j.Kind == CheckKind.Sql)} sql";
        await context.Stdout.WriteLineAsync(failed == 0
            ? $"run-checks: OK, {Text.Count(jobs.Count, "check")} ({kinds})"
            : $"run-checks: {failed} of {Text.Count(jobs.Count, "check")} failed ({kinds})");
        return failed == 0 ? 0 : 1;
    }

    private static async Task<int> CheckLinksAsync(Arguments arguments, Context context)
    {
        var questions = (await SelectAsync(arguments, context.CancellationToken)).Where(q => q.Value.Status != QuestionStatus.Retired).ToList();

        using var defaultHandler = context.HttpHandler is null ? LinkChecker.CreateDefaultHandler() : null;
        var report = await new LinkChecker(context.HttpHandler ?? defaultHandler!).CheckAsync(questions, context.CancellationToken);
        foreach (var error in report.Errors) await context.Stdout.WriteLineAsync(error.ToString());

        var counts = $"{Text.Count(report.Links, "link")} in {Text.Count(report.Questions, "question")}";
        await context.Stdout.WriteLineAsync(report.IsValid
            ? $"check-links: OK, {counts}"
            : $"check-links: {report.Errors.Count} broken of {counts}");
        return report.IsValid ? 0 : 1;
    }

    private static async Task<int> SolverInputAsync(Arguments arguments, Context context)
    {
        var questions = await SelectAsync(arguments, context.CancellationToken);
        await context.Stdout.WriteAsync(string.Join("\n", questions.Select(q => SolverInput.Render(q.Value))));
        return 0;
    }

    private static async Task<int> RecheckReportAsync(Arguments arguments, Context context)
    {
        ToolOutput[] outputs =
        [
            ToolOutput.Parse("run-checks", await ReadOutputAsync(arguments.Options["--checks"], context.CancellationToken)),
            ToolOutput.Parse("check-links", await ReadOutputAsync(arguments.Options["--links"], context.CancellationToken)),
        ];

        // An invalid bank stops both tools, and the report has to say so instead of failing too. It names no questions
        // then, so it needs no statuses, and ids may not be unique.
        var bank = BankValidator.Validate(arguments.Root);
        var statuses = bank.IsValid ? bank.QuestionFiles.ToDictionary(file => file.Value.Id, file => file.Value.Status) : [];
        await context.Stdout.WriteAsync(RecheckReport.Render(outputs, statuses, arguments.Options["--run-url"]));
        return 0;
    }

    private static async Task<int> BuildAppDataAsync(Arguments arguments, Context context)
    {
        var report = ValidBank(arguments.Root);
        var directory = Directory.CreateDirectory(Path.Combine(arguments.Root, "app", "data")).FullName;
        foreach (var file in report.RoadmapFiles)
        {
            var roadmap = AppData.Build(file.Value, report.QuestionFiles.Select(q => q.Value));
            await File.WriteAllTextAsync(Path.Combine(directory, $"{roadmap.Id}.json"), AppData.ToJson(roadmap), context.CancellationToken);

            var questions = roadmap.Nodes.Sum(node => node.Questions.Count);
            await context.Stdout.WriteLineAsync(
                $"build-app-data: OK, app/data/{roadmap.Id}.json: {Text.Count(roadmap.Nodes.Count, "node")}, " +
                $"{Text.Count(questions, "verified or reviewed question")}");
        }

        return 0;
    }

    /// <summary>A tool's saved output; empty when there is no file, because the workflow never got to run the tool.</summary>
    private static Task<string> ReadOutputAsync(string path, CancellationToken cancellationToken) =>
        File.Exists(path) ? File.ReadAllTextAsync(path, cancellationToken) : Task.FromResult("");

    /// <summary>The questions a run-checks, check-links or solver-input run covers. The bank must pass validation first.</summary>
    private static async Task<IReadOnlyList<BankFile<Question>>> SelectAsync(Arguments arguments, CancellationToken cancellationToken)
    {
        var report = ValidBank(arguments.Root);
        if (arguments.Ids.Count > 0)
        {
            try
            {
                return QuestionSelection.ByIds(report.QuestionFiles, arguments.Ids);
            }
            catch (ArgumentException e)
            {
                throw new EnvironmentException(e.Message);
            }
        }

        if (arguments.Option("--changed-since") is not { } gitRef) return report.QuestionFiles;
        var changed = await QuestionSelection.ChangedFilesAsync(arguments.Root, gitRef, cancellationToken);
        return QuestionSelection.ByChangedFiles(report.QuestionFiles, changed);
    }

    /// <summary>The validated bank. The tools that run on top of validation refuse one with errors.</summary>
    private static ValidationReport ValidBank(string root)
    {
        var report = BankValidator.Validate(root);
        return report.IsValid
            ? report
            : throw new EnvironmentException($"tools/validate reports {Text.Count(report.Errors.Count, "error")}; fix them first.");
    }

    private static int UsageError(TextWriter stderr, string? message)
    {
        if (message is not null) stderr.WriteLine(message);
        stderr.WriteLine(Usage);
        return 2;
    }
}
