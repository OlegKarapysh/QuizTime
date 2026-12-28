// Check for distributed-tracing-008 (marked answer: c).
// Runs the question's program unchanged, with no listener, and matches what it prints against the options; if it
// threw (option b), the unhandled-exception handler reports the failure. Control: the same loop with a listener for
// the source saves both files, so the missing listener is what skips the work.

using System.Diagnostics;

const string marked = "c";
var stdout = Console.Out;
var output = new StringWriter();
Console.SetOut(output);
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Console.SetOut(stdout);
    Console.Error.WriteLine($"FAIL distributed-tracing-008: the program threw {e.ExceptionObject.GetType().Name}, as option b says; marked {marked}");
    Environment.Exit(1);
};

// --- snippet statements ---
var source = new ActivitySource("Shop.Import");
var saved = 0;

foreach (var file in new[] { "north.csv", "south.csv" })
{
    using var activity = source.StartActivity("ImportFile");
    activity?.SetTag("import.file", file);
    activity?.SetTag("import.rows", SaveRows(file));
}

Console.WriteLine($"Saved {saved} files");

int SaveRows(string file)
{
    saved++;
    return 120; // rows saved from the file
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = output.ToString().Trim();

ActivitySource.AddActivityListener(new ActivityListener
{
    ShouldListenTo = s => s.Name == "Shop.Import",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
});
saved = 0;
foreach (var file in new[] { "north.csv", "south.csv" })
{
    using var activity = source.StartActivity("ImportFile");
    activity?.SetTag("import.rows", SaveRows(file));
}

var observed = $"printed \"{printed}\"; with a listener, saved {saved}";
if (saved != 2)
{
    Console.Error.WriteLine($"FAIL distributed-tracing-008: {observed}; expected the control to save 2 files");
    return 1;
}

var options = new Dictionary<string, bool>
{
    ["a"] = printed == "Saved 2 files",
    ["b"] = false, // an exception never gets here
    ["c"] = printed == "Saved 0 files",
    ["d"] = printed == "Saved 1 files",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-008: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-008: {observed}; only option {marked} matches");
return 0;
