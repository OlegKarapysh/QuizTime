namespace QuizBank;

public static class RepoRoot
{
    /// <summary>The nearest directory at or above <paramref name="start"/> that holds schema/question.schema.json.</summary>
    public static string? Find(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (IsRoot(directory.FullName)) return directory.FullName;
        }

        return null;
    }

    public static bool IsRoot(string directory) =>
        File.Exists(Path.Combine(ResolveDirectory(directory, "schema"), "question.schema.json"));

    /// <summary>
    /// Resolves a top-level folder under <paramref name="root"/>, following a relative path stored in a plain
    /// file when git checked out a directory symlink without symlinks enabled (the Windows default).
    /// </summary>
    public static string ResolveDirectory(string root, string folder)
    {
        var path = Path.Combine(root, folder);
        if (Directory.Exists(path) || !File.Exists(path)) return path;

        // Git writes a symlink as a single relative path; only follow small single-line relative targets.
        if (new FileInfo(path).Length > 1024) return path;
        var target = File.ReadAllText(path).Trim();
        if (target.Length == 0 || target.Contains('\n') || target.Contains('\r') || Path.IsPathRooted(target)) return path;

        var resolved = Path.GetFullPath(target, root);
        return Directory.Exists(resolved) ? resolved : path;
    }
}
