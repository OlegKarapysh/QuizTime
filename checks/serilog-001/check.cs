#:package Serilog@4.4.2
#:package Serilog.Sinks.Console@6.1.1
#:package Serilog.Sinks.File@8.0.0
#:property PublishAot=false

// Check for serilog-001 (marked answer: c).
// Logs one Debug and one Information event with the question's configuration, where both sinks must get only the
// second one, and then with each option's change. An option matches if the file gets both events and the console only
// the Information event.

using Serilog;
using Serilog.Events;

const string marked = "c";

var folder = Directory.CreateTempSubdirectory("serilog-001-").FullName;
var start = Environment.CurrentDirectory;
var stdout = Console.Out;
try
{
    Environment.CurrentDirectory = folder;
    var console = new StringWriter();
    Console.SetOut(console);

    // The question's file sink writes to import.txt in the current folder.
    Configure();
    var question = LogBothLevels(console);

    var results = new Dictionary<string, string>
    {
        ["a"] = With(c => c.WriteTo.Console().WriteTo.File("import.txt", restrictedToMinimumLevel: LogEventLevel.Verbose)),
        ["b"] = With(c => c.WriteTo.File("import.txt", restrictedToMinimumLevel: LogEventLevel.Debug).WriteTo.Console()),
        ["c"] = With(c => c.MinimumLevel.Debug()
            .WriteTo.Console(restrictedToMinimumLevel: LogEventLevel.Information)
            .WriteTo.File("import.txt", restrictedToMinimumLevel: LogEventLevel.Debug)),
        ["d"] = With(c => c.WriteTo.Console().WriteTo.Logger(inner => inner.MinimumLevel.Debug().WriteTo.File("import.txt"))),
    };
    Console.SetOut(stdout);

    var controls = question == "console [Information], file [Information]";
    var observed = $"the question's logger: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
    var matching = results.Where(r => controls && r.Value == "console [Information], file [Debug Information]").Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL serilog-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS serilog-001: {observed}; only option {marked} matches");
    return 0;

    string With(Func<LoggerConfiguration, LoggerConfiguration> configure)
    {
        Log.Logger = configure(new LoggerConfiguration()).CreateLogger();
        return LogBothLevels(console);
    }
}
finally
{
    Console.SetOut(stdout);
    Environment.CurrentDirectory = start;
    Directory.Delete(folder, recursive: true);
}

// Logs an event of each level and says which of them each sink got.
static string LogBothLevels(StringWriter console)
{
    Log.Debug("a Debug event");
    Log.Information("an Information event");
    Log.CloseAndFlush();
    var file = File.Exists("import.txt") ? File.ReadAllText("import.txt") : "";
    File.Delete("import.txt");
    var result = $"console [{Levels(console.ToString())}], file [{Levels(file)}]";
    console.GetStringBuilder().Clear();
    return result;
}

static string Levels(string text) =>
    string.Join(' ', new[] { "Debug", "Information" }.Where(level => text.Contains($"{level} event")));

static void Configure()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.File("import.txt", restrictedToMinimumLevel: LogEventLevel.Debug)
    .CreateLogger();
// --- end snippet statements ---
#pragma warning restore format
}
