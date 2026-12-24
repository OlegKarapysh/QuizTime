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

        string target;
        try
        {
            // Git writes a symlink as a single relative path; only follow small single-line relative targets.
            if (new FileInfo(path).Length > 1024) return path;
            target = File.ReadAllText(path).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Find looks in every parent folder, so this can be an unrelated file that happens to have the name.
            return path;
        }

        if (target.Length == 0 || target.IndexOfAny(['\0', '\n', '\r']) >= 0 || Path.IsPathRooted(target)) return path;

        var resolved = Path.GetFullPath(target, Path.GetFullPath(root));
        return Directory.Exists(resolved) ? resolved : path;
    }

    /// <summary>
    /// Resolves a bank-relative path such as <c>checks/csharp-001/check.cs</c>, following a top-level
    /// git symlink pointer file when its first segment is one.
    /// </summary>
    public static string ResolvePath(string root, string relativePath)
    {
        var separator = relativePath.IndexOfAny(['/', '\\']);
        if (separator < 0) return ResolveDirectory(root, relativePath);

        return Path.Combine(ResolveDirectory(root, relativePath[..separator]), relativePath[(separator + 1)..]);
    }
}
