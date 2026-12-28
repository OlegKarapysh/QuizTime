#:package OpenTelemetry@1.22.0
#:package OpenTelemetry.Exporter.InMemory@1.22.0
#:property PublishAot=false

// Check for metrics-004 (marked answer: d).
// Sends 10, 5 and 8 emails through the question's class, with a collection after each, and records the totals that the
// OpenTelemetry SDK exports with cumulative temporality. As controls, a callback that returns the running total, and a
// Counter<long> that gets one Add per email, must both export 10, 15 and 23.

using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Metrics;

const string marked = "d";

// The question's class creates its instrument on its own static meter, which the provider finds by the same name.
var question = Export("Shop.Email", _ => new EmailMetrics().Sent);
var runningTotal = Export("Control.RunningTotal", meter =>
{
    long sent = 0;
    meter.CreateObservableCounter("shop.emails.sent", () => Volatile.Read(ref sent));
    return () => Interlocked.Increment(ref sent);
});
var counter = Export("Control.Counter", meter =>
{
    var sent = meter.CreateCounter<long>("shop.emails.sent");
    return () => sent.Add(1);
});

var observed = $"exported totals [{question}]; with a running total [{runningTotal}], with a Counter [{counter}]";
var controls = (runningTotal, counter) == ("10, 15, 23", "10, 15, 23");
var options = new Dictionary<string, bool>
{
    ["a"] = controls && question == "10, 15, 23",
    ["b"] = controls && question == "0, 0, 0",
    ["c"] = controls && question == "10, 10, 10",
    ["d"] = controls && question == "10, 5, 8",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL metrics-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS metrics-004: {observed}; only option {marked} matches");
return 0;

// The value that the SDK exports for the metric after each of the three minutes.
static string Export(string meterName, Func<Meter, Action> create)
{
    var exported = new List<MetricSnapshot>();
    using var meter = new Meter(meterName);
    using var provider = Sdk.CreateMeterProviderBuilder().AddMeter(meterName).AddInMemoryExporter(exported).Build();
    var sent = create(meter);
    foreach (var emails in new[] { 10, 5, 8 })
    {
        for (var i = 0; i < emails; i++) sent();
        provider.ForceFlush();
    }

    return string.Join(", ", exported.Select(m => m.MetricPoints.Single().GetSumLong()));
}

// --- snippet types ---
public sealed class EmailMetrics
{
    static readonly Meter Meter = new("Shop.Email");
    long _sent;

    public EmailMetrics() => Meter.CreateObservableCounter(
        "shop.emails.sent",
        () => Interlocked.Exchange(ref _sent, 0));

    public void Sent() => Interlocked.Increment(ref _sent);
}
