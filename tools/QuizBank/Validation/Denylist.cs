using System.Text.RegularExpressions;

namespace QuizBank.Validation;

/// <summary>A name from the denylist found in a file: its offset in the text and the denylist line that matched.</summary>
public readonly record struct DenylistMatch(int Offset, int EntryLine);

/// <summary>
/// Names that must never appear in the public bank (private/denylist.txt): one per line, matched in any case as
/// whole words or as parts of camelCase identifiers. The words of a longer name are also found when a line break
/// separates them, - or _ joins them, or they are written as one. Blank lines and lines starting with # are ignored.
/// </summary>
public sealed class Denylist
{
    // A side of the name is a hump when an identifier starts a new word there: a lowercase letter meets an uppercase one
    // (AcmeOrders, myAcme), or uppercase letters meet a capitalized word (IAcmeClient, ACMEOrders).
    // Letters and digits otherwise mean the name is part of a longer word: Acmes, Novak.
    private const string Hump = @"(?-i:(?<=\p{Ll})(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll}))";
    private const string Start = @"(?:(?<![\p{L}\p{N}])|" + Hump + ")";
    private const string End = @"(?:(?![\p{L}\p{N}])|" + Hump + ")";

    // Bank text and comments wrap, so a line break and the next line's comment marks can come between two words.
    private const string BetweenWords = @"[\s/#*_-]*";

    private readonly IReadOnlyList<(int Line, Regex Pattern)> _entries;

    private Denylist(IReadOnlyList<(int Line, Regex Pattern)> entries) => _entries = entries;

    /// <summary>
    /// Reads private/denylist.txt at <paramref name="path"/>. Git ignores private/, so a linked worktree has none and
    /// uses the main checkout's. Null when there is no denylist, as in CI.
    /// </summary>
    public static Denylist? Load(string path)
    {
        var checkout = Path.GetFullPath(Path.Combine(path, "..", ".."));
        if (!File.Exists(path) && RepoRoot.MainCheckout(checkout) is { } main)
            path = Path.Combine(main, Path.GetRelativePath(checkout, path));
        return File.Exists(path) ? Parse(File.ReadAllLines(path)) : null;
    }

    public static Denylist Parse(IReadOnlyList<string> lines)
    {
        var entries = new List<(int, Regex)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var name = lines[i].Trim();
            if (name.Length == 0 || name.StartsWith('#')) continue;

            var words = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
            entries.Add((i + 1, new Regex(Start + string.Join(BetweenWords, words) + End, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
        }

        return new Denylist(entries);
    }

    public IEnumerable<DenylistMatch> Matches(string text) =>
        _entries
            .SelectMany(entry => entry.Pattern.Matches(text).Select(m => new DenylistMatch(m.Index, entry.Line)))
            .OrderBy(m => m.Offset);
}
