using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuizBank.Model;

namespace QuizBank.App;

/// <param name="Preview">True when verified questions are included. The app's Pages build refuses such a file.</param>
public sealed record AppRoadmap(string Id, string Title, bool Preview, IReadOnlyList<AppNode> Nodes);

public sealed record AppNode(string Id, string Title, string? Parent, IReadOnlyList<AppQuestion> Questions);

/// <summary>What the app needs of a question. The verification record and the dates stay in the bank.</summary>
public sealed record AppQuestion(
    string Id,
    string Concept,
    string Area,
    Level Level,
    QuestionType Type,
    IReadOnlyDictionary<string, string> Targets,
    string Stem,
    QuestionCode? Code,
    IReadOnlyList<QuestionOption> Options,
    IReadOnlyList<string> Answer,
    Explanation Explanation,
    IReadOnlyList<AppSource> Sources);

public sealed record AppSource(SourceKind Kind, string Title, string Url, string LookFor);

/// <summary>
/// The roadmap app's data: a roadmap with its nodes in display order and the questions each node's quiz can use.
/// Only reviewed questions, because the app is what coworkers see. A preview adds the verified ones, for trying
/// the app on this machine before questions are reviewed.
/// </summary>
public static class AppData
{
    // app/src/bank.ts declares the same shape; change them together.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // The file is only ever parsed as JSON, never put into HTML, so quotes and backticks can stay readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppRoadmap Build(Roadmap roadmap, IEnumerable<Question> questions, bool preview)
    {
        var byNode = questions
            .Where(q => q.Roadmap == roadmap.Id)
            .Where(q => q.Status == QuestionStatus.Reviewed || (preview && q.Status == QuestionStatus.Verified))
            .ToLookup(q => q.Node, ToAppQuestion);
        return new AppRoadmap(roadmap.Id, roadmap.Title, preview,
            [.. roadmap.Nodes.Select(node => new AppNode(node.Id, node.Title, node.Parent, [.. byNode[node.Id]]))]);
    }

    public static string ToJson(AppRoadmap roadmap) => JsonSerializer.Serialize(roadmap, JsonOptions);

    private static AppQuestion ToAppQuestion(Question q) => new(
        q.Id, q.Concept, q.Area, q.Level, q.Type, q.Targets, q.Stem, q.Code, q.Options, q.Answer, q.Explanation,
        [.. q.Sources.Select(s => new AppSource(s.Kind, s.Title, s.Url, s.LookFor))]);
}
