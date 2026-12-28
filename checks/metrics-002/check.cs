#:package OpenTelemetry@1.22.0
#:package OpenTelemetry.Exporter.InMemory@1.22.0
#:property PublishAot=false

// Check for metrics-002 (marked answer: d).
// Records two sets of 20 checkouts through each option's instruments and compares what the SDK exports. The sets have
// the same count, the same sum and the same last value, but their 95th percentiles are 1 s and 2.4 s. An option gives
// the backend enough data only if its export differs between the sets. The question's own class runs unchanged too.

using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Metrics;

const string marked = "d";
double[] even = [.. Enumerable.Repeat(1.0, 20)];
double[] slowTail = [.. Enumerable.Repeat(0.825, 16), 1.0, 2.4, 2.4, 1.0];
if (P95(even) != 1.0 || P95(slowTail) != 2.4 || Math.Abs(even.Sum() - slowTail.Sum()) > 1e-9 || even.Last() != slowTail.Last())
{
    Console.Error.WriteLine($"FAIL metrics-002: the two sets don't differ in the 95th percentile only ({P95(even)}, {P95(slowTail)}, {even.Sum()}, {slowTail.Sum()})");
    return 1;
}

var tellsApart = new Dictionary<string, bool>
{
    ["question"] = TellsApart(_ => new CheckoutMetrics().Completed),
    ["a"] = TellsApart(meter =>
    {
        var durations = meter.CreateCounter<double>("duration");
        var checkouts = meter.CreateCounter<long>("checkouts");
        return duration => { durations.Add(duration.TotalMilliseconds); checkouts.Add(1); };
    }),
    ["b"] = TellsApart(meter =>
    {
        var last = 0.0;
        meter.CreateObservableGauge("last", () => last);
        return duration => last = duration.TotalMilliseconds;
    }),
    ["c"] = TellsApart(meter =>
    {
        var durations = meter.CreateUpDownCounter<double>("duration");
        return duration => durations.Add(duration.TotalMilliseconds);
    }),
    ["d"] = TellsApart(meter =>
    {
        var durations = meter.CreateHistogram<double>("duration");
        return duration => durations.Record(duration.TotalMilliseconds);
    }),
};
var observed = "exports differ between a 95th percentile of 1 s and 2.4 s: " + string.Join(", ", tellsApart.Select(t => $"{t.Key} {t.Value}"));
var options = tellsApart.Where(t => t.Key != "question").ToDictionary(t => t.Key, t => t.Value && !tellsApart["question"]);
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL metrics-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS metrics-002: {observed}; only option {marked} matches");
return 0;

static double P95(double[] values) => values.Order().ElementAt((int)Math.Ceiling(0.95 * values.Length) - 1);

static bool TellsApart(Func<Meter, Action<TimeSpan>> instrument)
{
    double[] even = [.. Enumerable.Repeat(1.0, 20)];
    double[] slowTail = [.. Enumerable.Repeat(0.825, 16), 1.0, 2.4, 2.4, 1.0];
    return Export(instrument, even) != Export(instrument, slowTail);
}

// What the SDK exports for these durations, as text: sums, last values, histogram counts, sums and buckets.
static string Export(Func<Meter, Action<TimeSpan>> instrument, double[] seconds)
{
    var exported = new List<MetricSnapshot>();
    using var meter = new Meter("Shop.Checkout.Variant");
    using var provider = Sdk.CreateMeterProviderBuilder().AddMeter("Shop.Checkout*").AddInMemoryExporter(exported).Build();
    var record = instrument(meter);
    foreach (var s in seconds) record(TimeSpan.FromSeconds(s));
    provider.ForceFlush();
    var parts = new List<string>();
    foreach (var metric in exported)
    {
        foreach (var point in metric.MetricPoints)
        {
            var value = metric.MetricType switch
            {
                MetricType.Histogram => $"{point.GetHistogramCount()}/{Math.Round(point.GetHistogramSum())}/{Buckets(point)}",
                MetricType.DoubleGauge => $"{point.GetGaugeLastValueDouble()}",
                MetricType.LongSum or MetricType.LongSumNonMonotonic => $"{point.GetSumLong()}",
                _ => $"{Math.Round(point.GetSumDouble())}",
            };
            parts.Add($"{metric.Name}={value}");
        }
    }

    if (parts.Count == 0) throw new InvalidOperationException("Nothing was exported.");
    return string.Join(";", parts);
}

static string Buckets(MetricPoint point)
{
    var counts = new List<long>();
    foreach (var bucket in point.GetHistogramBuckets()) counts.Add(bucket.BucketCount);
    return string.Join(",", counts);
}

// --- snippet types ---
public sealed class CheckoutMetrics
{
    static readonly Meter Meter = new("Shop.Checkout");
    static readonly Counter<double> Duration =
        Meter.CreateCounter<double>("shop.checkout.duration", unit: "ms");

    public void Completed(TimeSpan duration) => Duration.Add(duration.TotalMilliseconds);
}
