#:package Microsoft.Extensions.Logging.Console@10.0.16
#:property PublishAot=false

// Check for logging-003 (marked answer: d).
// Runs the question's program unchanged, captures the console logger's output, and reads the scopes printed before
// each message. Passes only if exactly one option matches the scopes of the second "Imported" line and of "Finished".
// Control: the same loop with each scope in a using block gives option a's result, so the missing using is the cause.

using Microsoft.Extensions.Logging;

const string marked = "d";
var stdout = Console.Out;
var output = new StringWriter();
Console.SetOut(output);

// --- snippet statements ---
using var factory = LoggerFactory.Create(b => b.AddSimpleConsole(o =>
{
    o.IncludeScopes = true;
    o.SingleLine = true;
}));
var logger = factory.CreateLogger("Shop.Import");

foreach (var file in new[] { "a.csv", "b.csv" })
{
    logger.BeginScope("File {File}", file);
    logger.LogInformation("Imported");
}

logger.LogInformation("Finished");
// --- end snippet statements ---

factory.Dispose(); // flushes the console logger
var lines = output.ToString();

var controlOutput = new StringWriter();
Console.SetOut(controlOutput);
using (var controlFactory = LoggerFactory.Create(b => b.AddSimpleConsole(o => { o.IncludeScopes = true; o.SingleLine = true; })))
{
    var controlLogger = controlFactory.CreateLogger("Shop.Import");
    foreach (var file in new[] { "a.csv", "b.csv" })
    {
        using (controlLogger.BeginScope("File {File}", file))
            controlLogger.LogInformation("Imported");
    }

    controlLogger.LogInformation("Finished");
}

Console.SetOut(stdout);

var (imported, finished) = (Scopes(lines, "Imported"), Scopes(lines, "Finished"));
var control = (Scopes(controlOutput.ToString(), "Imported"), Scopes(controlOutput.ToString(), "Finished"));
var observed = $"second Imported has [{imported}], Finished has [{finished}]; with using: [{control.Item1}], [{control.Item2}]";
if (control != ("b.csv", ""))
{
    Console.Error.WriteLine($"FAIL logging-003: {observed}; expected the control to have [b.csv], []");
    return 1;
}

var options = new Dictionary<string, bool>
{
    ["a"] = imported == "b.csv" && finished == "",
    ["b"] = imported == "b.csv" && finished == "b.csv",
    ["c"] = imported == "a.csv b.csv" && finished == "",
    ["d"] = imported == "a.csv b.csv" && finished == "a.csv b.csv",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL logging-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS logging-003: {observed}; only option {marked} matches");
return 0;

// The file names in the scopes of the last line that ends with the message, in order.
static string Scopes(string output, string message)
{
    var line = output.Split('\n', StringSplitOptions.TrimEntries).Last(l => l.EndsWith(message));
    return string.Join(" ", line.Split(' ').Where(w => w.EndsWith(".csv")));
}
