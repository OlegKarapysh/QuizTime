using QuizBank.Solving;

namespace QuizBank.Tests;

public sealed class SolverInputTests
{
    [Fact]
    public void Single_choice_question_renders_what_the_quiz_shows()
    {
        using var repo = new TestRepo();

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Equal("""
            Question csharp-001
            Area: C# language features. Level: intermediate. Targets: .NET 10.0.
            Type: single-choice. Pick exactly one option.

            What does this print?

            a) Prints True
            b) Prints False
            c) Fails to build
            d) Throws at run

            """, text);
    }

    [Fact]
    public void Answer_explanation_sources_and_verification_are_left_out()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "verification:\n  method: run",
            "verification:\n  method: run\n  blind_solve: { model: sonnet, picked: a, agreed: true, date: 2026-10-30 }");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.DoesNotContain("answer", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("interned", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("String interning", text);
        Assert.DoesNotContain("learn.microsoft.com", text);
        Assert.DoesNotContain("one instance per literal", text);
        Assert.DoesNotContain("sonnet", text);
        Assert.DoesNotContain("check.cs", text);
    }

    [Fact]
    public void Code_is_fenced_with_its_language()
    {
        using var repo = new TestRepo();
        // A docs question, so the check needs no copy of the snippet.
        repo.Replace(TestRepo.QuestionPath, $"method: run\n  check: {TestRepo.CheckPath}", "method: docs");
        repo.Delete(TestRepo.CheckPath);
        repo.Replace(TestRepo.QuestionPath, "stem: What does this print?",
            "stem: What does this print?\ncode:\n  lang: csharp\n  text: |\n    Console.WriteLine(\"a\" == \"a\");\n");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains("What does this print?\n\n```csharp\nConsole.WriteLine(\"a\" == \"a\");\n```\n\na) Prints True\n", text);
    }

    [Fact]
    public void Multi_choice_question_asks_for_every_correct_option()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: multi-choice");
        repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a, b]");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains("\nType: multi-choice. Pick every correct option; more than one is correct.\n", text);
    }

    [Fact]
    public void Ordering_question_asks_for_every_id_in_order()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: ordering");
        repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a, b, c, d]");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains("\nType: ordering. Put every option in order; answer with all the ids, first to last.\n", text);
    }

    [Fact]
    public void Block_scalar_option_text_does_not_add_extra_blank_lines()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, """  - { id: a, text: "Prints True" }""", "  - id: a\n    text: |\n      Prints True");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains("a) Prints True\nb) Prints False\n", text);
    }

    [Fact]
    public void Every_target_is_named()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "targets: { dotnet: \"10.0\" }",
            "targets: { dotnet: \"10.0\", efcore: \"10.0\", npgsql: \"10.0\", postgres: \"16\" }");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains("\nArea: C# language features. Level: intermediate. Targets: .NET 10.0, EF Core 10.0, Npgsql 10.0, PostgreSQL 16.\n", text);
    }

    [Fact]
    public void Tools_are_named_after_the_versions_and_one_without_a_version_by_name_only()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "targets: { dotnet: \"10.0\" }",
            "targets: { dotnet: \"10.0\", tools: [{ name: xUnit, version: \"3.2\" }, { name: Amazon S3 }] }");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains(" Targets: .NET 10.0, xUnit 3.2, Amazon S3.\n", text);
    }

    [Fact]
    public void Question_without_a_dotnet_version_names_its_tool()
    {
        using var repo = new TestRepo();
        repo.Replace(TestRepo.QuestionPath, "targets: { dotnet: \"10.0\" }",
            "targets: { tools: [{ name: Git, version: \"2.52\" }] }");

        var text = SolverInput.Render(repo.Questions().Single().Value);

        Assert.Contains(" Targets: Git 2.52.\n", text);
    }
}
