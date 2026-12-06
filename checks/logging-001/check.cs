#:package Microsoft.Extensions.Logging@10.0.15

// Check for logging-001 (marked answer: c).
// Runs the question's ShippingService unchanged twice:
// 1. Information enabled, with a provider that records the structured state it receives: which properties
//    reach a provider, and what the message template is.
// 2. Minimum level Warning (Information off), with the service's logger wrapped so the check sees the state
//    the call hands to the logger before the logger filters it: was the text already built?
// Passes only if exactly one option matches what was observed and it is the marked one.

using Microsoft.Extensions.Logging;

const string marked = "c";

var recorder = new RecordingProvider();
using (var infoFactory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Information).AddProvider(recorder)))
    new ShippingService(infoFactory.CreateLogger<ShippingService>()).MarkShipped(17, "Parcelo");

var silent = new RecordingProvider();
using var warnFactory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning).AddProvider(silent));
var spy = new SpyLogger<ShippingService>(warnFactory.CreateLogger<ShippingService>());
new ShippingService(spy).MarkShipped(17, "Parcelo");

if (recorder.Entries.Count != 1 || silent.Entries.Count != 0 || spy.Calls != 1 || spy.EnabledAtCall != false)
{
    Console.Error.WriteLine($"FAIL logging-001: setup broken (recorded {recorder.Entries.Count}, filtered recorded {silent.Entries.Count}, spy calls {spy.Calls}, enabled {spy.EnabledAtCall}); expected 1, 0, 1, False");
    return 1;
}

var entry = recorder.Entries[0];
var keys = entry.Select(kv => kv.Key).ToArray();
var template = entry.FirstOrDefault(kv => kv.Key == "{OriginalFormat}").Value as string;
const string finishedText = "Order 17 shipped via Parcelo";
var builtWhileOff = spy.TemplateAtCall == finishedText;
var observed = $"properties [{string.Join(", ", keys)}]; template \"{template}\"; text built with Information off: {builtWhileOff}";

var options = new Dictionary<string, bool>
{
    ["a"] = keys.Any(k => k.Equals("orderId", StringComparison.OrdinalIgnoreCase)),
    ["b"] = keys.Any(k => k is "0" or "1" or "{0}" or "{1}"),
    ["c"] = keys is ["{OriginalFormat}"] && template == finishedText && builtWhileOff,
    ["d"] = !builtWhileOff,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL logging-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS logging-001: {observed}, only option {marked} matches");
return 0;

sealed class RecordingProvider : ILoggerProvider, ILogger
{
    public List<List<KeyValuePair<string, object?>>> Entries { get; } = [];

    public ILogger CreateLogger(string categoryName) => this;

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add(state is IReadOnlyList<KeyValuePair<string, object?>> list ? [.. list] : []);
}

sealed class SpyLogger<T>(ILogger inner) : ILogger<T>
{
    public int Calls { get; private set; }

    public bool? EnabledAtCall { get; private set; }

    public string? TemplateAtCall { get; private set; }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Calls++;
        EnabledAtCall = inner.IsEnabled(logLevel);
        TemplateAtCall = (state as IReadOnlyList<KeyValuePair<string, object?>>)?.FirstOrDefault(kv => kv.Key == "{OriginalFormat}").Value as string;
        inner.Log(logLevel, eventId, state, exception, formatter);
    }
}

// --- snippet types ---
public sealed class ShippingService(ILogger<ShippingService> logger)
{
    public void MarkShipped(int orderId, string carrier)
    {
        // ... save the shipment ...
        logger.LogInformation($"Order {orderId} shipped via {carrier}");
    }
}
