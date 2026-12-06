#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.21.0
#:package OpenTelemetry.Instrumentation.AspNetCore@1.21.0
#:package OpenTelemetry.Instrumentation.Http@1.21.0
#:package OpenTelemetry.Exporter.InMemory@1.21.0

// Check for distributed-tracing-004 (marked answer: b).
// Run 1: the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port), with an
// in-memory exporter in place of the omitted one. The same app serves GET /files/{file} as the storage
// service, and every HttpClient gets its base address. Sends POST /imports/orders.csv and records whether
// ImportFile is exported and what the storage GET client span's parent is.
// Run 2 (control): a second app with the same ImportService and the same default sampler, but AddSource
// with the matching name "Shop.Import". The static Source already exists before this tracer provider is
// built. Records whether ImportFile is exported, whether the GET is its child, and whether it covers the GET.
// Passes only if exactly one option matches what was observed and it is the marked one.

using System.Diagnostics;
using OpenTelemetry.Trace;

const string marked = "b";

// --- run 1: the question's code ---
var exported = new List<Activity>();
Uri? storageBase = null;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.ConfigureHttpClientDefaults(b => b.ConfigureHttpClient(c => c.BaseAddress = storageBase));
builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported));

// --- snippet statements ---
builder.Services.AddHttpClient<ImportService>(); // base address set in config
builder.Services.AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddSource("Shop.Imports")); // exporter setup omitted

var app = builder.Build();

app.MapPost("/imports/{file}", (string file, ImportService imports) => imports.ImportAsync(file));
// --- end snippet statements ---

var run = await RunAsync(app, exported, url => storageBase = url);

// --- run 2: control with the matching source name ---
var controlExported = new List<Activity>();
Uri? controlBase = null;
var control = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
control.Logging.ClearProviders();
control.WebHost.UseUrls("http://127.0.0.1:0");
control.Services.ConfigureHttpClientDefaults(b => b.ConfigureHttpClient(c => c.BaseAddress = controlBase));
control.Services.AddHttpClient<ImportService>();
control.Services.AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddSource("Shop.Import")
    .AddInMemoryExporter(controlExported));
var controlApp = control.Build();
controlApp.MapPost("/imports/{file}", (string file, ImportService imports) => imports.ImportAsync(file));
var ctl = await RunAsync(controlApp, controlExported, url => controlBase = url);

var importMissing = run.Import is null;
var getUnderRequest = run.Get?.ParentSpanId == run.Request.SpanId;
var ctlImportExported = ctl.Import is not null;
var ctlGetUnderImport = ctl.Import is not null && ctl.Get?.ParentSpanId == ctl.Import.SpanId;
var ctlImportCoversGet = ctl.Import is not null && ctl.Get is not null
    && ctl.Import.StartTimeUtc <= ctl.Get.StartTimeUtc
    && ctl.Import.StartTimeUtc + ctl.Import.Duration >= ctl.Get.StartTimeUtc + ctl.Get.Duration;
var observed = $"status {run.Status}; ImportFile exported: {!importMissing}; GET under the request span: {getUnderRequest}; "
    + $"control with \"Shop.Import\": ImportFile exported: {ctlImportExported}, GET under ImportFile: {ctlGetUnderImport}, "
    + $"ImportFile covers the GET: {ctlImportCoversGet}";

var options = new Dictionary<string, bool>
{
    ["a"] = !ctlImportExported,
    ["b"] = run.Status == 200 && importMissing && getUnderRequest && ctlImportExported && ctlGetUnderImport,
    ["c"] = !ctlImportExported,
    ["d"] = !ctlImportCoversGet,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-004: {observed}; only option {marked} matches");
return 0;

// Serves the storage endpoint on the same app, sends one import, and returns the spans of interest.
static async Task<(int Status, Activity Request, Activity? Import, Activity? Get)> RunAsync(WebApplication app, List<Activity> exported, Action<Uri> setStorageBase)
{
    app.MapGet("/files/{file}", (string file) => "id,total\n1,10\n2,20\n");
    await app.StartAsync();
    var baseUrl = new Uri(app.Urls.First() + "/");
    setStorageBase(baseUrl);
    int status;
    using (var client = new HttpClient { BaseAddress = baseUrl })
        status = (int)(await client.PostAsync("imports/orders.csv", null)).StatusCode;
    await app.StopAsync();
    await app.DisposeAsync(); // flushes the tracer provider

    var request = exported.Single(a => a.Kind == ActivityKind.Server && a.DisplayName.StartsWith("POST", StringComparison.Ordinal));
    var import = exported.SingleOrDefault(a => a.DisplayName == "ImportFile");
    var get = exported.SingleOrDefault(a => a.Kind == ActivityKind.Client && a.DisplayName.StartsWith("GET", StringComparison.Ordinal));
    return (status, request, import, get);
}

// --- snippet types ---
public sealed class ImportService(HttpClient storage)
{
    static readonly ActivitySource Source = new("Shop.Import");

    public async Task ImportAsync(string file)
    {
        using var activity = Source.StartActivity("ImportFile");
        activity?.SetTag("import.file", file);

        var csv = await storage.GetStringAsync($"files/{file}");
        activity?.SetTag("import.bytes", csv.Length);
        // ... parse and save the rows ...
    }
}
