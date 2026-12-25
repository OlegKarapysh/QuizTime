using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace QuizBank;

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr, bool TimedOut)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;

    /// <summary>Why the program failed, for an error message.</summary>
    /// <param name="errorLine">The line of its output that says so; null when it printed none.</param>
    public string FailureReason(string? errorLine) =>
        TimedOut ? "it timed out" : errorLine ?? string.Create(CultureInfo.InvariantCulture, $"exit code {ExitCode}");
}

public static class ProcessRunner
{
    /// <summary>
    /// Runs a program to completion and captures its output. On timeout the whole process tree is killed and the
    /// output is dropped. Throws <see cref="EnvironmentException"/> when the program isn't installed.
    /// </summary>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        if (environment is not null)
        {
            foreach (var (name, value) in environment)
                startInfo.Environment[name] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new EnvironmentException($"Could not start '{fileName}': {e.Message}. Is it installed and on PATH?");
        }

        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
            // A child that inherited the pipes can keep them open after the program exits, so the timeout covers them too.
            await Task.WhenAll(stdout, stderr).WaitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            return new ProcessResult(process.ExitCode, "", "", TimedOut: true);
        }

        return new ProcessResult(process.ExitCode, await stdout, await stderr, TimedOut: false);
    }
}
