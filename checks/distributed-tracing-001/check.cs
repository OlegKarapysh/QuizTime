#:sdk Microsoft.NET.Sdk.Web
#:package OpenTelemetry.Extensions.Hosting@1.21.0
#:package OpenTelemetry.Instrumentation.AspNetCore@1.21.0
#:package OpenTelemetry.Instrumentation.Http@1.21.0
#:package OpenTelemetry.Exporter.Console@1.21.0
#:package OpenTelemetry.Exporter.InMemory@1.21.0

// Check for distributed-tracing-001 (marked answer: c).
// Runs the question's Program.cs fragment unchanged on Kestrel (Production, a loopback port), with an
// in-memory exporter added next to the console exporter, and sends POST /imports?file=orders.csv.
// It records the exception ImportAsync throws (if any) and whether an ImportFile span was exported,
// then passes only if exactly one option matches what was observed and it is the marked one.

using System.Diagnostics;
using System.Net;
using OpenTelemetry.Trace;

const string marked = "c";

var exported = new List<Activity>();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported));

// --- snippet statements ---
builder.Services.AddSingleton<ImportService>();
builder.Services.AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddConsoleExporter());

var app = builder.Build();

app.MapPost("/imports", async (string file, ImportService imports) =>
{
    await imports.ImportAsync(file);
    return Results.Accepted();
});
// --- end snippet statements ---

Exception? thrown = null;
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception e)
    {
        thrown = e;
        throw;
    }
});

var stdout = Console.Out;
Console.SetOut(TextWriter.Null); // the console exporter's output isn't part of the claim
await app.StartAsync();
HttpStatusCode status;
using (var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) })
    status = (await client.PostAsync("/imports?file=orders.csv", null)).StatusCode;
await app.StopAsync();
await app.DisposeAsync(); // flushes the tracer provider
Console.SetOut(stdout);

var thrownInImport = thrown is not null && thrown.StackTrace?.Contains("ImportService.ImportAsync") == true;
var exception = thrownInImport ? thrown!.GetType().Name : "none";
var importFileExported = exported.Any(a => a.DisplayName == "ImportFile");
var observed = $"exception in ImportAsync: {exception}; status {(int)status}; ImportFile exported: {importFileExported}";

var options = new Dictionary<string, bool>
{
    ["a"] = exception == nameof(InvalidOperationException),
    ["b"] = exception == "none" && !importFileExported,
    ["c"] = exception == nameof(NullReferenceException) && !importFileExported,
    ["d"] = exception == "none" && importFileExported,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL distributed-tracing-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS distributed-tracing-001: {observed}, only option {marked} matches");
return 0;

// --- snippet types ---
public sealed class ImportService
{
    static readonly ActivitySource Source = new("Shop.Import");

    public async Task ImportAsync(string file)
    {
        using var activity = Source.StartActivity("ImportFile");
        activity.SetTag("import.file", file);
        await Task.Delay(10); // stands in for reading and saving rows
    }
}
