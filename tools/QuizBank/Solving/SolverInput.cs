using System.Text;
using QuizBank.Model;

namespace QuizBank.Solving;

/// <summary>
/// Gate 3's input: what the blind solver may see of a question. That is what the quiz shows before an answer
/// (area, level, stem, code, options) plus the target versions, and never the answer, explanation, sources or
/// verification record. Rendering it here, not by hand, keeps a writer from leaking the answer into the prompt.
/// </summary>
public static class SolverInput
{
    private static readonly Dictionary<string, string> TargetNames = new()
    {
        ["dotnet"] = ".NET",
        ["efcore"] = "EF Core",
        ["npgsql"] = "Npgsql",
        ["postgres"] = "PostgreSQL",
    };

    private static readonly string[] TargetOrder = ["dotnet", "efcore", "npgsql", "postgres"];

    public static string Render(Question question)
    {
        var text = new StringBuilder();
        text.Append($"Question {question.Id}\n");
        text.Append($"Area: {question.Area}. Level: {Lower(question.Level)}. Targets: {Targets(question.Targets)}.\n");
        text.Append(question.Type switch
        {
            QuestionType.SingleChoice => "Type: single-choice. Pick exactly one option.\n",
            QuestionType.MultiChoice => "Type: multi-choice. Pick every correct option; more than one is correct.\n",
            _ => "Type: ordering. Put every option in order; answer with all the ids, first to last.\n",
        });
        text.Append($"\n{question.Stem.TrimEnd()}\n");

        if (question.Code is { } code)
            text.Append($"\n```{code.Lang}\n{code.Text.TrimEnd()}\n```\n");

        text.Append('\n');
        foreach (var option in question.Options)
            text.Append($"{option.Id}) {option.Text.TrimEnd()}\n");
        return text.ToString();
    }

    private static string Targets(IReadOnlyDictionary<string, string> targets) =>
        string.Join(", ", targets
            .OrderBy(t => Array.IndexOf(TargetOrder, t.Key) is var i and >= 0 ? i : int.MaxValue)
            .Select(t => $"{TargetNames.GetValueOrDefault(t.Key, t.Key)} {t.Value}"));

    private static string Lower(Level level) => level.ToString().ToLowerInvariant();
}
