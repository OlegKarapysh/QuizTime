using System.Text.Json.Nodes;
using QuizBank.App;

namespace QuizBank.Tests;

public sealed class AppDataTests : IDisposable
{
    private const string BlindSolveAndAudit = """
          blind_solve: { model: sonnet, picked: a, agreed: true, date: 2026-10-30 }
          audit: { verdict: pass, date: 2026-10-30, notes: Ran the check twice }
        status:
        """;

    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void Verified_question_is_written_with_what_the_quiz_shows()
    {
        SetStatus("verified");

        var node = Build()["nodes"]!.AsArray()[1]!;

        AssertJson("""
            {
              "id": "csharp",
              "title": "C#",
              "parent": "language",
              "questions": [
                {
                  "id": "csharp-001",
                  "concept": "operator-binding-static",
                  "area": "C# language features",
                  "level": "intermediate",
                  "type": "single-choice",
                  "targets": { "dotnet": "10.0" },
                  "stem": "What does this print?",
                  "options": [
                    { "id": "a", "text": "Prints True" },
                    { "id": "b", "text": "Prints False" },
                    { "id": "c", "text": "Fails to build" },
                    { "id": "d", "text": "Throws at run" }
                  ],
                  "answer": ["a"],
                  "explanation": {
                    "takeaway": "Literals are interned.",
                    "details": "Both sides refer to the same interned string."
                  },
                  "sources": [
                    {
                      "kind": "proof",
                      "title": "String interning",
                      "url": "https://learn.microsoft.com/dotnet/api/system.string.intern?view=net-10.0",
                      "lookFor": "The runtime keeps one instance per literal"
                    }
                  ]
                }
              ]
            }
            """, node);
    }

    [Fact]
    public void Roadmap_keeps_every_node_in_order_also_without_questions()
    {
        AssertJson("""
            {
              "id": "sample",
              "title": "Sample",
              "nodes": [
                { "id": "language", "title": "Language", "questions": [] },
                { "id": "csharp", "title": "C#", "parent": "language", "questions": [] },
                { "id": "linq", "title": "LINQ", "parent": "language", "questions": [] }
              ]
            }
            """, Build());
    }

    [Theory]
    [InlineData("verified", true)]
    [InlineData("reviewed", true)]
    [InlineData("draft", false)]
    [InlineData("quarantined", false)]
    [InlineData("retired", false)]
    public void Only_verified_and_reviewed_questions_reach_the_app(string status, bool included)
    {
        SetStatus(status);

        Assert.Equal(included ? ["csharp-001"] : [], QuestionIds(Build()));
    }

    [Fact]
    public void Multi_choice_answer_and_code_are_written()
    {
        SetStatus("verified");
        _repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: multi-choice");
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a, b]");
        _repo.Replace(TestRepo.QuestionPath, "picked: a", "picked: [a, b]");
        // A docs question, so the check needs no copy of the snippet.
        _repo.Replace(TestRepo.QuestionPath, $"method: run\n  check: {TestRepo.CheckPath}", "method: docs");
        _repo.Delete(TestRepo.CheckPath);
        _repo.Replace(TestRepo.QuestionPath, "stem: What does this print?",
            "stem: What does this print?\ncode:\n  lang: csharp\n  text: |\n    Console.WriteLine(\"<b>\");\n");

        var question = Build()["nodes"]![1]!["questions"]![0]!;

        AssertJson("""["a", "b"]""", question["answer"]!);
        AssertJson("""{ "lang": "csharp", "text": "Console.WriteLine(\"<b>\");\n" }""", question["code"]!);
    }

    [Fact]
    public void Tools_are_written_with_the_versions_they_have()
    {
        SetStatus("verified");
        _repo.Replace(TestRepo.QuestionPath, "targets: { dotnet: \"10.0\" }",
            "targets: { tools: [{ name: Git, version: \"2.52\" }, { name: Amazon S3 }] }");

        var question = Build()["nodes"]![1]!["questions"]![0]!;

        AssertJson("""{ "tools": [{ "name": "Git", "version": "2.52" }, { "name": "Amazon S3" }] }""", question["targets"]!);
    }

    private JsonNode Build()
    {
        var report = _repo.Validate();
        Assert.Empty(report.Errors);
        var roadmap = AppData.Build(Assert.Single(report.RoadmapFiles).Value, report.QuestionFiles.Select(file => file.Value));
        return JsonNode.Parse(AppData.ToJson(roadmap))!;
    }

    /// <summary>Gives the sample question the status, with the gate results and the reason that some statuses require.</summary>
    private void SetStatus(string status)
    {
        _repo.Replace(TestRepo.QuestionPath, "status: draft", $"{BlindSolveAndAudit} {status}");
        if (status == "quarantined")
            _repo.Replace(TestRepo.QuestionPath, "status:", "quarantine: { reason: The docs moved, date: 2026-11-02 }\nstatus:");
    }

    private static string[] QuestionIds(JsonNode roadmap) =>
        [.. roadmap["nodes"]!.AsArray().SelectMany(node => node!["questions"]!.AsArray()).Select(question => (string)question!["id"]!)];

    private static void AssertJson(string expected, JsonNode actual) =>
        Assert.Equal(JsonNode.Parse(expected)!.ToJsonString(), actual.ToJsonString());
}
