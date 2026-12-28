// Check for distributed-tracing-009 (marked answer: d).
// Runs the question's fragment unchanged with a listener that samples every activity, and matches the printed parents
// against the options. Exactly one option must match, and it must be the marked one.

using System.Diagnostics;

const string marked = "d";
var source = new ActivitySource("Shop.Orders");
ActivitySource.AddActivityListener(new ActivityListener
{
    ShouldListenTo = _ => true,
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
});

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
using var order = source.StartActivity("Order");

string?[] parents = await Task.WhenAll(StepAsync("Reserve"), StepAsync("Charge"));

using var ship = source.StartActivity("Ship");
Console.WriteLine($"{parents[0]}, {parents[1]}, {ship?.Parent?.OperationName}");

async Task<string?> StepAsync(string name)
{
    using var step = source.StartActivity(name);
    await Task.Delay(50); // stands in for calling another service
    return step?.Parent?.OperationName;
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var observed = $"printed \"{printed}\"";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "Order, Reserve, Order",
    ["b"] = printed == "Order, Reserve, Charge",
    ["c"] = printed == "Order, Order, Charge",
    ["d"] = printed == "Order, Order, Order",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-009: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-009: {observed}; only option {marked} matches");
return 0;
