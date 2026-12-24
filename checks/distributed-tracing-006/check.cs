// Check for distributed-tracing-006 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if exactly one option matches
// the real output and it is the marked one. A control starts a span in a synchronous helper and asserts that it does
// become the caller's current span, so the async method is what keeps "Reserve" from flowing back. It also asserts
// that "Reserve" is a child of "Order", so it's a sibling of "Charge".

using System.Diagnostics;

var options = new Dictionary<string, string>
{
    ["a"] = "Reserve, Charge, Reserve",
    ["b"] = "Order, Charge, Order",
    ["c"] = "Reserve, Charge, Order",
    ["d"] = "Order, Charge, Reserve",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var source = new ActivitySource("Shop.Orders");
using var listener = new ActivityListener
{
    ShouldListenTo = s => s.Name == "Shop.Orders",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
};
ActivitySource.AddActivityListener(listener);

using var order = source.StartActivity("Order");

using var reserve = await BeginStepAsync("Reserve");
Console.WriteLine(Activity.Current?.OperationName);

using var charge = source.StartActivity("Charge");
Console.WriteLine(Activity.Current?.OperationName);
Console.WriteLine(charge?.Parent?.OperationName);

async Task<Activity?> BeginStepAsync(string name)
{
    var step = source.StartActivity(name);
    await Task.Delay(1); // stands in for saving the step
    return step;
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

var reserveParent = reserve?.Parent?.OperationName;
using var control = BeginStep("Control");
var syncHelperFlowsBack = Activity.Current == control;

if (matching is not [marked] || reserveParent != "Order" || !syncHelperFlowsBack)
{
    Console.Error.WriteLine($"FAIL distributed-tracing-006: printed \"{printed}\"; Reserve's parent {reserveParent}; sync helper's span current in the caller: {syncHelperFlowsBack}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-006: printed \"{printed}\", only option {marked} matches; Reserve's parent is {reserveParent}; a synchronous helper's span does become the caller's current span");
return 0;

Activity? BeginStep(string name) => source.StartActivity(name);
