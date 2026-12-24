using QuizBank.Model;

namespace QuizBank.Validation;

/// <summary>
/// A check copies its question's code unchanged between snippet markers (docs/CODE_STYLE.md), so it runs what the
/// question shows. Only C# and SQL code is compared, with trailing spaces and blank lines at either end ignored.
/// </summary>
public static class CheckSnippet
{
    /// <summary>Where a check keeps its copy of the question's code: between Start and End, or from Start to the end of the file.</summary>
    private sealed record SnippetBlock(string Start, string? End);

    // C# statements, then the types that top-level programs must declare after them (docs/CODE_STYLE.md).
    private static readonly SnippetBlock[] CSharpSnippet =
        [new("// --- snippet statements ---", "// --- end snippet statements ---"), new("// --- snippet types ---", null)];

    private static readonly SnippetBlock[] SqlSnippet = [new("-- --- snippet ---", "-- --- end snippet ---")];

    /// <summary>A line of the snippet, and its line number in the check.</summary>
    private sealed record CopiedLine(string Text, int Number);

    /// <summary>The first difference between the question's code and its check's copy; null when they match or there is nothing to compare.</summary>
    public static Diagnostic? Compare(string root, Question question)
    {
        if (question is not { Code: { } code, Verification.Check: { } check }) return null;

        var blocks = (code.Lang, Path.GetExtension(check)) switch
        {
            ("csharp", ".cs") => CSharpSnippet,
            ("sql", ".sql") => SqlSnippet,
            _ => null,
        };
        var path = RepoRoot.ResolvePath(root, check);
        if (blocks is null || !File.Exists(path)) return null;

        var lines = File.ReadAllLines(path);
        var snippet = new List<CopiedLine>();
        // The line that ends the last block found; 0 when there is none.
        var endLine = 0;
        foreach (var block in blocks)
        {
            var start = Array.FindIndex(lines, line => line.Trim() == block.Start);
            if (start < 0) continue;

            var end = block.End is null ? lines.Length : Array.FindIndex(lines, start + 1, line => line.Trim() == block.End);
            if (end < 0) return new Diagnostic(check, start + 1, 1, $"'{block.Start}' has no '{block.End}' line after it.");

            var copied = TrimBlankEnds(lines[(start + 1)..end].Select((text, i) => new CopiedLine(text.TrimEnd(), start + 2 + i)), line => line.Text)
                .ToList();
            // One blank line separates the statements from the types, as in the question.
            if (snippet.Count > 0 && copied.Count > 0) snippet.Add(new CopiedLine("", start + 1));
            snippet.AddRange(copied);
            endLine = block.End is null ? lines.Length : end + 1;
        }

        if (endLine == 0)
        {
            var where = blocks == CSharpSnippet
                ? $"between '{CSharpSnippet[0].Start}' and '{CSharpSnippet[0].End}', with its types after '{CSharpSnippet[1].Start}'"
                : $"between '{SqlSnippet[0].Start}' and '{SqlSnippet[0].End}'";
            return new Diagnostic(check, null, null, $"No snippet markers; copy the question's code {where}.");
        }

        var expected = TrimBlankEnds(code.Text.Split('\n').Select(line => line.TrimEnd()), line => line).ToList();
        return FirstDifference(expected, snippet, endLine) is var (number, message)
            ? new Diagnostic(check, number, 1, $"The snippet differs from the question's code: {message}; copy the code unchanged.")
            : null;
    }

    private static (int Line, string Message)? FirstDifference(List<string> expected, List<CopiedLine> snippet, int endLine)
    {
        var same = expected.Zip(snippet).TakeWhile(pair => pair.First == pair.Second.Text).Count();
        if (same < expected.Count && same < snippet.Count)
            return (snippet[same].Number, $"the question has '{expected[same]}' here, but the check has '{snippet[same].Text}'");

        // Both lists end with a non-blank line, so the rest of the longer one has one to quote.
        if (same < expected.Count)
            return (endLine, $"the snippet ends before the question's '{expected.Skip(same).First(text => text.Length > 0)}'");
        if (same == snippet.Count) return null;

        var extra = snippet.Skip(same).First(line => line.Text.Length > 0);
        return (extra.Number, $"the check has '{extra.Text}' after the question's code ends");
    }

    private static IEnumerable<T> TrimBlankEnds<T>(IEnumerable<T> lines, Func<T, string> text) =>
        lines.SkipWhile(line => text(line).Length == 0).Reverse().SkipWhile(line => text(line).Length == 0).Reverse();
}
