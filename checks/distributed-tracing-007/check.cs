#:package OpenTelemetry@1.22.0
#:package OpenTelemetry.Exporter.InMemory@1.22.0

// Check for distributed-tracing-007 (marked answer: c).
// Runs the question's program unchanged and compares the exported spans with the ones each option names. Passes only
// if exactly one option matches and it is the marked one. It also asserts that StartActivity returned null for
// "LoadSettings" and still returns null once the provider is disposed. Control: the same three spans with the provider
// built before the first and disposed after the last are all exported, so only the timing keeps two of them out.

using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Trace;

var options = new Dictionary<string, string>
{
    ["a"] = "LoadSettings, ImportRows",
    ["b"] = "LoadSettings, ImportRows, SendReport",
    ["c"] = "ImportRows",
    ["d"] = "",
};
const string marked = "c";

// --- snippet statements ---
var exported = new List<Activity>();
var source = new ActivitySource("Shop.Import");

var settings = source.StartActivity("LoadSettings");
// ... load the settings, the ones for tracing too ...

using (Sdk.CreateTracerProviderBuilder()
    .AddSource("Shop.Import")
    .AddInMemoryExporter(exported)
    .Build())
{
    settings?.Dispose();

    using var import = source.StartActivity("ImportRows");
    // ... import the rows ...
}

using (source.StartActivity("SendReport"))
{
    // ... email the report ...
}
// --- end snippet statements ---

var spans = string.Join(", ", exported.Select(a => a.OperationName));
var matching = options.Where(o => o.Value == spans).Select(o => o.Key).ToArray();
var nullBeforeBuild = settings is null;
var nullAfterDispose = source.StartActivity("AfterDispose") is null;

var controlExported = new List<Activity>();
using (Sdk.CreateTracerProviderBuilder().AddSource("Shop.Import").AddInMemoryExporter(controlExported).Build())
{
    foreach (var name in new[] { "LoadSettings", "ImportRows", "SendReport" })
    {
        source.StartActivity(name)?.Dispose();
    }
}

var control = string.Join(", ", controlExported.Select(a => a.OperationName));

if (matching is not [marked] || !nullBeforeBuild || !nullAfterDispose || control != options["b"])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-007: exported [{spans}]; null before Build: {nullBeforeBuild}; null after Dispose: {nullAfterDispose}; control exported [{control}]; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-007: exported [{spans}], only option {marked} matches; StartActivity returned null before Build and after Dispose; provider around all three: [{control}]");
return 0;
