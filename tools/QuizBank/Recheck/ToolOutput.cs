using System.Text.RegularExpressions;

namespace QuizBank.Recheck;

/// <summary>
/// How a tool's run ended. <see cref="DidNotFinish"/> is any run without a summary line: exit code 2, but also a
/// tool that didn't build (dotnet run exits with 1 then, like a failed check), crashed or was stopped.
/// </summary>
public enum ToolOutcome { Passed, Failed, DidNotFinish }

/// <summary>
/// One error line of a tool and the question it's about. <see cref="NotChecked"/> means a site, the network or the
/// runner failed, so the error says nothing about the question.
/// </summary>
public sealed record ToolError(string QuestionId, string Line, bool NotChecked);

/// <summary>
/// What run-checks or check-links printed, read back from its saved output. <see cref="Lines"/> is what a report
/// shows of it: the error lines and the summary, or the end of the output when the run didn't finish.
/// </summary>
public sealed partial record ToolOutput(string Tool, ToolOutcome Outcome, IReadOnlyList<ToolError> Errors, IReadOnlyList<string> Lines)
{
    private const int LastLines = 20;

    public static ToolOutput Parse(string tool, string output)
    {
        var lines = output.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).ToList();

        var summary = lines.LastOrDefault(line => Summary().Match(line) is { Success: true } match && match.Groups["tool"].Value == tool);
        if (summary is null)
            return new ToolOutput(tool, ToolOutcome.DidNotFinish, [], lines.Count == 0 ? ["(no output)"] : lines.TakeLast(LastLines).ToList());
        if (summary.StartsWith($"{tool}: OK", StringComparison.Ordinal))
            return new ToolOutput(tool, ToolOutcome.Passed, [], [summary]);

        var errors = lines.Select(ParseError).OfType<ToolError>().ToList();
        return new ToolOutput(tool, ToolOutcome.Failed, errors, [.. errors.Select(error => error.Line), summary]);
    }

    private static ToolError? ParseError(string line) =>
        ErrorLine().Match(line) is { Success: true } match && QuestionSelection.IdOf(match.Groups["file"].Value) is { } id
            ? new ToolError(id, line, EnvironmentProblem().IsMatch(match.Groups["message"].Value))
            : null;

    // "run-checks: OK, 47 checks (...)", "run-checks: 1 of 47 checks failed (...)", "check-links: 3 broken of 202 links ...".
    [GeneratedRegex(@"^(?<tool>[a-z-]+): (?:OK, |\d+ (?:broken )?of )")]
    private static partial Regex Summary();

    // Diagnostic.ToString(): file:line:column: message, or file: message.
    [GeneratedRegex(@"^(?<file>(?:checks|questions)/[^:]+)(?::\d+:\d+)?: (?<message>.+)$")]
    private static partial Regex ErrorLine();

    // LinkChecker gave up on a page (429, 5xx, no answer), SqlCheck lost its connection, or a check couldn't reach NuGet.
    [GeneratedRegex(@"^(?:'\S+' failed \d+ times; the last attempt |The PostgreSQL connection failed: |error NU1301: )")]
    private static partial Regex EnvironmentProblem();
}
