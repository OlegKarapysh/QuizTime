using System.Globalization;

namespace QuizBank;

public static class Text
{
    /// <summary>The lines of a program's output, trimmed, without the empty ones.</summary>
    public static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>A count and its noun: "1 question", "2 questions".</summary>
    public static string Count(int n, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{n} {noun}{(n == 1 ? "" : "s")}");
}
