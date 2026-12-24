using QuizBank.Checks;

namespace QuizBank.Tests;

/// <summary>Tests that change the process's environment variables, so nothing may run at the same time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentVariables
{
    public const string Name = "Environment variables";
}

/// <summary>Starting the server when that goes wrong. None of these tests needs Docker.</summary>
[Collection(EnvironmentVariables.Name)]
public sealed class PostgresServerTests : IDisposable
{
    private readonly Dictionary<string, string?> _original = [];
    private readonly string _folder = Directory.CreateTempSubdirectory("quizbank-tests-").FullName;

    public void Dispose()
    {
        foreach (var (name, value) in _original) Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("postgres://quiz:secret@localhost:5432/quiz", "QUIZTIME_PG is not a connection string that Npgsql can read; ")]
    [InlineData("postgres://quiz:secret@localhost:5432/quiz?sslmode=require", "QUIZTIME_PG is not a connection string that Npgsql can read; ")]
    [InlineData("Host=no-such-host.invalid;Username=quiz;Password=secret", "Could not connect to PostgreSQL from QUIZTIME_PG: ")]
    [InlineData("Host=127.0.0.1;Port=1;Username=quiz;Password=secret", "Could not connect to PostgreSQL from QUIZTIME_PG: ")]
    public async Task Unusable_QUIZTIME_PG_is_an_environment_error(string connectionString, string message)
    {
        Set(PostgresServer.ConnectionVariable, connectionString);

        var error = await Assert.ThrowsAsync<EnvironmentException>(() =>
            PostgresServer.StartAsync(TextWriter.Null, TestContext.Current.CancellationToken));

        Assert.StartsWith(message, error.Message);
        Assert.DoesNotContain("secret", error.Message);
    }

    [Fact]
    public async Task Cancelled_start_removes_the_container_docker_may_have_made()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Runs sh.");

        // A docker that logs its arguments and, like one that pulls the image first, doesn't return from run.
        var log = Path.Combine(_folder, "docker.log");
        var docker = Path.Combine(_folder, "docker");
        await File.WriteAllTextAsync(docker, $"#!/bin/sh\necho \"$@\" >> '{log}'\n[ \"$1\" != run ] || sleep 60\n", TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Set("PATH", $"{_folder}:{Environment.GetEnvironmentVariable("PATH")}");
        Set(PostgresServer.ConnectionVariable, null);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var start = PostgresServer.StartAsync(TextWriter.Null, cancellation.Token);
        while (!File.Exists(log) || new FileInfo(log).Length == 0) await Task.Delay(20, TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);

        var calls = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);
        var run = calls[0].Split(' ');
        var name = run[Array.IndexOf(run, "--name") + 1];
        Assert.StartsWith("quiztime-run-checks-", name);
        Assert.Equal([$"rm --force {name}"], calls[1..]);
    }

    private void Set(string name, string? value)
    {
        _original.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }
}
