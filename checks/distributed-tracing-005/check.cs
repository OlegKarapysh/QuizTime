// Check for distributed-tracing-005 (marked answer: a).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

using System.Diagnostics;

var options = new Dictionary<string, string>
{
    ["a"] = "no activity, False/False, True/False",
    ["b"] = "no activity, no activity, True/False",
    ["c"] = "no activity, False/False, True/True",
    ["d"] = "no activity, True/False, True/False",
};
const string marked = "a";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var source = new ActivitySource("Shop.Billing");
var decision = ActivitySamplingResult.None;

using var listener = new ActivityListener
{
    ShouldListenTo = s => s.Name.StartsWith("Shop."),
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => decision,
};
ActivitySource.AddActivityListener(listener);

Print(source.StartActivity("Charge"));
decision = ActivitySamplingResult.PropagationData;
Print(source.StartActivity("Charge"));
decision = ActivitySamplingResult.AllData;
Print(source.StartActivity("Charge"));

static void Print(Activity? a)
{
    Console.WriteLine(a is null ? "no activity" : $"{a.IsAllDataRequested}/{a.Recorded}");
    a?.Dispose();
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-005: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-005: printed \"{printed}\", only option {marked} matches");
return 0;
