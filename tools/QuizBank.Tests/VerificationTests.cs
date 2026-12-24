namespace QuizBank.Tests;

public sealed class VerificationTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void Verified_needs_blind_solve_and_audit()
    {
        _repo.Replace(TestRepo.QuestionPath, "status: draft", "status: verified");

        _repo.AssertError(TestRepo.QuestionPath, "  method: run", "/verification: Required properties [\"blind_solve\",\"audit\"] are not present");
    }

    [Fact]
    public void Verified_needs_an_agreeing_blind_solve()
    {
        _repo.Replace(TestRepo.QuestionPath, "status: draft", "status: verified");
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", """
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: b, agreed: false, date: 2026-10-29 }
              audit: { verdict: pass, date: 2026-10-29 }
            """.TrimEnd());

        _repo.AssertError(TestRepo.QuestionPath, "blind_solve:", "/verification/blind_solve/agreed: Value must be \"true\"");
    }

    [Fact]
    public void Agreed_must_match_the_blind_solve_pick()
    {
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", """
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: b, agreed: true, date: 2026-10-29 }
            """.TrimEnd());

        _repo.AssertError(TestRepo.QuestionPath, "blind_solve:",
            "The blind-solve pick (b) differs from the answer (a), so agreed must be false.");
    }

    [Theory]
    [InlineData("[a, a]", "/verification/blind_solve/picked: Found duplicates at the following index pairs: [\"(0,1)\"]")]
    [InlineData("[a, z]", "/verification/blind_solve/picked/1: Value does not match the pattern \"^[a-f]$\"")]
    [InlineData("[]", "/verification/blind_solve/picked: Value should have at least 1 items")]
    [InlineData("123", "/verification/blind_solve/picked: Value is \"integer\" but should be \"array, string\"")]
    [InlineData("z", "/verification/blind_solve/picked: Value does not match the pattern \"^[a-f]$\"")]
    public void Blind_solve_pick_must_be_an_option_id_or_non_empty_unique_list(string picked, string expectedMessage)
    {
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", $$"""
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: {{picked}}, agreed: false, date: 2026-10-29 }
            """.TrimEnd());

        _repo.AssertError(TestRepo.QuestionPath, "blind_solve:", expectedMessage);
    }

    [Fact]
    public void Distinct_multi_choice_blind_solve_picks_are_allowed()
    {
        _repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: multi-choice");
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a, b]");
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", """
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: [b, a], agreed: true, date: 2026-10-29 }
            """.TrimEnd());

        Assert.Empty(_repo.Validate().Errors);
    }

    [Fact]
    public void Check_file_must_exist()
    {
        _repo.Delete(TestRepo.CheckPath);

        _repo.AssertError(TestRepo.QuestionPath, "check: checks/", "checks/csharp-001/check.cs does not exist.");
    }

    [Fact]
    public void Check_path_must_follow_the_id()
    {
        _repo.Replace(TestRepo.QuestionPath, "check: checks/csharp-001/check.cs", "check: checks/other/check.cs");

        _repo.AssertError(TestRepo.QuestionPath, "check: checks/", "The check for method 'run' must be at checks/csharp-001/check.cs.");
    }

    [Fact]
    public void Docs_method_has_no_check()
    {
        _repo.Replace(TestRepo.QuestionPath, "method: run", "method: docs");

        _repo.AssertError(TestRepo.QuestionPath, "check: checks/", "/verification/check: Property is not allowed here");
    }

    [Fact]
    public void Check_without_a_question_is_reported()
    {
        _repo.Write("checks/ghost-001/check.cs", "return 0;\n");

        _repo.AssertError("checks/ghost-001", null, "No question has id 'ghost-001'.");
    }

    [Fact]
    public void Blind_solve_pick_must_be_one_of_the_options()
    {
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", """
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: e, agreed: false, date: 2026-10-29 }
            """.TrimEnd());

        _repo.AssertError(TestRepo.QuestionPath, "blind_solve:", "Blind-solve pick 'e' is not an option id.");
    }

    [Theory]
    [InlineData("verified")]
    [InlineData("reviewed")]
    public void Published_question_needs_an_audit_that_passed(string status)
    {
        _repo.Replace(TestRepo.QuestionPath, "  check: checks/csharp-001/check.cs", """
              check: checks/csharp-001/check.cs
              blind_solve: { model: other-model, picked: a, agreed: true, date: 2026-10-29 }
              audit: { verdict: fail, date: 2026-10-29 }
            """.TrimEnd());
        Assert.Empty(_repo.Validate().Errors);

        _repo.Replace(TestRepo.QuestionPath, "status: draft", $"status: {status}");

        _repo.AssertError(TestRepo.QuestionPath, "audit:", "/verification/audit/verdict: Value must be \"\"pass\"\"");
    }
}
