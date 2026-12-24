using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QuizBank.Model;

namespace QuizBank.Recheck;

/// <summary>The weekly re-check's report in Markdown: the text of the issue that weekly-recheck.yml opens.</summary>
public static partial class RecheckReport
{
    // GitHub refuses an issue or a comment above 65,536 characters. Two blocks this long leave room for the lists.
    private const int MaxBlockLength = 15_000;

    /// <param name="statuses">The bank's questions by id, to tell which ones are quarantined already.</param>
    public static string Render(IReadOnlyList<ToolOutput> outputs, IReadOnlyDictionary<string, QuestionStatus> statuses, string runUrl)
    {
        var failed = ToolsByQuestion(outputs, notChecked: false);
        var quarantined = failed.Where(q => IsQuarantined(q.Id)).ToList();
        var toQuarantine = failed.Where(q => !IsQuarantined(q.Id)).ToList();
        var notChecked = outputs.Where(output => output.Outcome == ToolOutcome.DidNotFinish).Select(output => $"- Every question: {output.Tool} didn't finish.")
            .Concat(ToolsByQuestion(outputs, notChecked: true).Select(q => $"- `{q.Id}`: {q.Tools}"))
            .ToList();

        var report = new StringBuilder($"The weekly re-check of `main` failed: [open the run]({runUrl}).\n");

        report.Append("\n## Questions to quarantine\n\n");
        if (toQuarantine.Count == 0)
            report.Append("None.\n");
        else
        {
            foreach (var (id, tools) in toQuarantine)
                report.Append(statuses.TryGetValue(id, out var status) ? $"- [ ] `{id}` ({Name(status)}): {tools}\n" : $"- [ ] `{id}`: {tools}\n");
            report.Append("\nConfirm each failure first. Then fix the question, or set `status: quarantined` with `quarantine: { reason, date }`.\n");
        }

        if (quarantined.Count > 0)
        {
            report.Append("\n## Already quarantined\n\nStill failing; fix or retire them.\n\n");
            foreach (var (id, tools) in quarantined) report.Append($"- `{id}`: {tools}\n");
        }

        if (notChecked.Count > 0)
        {
            report.Append("\n## Not checked\n\nA site, the network or the runner failed here, not a question, so this is no reason to quarantine.\n\n");
            foreach (var line in notChecked) report.Append($"{line}\n");
        }

        foreach (var output in outputs) report.Append($"\n## {output.Tool}\n\n{CodeBlock(output.Lines)}");

        report.Append("\nClose this issue once everything in it is dealt with. While it's open, later runs that fail add a comment here.\n");
        return report.ToString();

        bool IsQuarantined(string id) => statuses.TryGetValue(id, out var status) && status == QuestionStatus.Quarantined;
    }

    /// <summary>The questions with an error of the given kind, in id order, each with the tools that reported one.</summary>
    private static List<(string Id, string Tools)> ToolsByQuestion(IReadOnlyList<ToolOutput> outputs, bool notChecked) =>
        outputs
            .SelectMany(output => output.Errors.Where(error => error.NotChecked == notChecked).Select(error => (error.QuestionId, output.Tool)))
            .GroupBy(error => error.QuestionId, error => error.Tool, StringComparer.Ordinal)
            .OrderBy(question => question.Key, StringComparer.Ordinal)
            .Select(question => (question.Key, string.Join(", ", question.Distinct())))
            .ToList();

    private static string Name(QuestionStatus status) => status.ToString().ToLowerInvariant();

    /// <summary>The lines in a code block, where GitHub notifies no one and links nothing. The last line, the summary, always stays.</summary>
    private static string CodeBlock(IReadOnlyList<string> lines)
    {
        var length = 0;
        var shown = lines.SkipLast(1).TakeWhile(line => (length += line.Length + 1) <= MaxBlockLength).ToList();

        var left = lines.Count - 1 - shown.Count;
        if (left > 0) shown.Add(string.Create(CultureInfo.InvariantCulture, $"({left} more {(left == 1 ? "line" : "lines")} in the run's log)"));
        shown.Add(lines[^1]);

        // The fence has to be longer than any run of backticks inside it.
        var text = string.Join("\n", shown);
        var fence = new string('`', Math.Max(3, Backticks().Matches(text).Select(run => run.Length + 1).DefaultIfEmpty(0).Max()));
        return $"{fence}text\n{text}\n{fence}\n";
    }

    [GeneratedRegex("`+")]
    private static partial Regex Backticks();
}
