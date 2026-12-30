namespace QuizBank.Tests;

public sealed class QuestionSchemaTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void Unquoted_version_is_reported_at_its_line()
    {
        _repo.Replace(TestRepo.QuestionPath, """dotnet: "10.0" """.TrimEnd(), "dotnet: 10.0");

        _repo.AssertError(TestRepo.QuestionPath, "dotnet: 10.0", "/targets/dotnet: Value is \"integer\" but should be \"string\"");
    }

    [Fact]
    public void Tool_can_stand_in_for_the_dotnet_version()
    {
        _repo.Replace(TestRepo.QuestionPath, """{ dotnet: "10.0" }""", """{ tools: [{ name: Git, version: "2.52" }, { name: Amazon S3 }] }""");

        Assert.Empty(_repo.Validate().Errors);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ postgres: "16" }""")]
    public void Targets_need_a_dotnet_version_or_a_tool(string targets)
    {
        _repo.Replace(TestRepo.QuestionPath, """{ dotnet: "10.0" }""", targets);

        _repo.AssertError(TestRepo.QuestionPath, $"targets: {targets}", "/targets: Needs dotnet, or the tool the question is about under tools.");
    }

    [Fact]
    public void Tool_needs_a_name()
    {
        _repo.Replace(TestRepo.QuestionPath, """{ dotnet: "10.0" }""", """{ tools: [{ version: "2.52" }] }""");

        _repo.AssertError(TestRepo.QuestionPath, "targets: {", "/targets/tools/0: Required properties [\"name\"] are not present");
    }

    [Fact]
    public void Unknown_property_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "stem:", "hint: obvious\nstem:");

        _repo.AssertError(TestRepo.QuestionPath, "hint: obvious", "/hint: Property is not allowed here");
    }

    [Fact]
    public void Invalid_date_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "checked: 2026-10-29", "checked: 2026-13-01");

        _repo.AssertError(TestRepo.QuestionPath, "checked: 2026-13-01", "/sources/0/checked: Value does not match format \"date\"");
    }

    [Fact]
    public void A_proof_source_is_required()
    {
        _repo.Replace(TestRepo.QuestionPath, "kind: proof", "kind: further");

        _repo.AssertError(TestRepo.QuestionPath, "- kind: further", "/sources: Needs at least one source with kind: proof.");
    }

    [Fact]
    public void Single_choice_needs_four_options()
    {
        _repo.Replace(TestRepo.QuestionPath, """  - { id: d, text: "Throws at run" }""" + "\n", "");

        _repo.AssertError(TestRepo.QuestionPath, "{ id: a,", "/options: Value should have at least 4 items");
    }

    [Fact]
    public void Multi_choice_needs_two_or_three_answers()
    {
        _repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: multi-choice");
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a]");

        _repo.AssertError(TestRepo.QuestionPath, "answer: [a]", "/answer: Value should have at least 2 items");
    }

    [Fact]
    public void Answer_must_be_an_option_id()
    {
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: e");

        _repo.AssertError(TestRepo.QuestionPath, "answer: e", "Answer 'e' is not an option id.");
    }

    [Fact]
    public void Option_ids_must_be_unique()
    {
        _repo.Replace(TestRepo.QuestionPath, "{ id: d,", "{ id: c,");

        _repo.AssertError(TestRepo.QuestionPath, "Throws at run", "Duplicate option id 'c'.");
    }

    [Fact]
    public void Ordering_answer_must_list_every_option()
    {
        _repo.Replace(TestRepo.QuestionPath, "type: single-choice", "type: ordering");
        _repo.Replace(TestRepo.QuestionPath, "answer: a", "answer: [a, b, c]");

        _repo.AssertError(TestRepo.QuestionPath, "answer: [a, b, c]", "An ordering answer must list every option id exactly once.");
    }

    [Fact]
    public void Quarantined_needs_a_reason()
    {
        _repo.Replace(TestRepo.QuestionPath, "status: draft", "status: quarantined");

        _repo.AssertError(TestRepo.QuestionPath, "id: csharp-001", "Required properties [\"quarantine\"] are not present");
    }

    // YAML

    [Fact]
    public void Yaml_syntax_errors_are_reported_with_a_position()
    {
        _repo.Replace(TestRepo.QuestionPath, "stem: What does this print?", "stem: [unclosed");

        var error = Assert.Single(_repo.Validate().Errors);
        Assert.Equal(TestRepo.QuestionPath, error.File);
        Assert.NotNull(error.Line);
        Assert.DoesNotContain("(Line:", error.Message);
    }

    [Fact]
    public void Duplicate_yaml_keys_are_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "level: intermediate", "level: intermediate\nlevel: advanced");

        _repo.AssertError(TestRepo.QuestionPath, "level: advanced", "Duplicate key level");
    }

    [Fact]
    public void Source_links_must_use_https()
    {
        _repo.Replace(TestRepo.QuestionPath, "url: https://", "url: http://");

        _repo.AssertError(TestRepo.QuestionPath, "url:", "/sources/0/url: Value does not match the pattern \"^https://\"");
    }
}
