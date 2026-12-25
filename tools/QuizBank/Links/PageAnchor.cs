using System.Text.RegularExpressions;

namespace QuizBank.Links;

/// <summary>Splits a link into its page and its anchor, and looks for the anchor on the page.</summary>
public static partial class PageAnchor
{
    public static string PageUrl(string url) => url.Split('#', 2)[0];

    /// <summary>Why the link's anchor doesn't work on the page; null when it does or the link has none.</summary>
    public static string? Problem(string url, string html)
    {
        var parts = url.Split('#', 2);
        if (parts.Length < 2) return null;

        // The browser resolves text to highlight (#section:~:text=...) and GitHub's line anchors (#L10-L20); the HTML has neither.
        var anchor = Uri.UnescapeDataString(parts[1].Split(":~:", 2)[0]);
        if (anchor.Length == 0) return null;
        if (parts[0].StartsWith("https://github.com/", StringComparison.Ordinal) && GitHubLineAnchor().IsMatch(anchor)) return null;

        // A fragment targets an element's id or an <a name>; data-id, <meta name> and the like don't count.
        var escaped = Regex.Escape(anchor);
        var pattern = $"""(?i:\sid|<a\b[^>]*\sname)\s*=\s*(?:"{escaped}"|'{escaped}'|{escaped}(?=[\s/>]))""";
        return Regex.IsMatch(html, pattern)
            ? null
            : $"Anchor '#{anchor}' is not on '{parts[0]}'; link to a section id that exists on the page.";
    }

    [GeneratedRegex(@"^L\d+(?:C\d+)?(?:-L\d+(?:C\d+)?)?$")]
    private static partial Regex GitHubLineAnchor();
}
