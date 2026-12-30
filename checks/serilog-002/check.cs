#:package Serilog@4.4.2
#:property PublishAot=false

// Check for serilog-002 (marked answer: b).
// Runs the question's job in a process of its own, with a sink that writes each batch to a file in place of the log
// server, and then the same job with each option's change. Every process must succeed. The question's job must lose its
// last event. An option matches if all four events arrive.

using System.Diagnostics;
using Serilog;
using Serilog.Configuration;
using Serilog.Core;
using Serilog.Events;

const string marked = "b";
string[] everything = ["Imported 1", "Imported 2", "Imported 3", "Import finished"];

if (args is [var job, var server])
{
    LogServerSink.Path = server;
    await (job == "question" ? QuestionAsync() : ChangedAsync(job));
    return 0;
}

var runs = await Task.WhenAll(new[] { "question", "a", "b", "c", "d" }.Select(async name =>
{
    var path = Path.GetTempFileName();
    try
    {
        using var process = Process.Start(Environment.ProcessPath!, [name, path]);
        await process.WaitForExitAsync();
        return (Name: name, process.ExitCode, Events: await File.ReadAllLinesAsync(path));
    }
    finally
    {
        File.Delete(path);
    }
}));

var question = runs[0];
var controls = runs.All(r => r.ExitCode == 0) && !question.Events.Contains("Import finished");
var observed = "events that arrive, of 4: " + string.Join(", ", runs.Select(r => $"{r.Name} {r.Events.Length}"));
var matching = runs.Skip(1).Where(r => controls && r.Events.SequenceEqual(everything)).Select(r => r.Name).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL serilog-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS serilog-002: {observed}; only option {marked} matches");
return 0;

static Task ImportAsync(string file) => Task.Delay(50);

// The question's job with one option's change.
static async Task ChangedAsync(string option)
{
    var root = new LoggerConfiguration()
        .WriteTo.Sink(new LogServerSink(), new BatchingOptions { BufferingTimeLimit = TimeSpan.FromSeconds(2) })
        .CreateLogger();
    if (option != "d") Log.Logger = root;
    var log = option switch
    {
        "c" => Log.ForContext<Program>(),
        "d" => root,
        _ => Log.Logger,
    };

    try
    {
        foreach (var file in new[] { "1", "2", "3" })
        {
            await ImportAsync(file);
            log.Information("Imported {File:l}", file);
        }

        log.Information("Import finished");
    }
    finally
    {
        if (option == "b") await Log.CloseAndFlushAsync();
    }

    if (option == "a") Environment.Exit(0);
}

static async Task QuestionAsync()
{
    string[] files = ["1", "2", "3"];

#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
Log.Logger = new LoggerConfiguration()
    .WriteTo.Sink(new LogServerSink(), new BatchingOptions { BufferingTimeLimit = TimeSpan.FromSeconds(2) })
    .CreateLogger();

foreach (var file in files)
{
    await ImportAsync(file);
    Log.Information("Imported {File}", file);
}

Log.Information("Import finished");
// --- end snippet statements ---
#pragma warning restore format
}

class LogServerSink : IBatchedLogEventSink
{
    public static string Path { get; set; } = "";

    public Task EmitBatchAsync(IReadOnlyCollection<LogEvent> batch) =>
        File.AppendAllLinesAsync(Path, batch.Select(e => e.RenderMessage()));

    public Task OnEmptyBatchAsync() => Task.CompletedTask;
}
