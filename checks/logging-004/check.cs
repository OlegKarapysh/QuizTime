#:package Microsoft.Extensions.Logging@10.0.16
#:property PublishAot=false

// Check for logging-004 (marked answer: a).
// Runs the question's fragment unchanged with a check-only provider that records each entry's structured state: the
// template ({OriginalFormat}) and the named properties. Passes only if exactly one option matches the number of
// distinct templates and the property names. Control: the constant template from the explanation gives one template
// with OrderId and Carrier.

using Microsoft.Extensions.Logging;

const string marked = "a";
var capture = new Capture();
using var factory = LoggerFactory.Create(b => b.AddProvider(capture));
var logger = factory.CreateLogger("Shop.Shipping");

// --- snippet statements ---
foreach (var (orderId, carrier) in new[] { (41, "North"), (42, "South"), (43, "North") })
{
    logger.LogInformation($"Order {orderId} shipped via {{Carrier}}", carrier);
}
// --- end snippet statements ---

var (templates, names) = capture.Take();
logger.LogInformation("Order {OrderId} shipped via {Carrier}", 41, "North");
logger.LogInformation("Order {OrderId} shipped via {Carrier}", 42, "South");
var control = capture.Take();
var observed = $"{templates.Length} templates (first \"{templates[0]}\"), properties [{names}]; control: {control.Templates.Length} template, properties [{control.Names}]";
if (control.Templates.Length != 1 || control.Names != "OrderId, Carrier")
{
    Console.Error.WriteLine($"FAIL logging-004: {observed}; expected the control to have 1 template with OrderId, Carrier");
    return 1;
}

var options = new Dictionary<string, bool>
{
    ["a"] = templates.Length == 3 && names == "Carrier",
    ["b"] = templates.Length == 1 && names == "orderId, Carrier",
    ["c"] = templates.Length == 1 && names == "Carrier",
    ["d"] = templates.Length == 3 && names == "",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL logging-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS logging-004: {observed}; only option {marked} matches");
return 0;

sealed class Capture : ILoggerProvider, ILogger
{
    readonly List<KeyValuePair<string, object?>[]> _entries = [];

    public (string[] Templates, string Names) Take()
    {
        var templates = _entries.Select(e => (string)e.Single(p => p.Key == "{OriginalFormat}").Value!).Distinct().ToArray();
        var names = _entries.SelectMany(e => e).Select(p => p.Key).Where(k => k != "{OriginalFormat}").Distinct().ToArray();
        _entries.Clear();
        return (templates, string.Join(", ", names));
    }

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Add([.. (IEnumerable<KeyValuePair<string, object?>>)state!]);
    public void Dispose() { }
}
