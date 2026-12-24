using QuizBank.Validation;

namespace QuizBank.Tests;

public sealed class BankValidatorTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void Real_repo_is_valid()
    {
        var report = BankValidator.Validate(RealRepo.Root);

        Assert.Empty(report.Errors);
        Assert.True(report.Questions > 0);
    }

    [Fact]
    public void Calibration_repo_is_valid()
    {
        var report = BankValidator.Validate(Path.Combine(RealRepo.Root, "calibration"));

        Assert.Empty(report.Errors);
        Assert.True(report.Questions > 0);
    }

    [Fact]
    public void Symlink_pointer_directories_are_followed()
    {
        _repo.Replace(TestRepo.QuestionPath, "options:", CheckSnippetTests.CSharpCode);
        _repo.Write(TestRepo.CheckPath, CheckSnippetTests.CSharpCheck);

        var mirror = Path.Combine(_repo.Root, "mirror");
        Directory.CreateDirectory(mirror);
        File.WriteAllText(Path.Combine(mirror, "schema"), "../schema");
        File.WriteAllText(Path.Combine(mirror, "roadmaps"), "../roadmaps");
        File.WriteAllText(Path.Combine(mirror, "concepts"), "../concepts");
        File.WriteAllText(Path.Combine(mirror, "checks"), "../checks");
        _repo.Write("mirror/" + TestRepo.QuestionPath, File.ReadAllText(Path.Combine(_repo.Root, TestRepo.QuestionPath)));

        Assert.True(RepoRoot.IsRoot(mirror));
        var report = BankValidator.Validate(mirror);

        Assert.Empty(report.Errors);
        Assert.Equal((1, 3, 1, 1), (report.Roadmaps, report.Nodes, report.Concepts, report.Questions));

        _repo.Write(TestRepo.CheckPath, CheckSnippetTests.CSharpCheck.Replace("Console.WriteLine(total);", "Console.WriteLine(total + 1);"));
        var snippetReport = BankValidator.Validate(mirror);
        Assert.Contains(snippetReport.Errors, e => e.File == TestRepo.CheckPath && e.Message.Contains("The snippet differs"));

        _repo.Write(TestRepo.CheckPath, CheckSnippetTests.CSharpCheck);
        _repo.Write("mirror/private/denylist.txt", "Sample\n");
        var denylistReport = BankValidator.Validate(mirror);
        Assert.Contains(denylistReport.Errors, e => e.File == TestRepo.RoadmapPath);
    }

    [Fact]
    public void Sample_repo_is_valid()
    {
        var report = _repo.Validate();

        Assert.Empty(report.Errors);
        Assert.Equal((1, 3, 1, 1), (report.Roadmaps, report.Nodes, report.Concepts, report.Questions));
    }
}
