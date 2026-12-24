using QuizBank.Validation;

namespace QuizBank.Tests;

public sealed class DenylistTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void Denylisted_name_is_reported_without_repeating_it()
    {
        _repo.Write("private/denylist.txt", "# Clients\nContoso\n");
        _repo.Replace(TestRepo.QuestionPath, "stem: What does this print?", "stem: What does the Contoso app print?");

        var report = _repo.Validate();

        var error = Assert.Single(report.Errors);
        Assert.Equal(
            $"{TestRepo.QuestionPath}:{_repo.LineOf(TestRepo.QuestionPath, "stem:")}:21: Matches the name on line 2 of the denylist; " +
            "use a neutral name such as Shop, Orders or Billing.",
            error.ToString());
        Assert.True(report.DenylistChecked);
    }

    [Theory]
    [InlineData("the contoso app", true)]
    [InlineData("CONTOSO's orders", true)]
    [InlineData("Contoso.Orders", true)]
    [InlineData("class ContosoShop", true)]
    [InlineData("var myContosoClient", true)]
    [InlineData("MyContoso", true)]
    [InlineData("Contosos", false)]
    [InlineData("contososhop", false)]
    [InlineData("NotContosoLike", true)]
    [InlineData("interface IContosoClient", true)]
    [InlineData("CONTOSOOrders", true)]
    [InlineData("SCONTOSO", false)]
    public void Denylist_matches_whole_words_and_camel_case_parts_in_any_case(string text, bool matches)
    {
        var denylist = Denylist.Parse(["Contoso"]);

        Assert.Equal(matches, denylist.Matches(text).Any());
    }

    [Theory]
    [InlineData("the Contoso Billing app", true)]
    [InlineData("built for Contoso\n  Billing", true)]
    [InlineData("// built for Contoso\n// Billing", true)]
    [InlineData("contoso-billing", true)]
    [InlineData("class ContosoBillingClient", true)]
    [InlineData("Built for Contoso. Billing runs at night.", false)]
    [InlineData("Contoso billings", false)]
    public void Denylisted_name_of_two_words_is_found_however_they_are_joined(string text, bool matches)
    {
        var denylist = Denylist.Parse(["Contoso Billing"]);

        Assert.Equal(matches, denylist.Matches(text).Any());
    }

    [Fact]
    public async Task Linked_worktree_uses_the_denylist_of_the_main_checkout()
    {
        await _repo.CommitAllAsync();
        var worktree = Path.Combine(_repo.Root, ".claude", "worktrees", "feature");
        await _repo.GitAsync("worktree", "add", "--quiet", "-b", "feature", worktree);
        _repo.Write("private/denylist.txt", "print\n");

        var report = BankValidator.Validate(worktree);

        Assert.True(report.DenylistChecked);
        Assert.Contains(report.Errors, e => e.File == TestRepo.QuestionPath && e.Message.StartsWith("Matches the name on line 1"));
    }

    [Fact]
    public void Denylist_covers_checks()
    {
        _repo.Write("private/denylist.txt", "Contoso\n");
        _repo.Write(TestRepo.CheckPath, "// Contoso\nreturn 0;\n");

        _repo.AssertError(TestRepo.CheckPath, "// Contoso", "Matches the name on line 1 of the denylist");
    }

    [Fact]
    public void Denylist_can_live_outside_the_root()
    {
        // The pre-commit hook validates a copy of the staged files, which has no private/ folder.
        using var other = new TestRepo();
        other.Write("private/denylist.txt", "print\n");

        var report = BankValidator.Validate(_repo.Root, Path.Combine(other.Root, "private", "denylist.txt"));

        Assert.Contains(report.Errors, e => e.File == TestRepo.QuestionPath && e.Message.StartsWith("Matches the name on line 1"));
    }

    [Fact]
    public void Missing_denylist_skips_the_name_check()
    {
        var report = _repo.Validate();

        Assert.False(report.DenylistChecked);
    }

    [Fact]
    public void Blank_denylist_lines_match_nothing_but_count()
    {
        _repo.Write("private/denylist.txt", "\n   \nContoso\n");
        Assert.Empty(_repo.Validate().Errors);

        _repo.Replace(TestRepo.QuestionPath, "stem: What does this print?", "stem: What does the Contoso app print?");

        _repo.AssertError(TestRepo.QuestionPath, "stem:", "Matches the name on line 3 of the denylist;");
    }
}
