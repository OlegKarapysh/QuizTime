#:package Microsoft.Extensions.Logging.Console@10.0.16
#:property PublishAot=false

// Check for logging-005 (marked answer: b).
// Runs the question's fragment unchanged against the simple console logger with scopes on, and reads which of the
// three lines carry "Order 17". Passes only if exactly one option matches. Options a and c both say "Accepted only".
// Control: with the execution context's flow suppressed, the same task logs without the scope, so the captured
// context is what carries it. The mail call is a delay; the control and the result don't depend on its length.

using Microsoft.Extensions.Logging;

const string marked = "b";
var stdout = Console.Out;
var output = new StringWriter();
Console.SetOut(output);
var factory = LoggerFactory.Create(b => b.AddSimpleConsole(o => { o.IncludeScopes = true; o.SingleLine = true; }));
var logger = factory.CreateLogger("Shop.Orders");

// --- snippet statements ---
Task receipt;
using (logger.BeginScope("Order {OrderId}", 17))
{
    logger.LogInformation("Accepted");
    receipt = Task.Run(SendReceiptAsync);
}

logger.LogInformation("Closed");
await receipt;

async Task SendReceiptAsync()
{
    await Task.Delay(300); // stands in for the mail service
    logger.LogInformation("Receipt sent");
}
// --- end snippet statements ---

Task control;
using (logger.BeginScope("Order {OrderId}", 17))
using (ExecutionContext.SuppressFlow())
    control = Task.Run(() => logger.LogInformation("Suppressed"));
control.Wait();

factory.Dispose(); // flushes the console logger
Console.SetOut(stdout);

var (accepted, closed, receiptSent, suppressed) = (HasScope("Accepted"), HasScope("Closed"), HasScope("Receipt sent"), HasScope("Suppressed"));
var observed = $"scope on Accepted {accepted}, Closed {closed}, Receipt sent {receiptSent}; with the flow suppressed {suppressed}";
var options = new Dictionary<string, bool>
{
    ["a"] = accepted && !closed && !receiptSent,
    ["b"] = accepted && !closed && receiptSent && !suppressed,
    ["c"] = accepted && !closed && !receiptSent,
    ["d"] = accepted && closed && receiptSent,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL logging-005: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS logging-005: {observed}; only option {marked} matches");
return 0;

bool HasScope(string message) =>
    output.ToString().Split('\n', StringSplitOptions.TrimEntries).Single(l => l.EndsWith(message)).Contains("Order 17");
