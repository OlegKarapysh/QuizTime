namespace QuizBank.Tests;

public sealed class RepoRootTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void RepoRoot_resolves_symlink_pointers_from_relative_paths()
    {
        // Next to the test assembly, not in the temp folder: on Windows that can be on another drive, and no
        // relative path leads from one drive to another.
        var bank = Path.Combine(AppContext.BaseDirectory, $"relative-root-{Guid.NewGuid():N}");
        try
        {
            var schema = Directory.CreateDirectory(Path.Combine(bank, "schema")).FullName;
            File.WriteAllText(Path.Combine(schema, "question.schema.json"), "{}");
            var mirror = Directory.CreateDirectory(Path.Combine(bank, "mirror")).FullName;
            File.WriteAllText(Path.Combine(mirror, "schema"), "../schema");

            var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), mirror);
            Assert.False(Path.IsPathRooted(relative));
            Assert.True(RepoRoot.IsRoot(relative));
            Assert.Equal(schema, RepoRoot.ResolveDirectory(relative, "schema"));
        }
        finally
        {
            Directory.Delete(bank, recursive: true);
        }
    }

    [Fact]
    public void RepoRoot_skips_an_unreadable_file_where_a_pointer_could_be()
    {
        // Find looks in every parent folder, so it can meet an unrelated file named schema that it can't open.
        var nested = Directory.CreateDirectory(Path.Combine(_repo.Root, "nested")).FullName;
        using var locked = new FileStream(Path.Combine(nested, "schema"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        Assert.Equal(_repo.Root, RepoRoot.Find(nested));
    }

    [Theory]
    [InlineData("rooted")]
    [InlineData("../schema\nextra")]
    [InlineData("../schema\0")]
    [InlineData("oversized")]
    [InlineData("../missing-folder")]
    public void RepoRoot_ignores_invalid_symlink_pointer_files(string kind)
    {
        var mirror = Path.Combine(_repo.Root, "mirror");
        Directory.CreateDirectory(mirror);
        var content = kind switch
        {
            "rooted" => Path.Combine(_repo.Root, "schema"),
            "oversized" => new string('a', 1025),
            _ => kind,
        };
        var pointerFile = Path.Combine(mirror, "schema");
        File.WriteAllText(pointerFile, content);

        Assert.Equal(pointerFile, RepoRoot.ResolveDirectory(mirror, "schema"));
        Assert.False(RepoRoot.IsRoot(mirror));
    }

    [Fact]
    public void Root_is_found_from_a_folder_inside_the_repo_and_nowhere_else()
    {
        Assert.Equal(_repo.Root, RepoRoot.Find(Path.Combine(_repo.Root, "questions", "sample")));
        Assert.Null(RepoRoot.Find(Path.GetPathRoot(_repo.Root)!));
    }
}
