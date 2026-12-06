#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for middlewares-014 (marked answer: c).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port, ProblemDetails registered
// as the stem says). PublishAot is off so System.Text.Json can serialize the array by reflection, as in a
// regular web project. Sends GET /orders over a raw HTTP/1.1 socket (Connection: close) and reads to the
// end, so the check sees exactly what went over the wire: status line, headers, the chunks, and whether
// the terminating chunk arrived. A startup filter adds an outermost middleware that records the exception
// UseExceptionHandler rethrows. Each option is an outcome:
//   a: a 500 with application/problem+json;
//   b: a complete 200 (terminating chunk sent) without Server-Timing;
//   c: a 200 with the JSON, cut before the terminating chunk;
//   d: a 500 with Content-Length: 0.
// Passes only if the header assignment threw InvalidOperationException and exactly one option matches,
// the marked one.

using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddProblemDetails();
var recorder = new ExceptionRecorder();
builder.Services.AddSingleton<IStartupFilter>(recorder);
var app = builder.Build();

// --- snippet statements ---
app.UseExceptionHandler();

app.Use(async (context, next) =>
{
    var stopwatch = Stopwatch.StartNew();
    await next(context);
    context.Response.Headers["Server-Timing"] = $"app;dur={stopwatch.ElapsedMilliseconds}";
});

app.MapGet("/orders", () => Results.Ok(new[] { "BOOK-1", "PEN-2" }));
// --- end snippet statements ---

await app.StartAsync();
var uri = new Uri(app.Urls.First());
string raw;
using (var tcp = new TcpClient())
{
    await tcp.ConnectAsync(uri.Host, uri.Port);
    var stream = tcp.GetStream();
    await stream.WriteAsync(Encoding.ASCII.GetBytes("GET /orders HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"));
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var received = new MemoryStream();
    var buffer = new byte[4096];
    try
    {
        int read;
        while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            received.Write(buffer, 0, read);
    }
    catch (IOException)
    {
        // A reset connection ends the read like a close does.
    }
    raw = Encoding.ASCII.GetString(received.ToArray());
}
await app.StopAsync();

var headEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
var head = headEnd < 0 ? raw : raw[..headEnd];
var body = headEnd < 0 ? "" : raw[(headEnd + 4)..];
var statusLine = head.Split("\r\n")[0];
var headers = head.Split("\r\n").Skip(1).ToArray();
bool HasHeader(string name, string? value = null) =>
    headers.Any(h => h.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase) && (value is null || h.EndsWith(value, StringComparison.OrdinalIgnoreCase)));

var is200 = statusLine == "HTTP/1.1 200 OK";
var is500 = statusLine.StartsWith("HTTP/1.1 500");
var chunked = HasHeader("Transfer-Encoding", "chunked");
var complete = chunked && body.EndsWith("0\r\n\r\n");
var hasJson = body.Contains("""["BOOK-1","PEN-2"]""");
var options = new Dictionary<string, bool>
{
    ["a"] = is500 && HasHeader("Content-Type", "application/problem+json"),
    ["b"] = is200 && complete && !HasHeader("Server-Timing"),
    ["c"] = is200 && hasJson && !complete,
    ["d"] = is500 && HasHeader("Content-Length", "0"),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var thrown = recorder.Thrown;
var observed = $"\"{statusLine}\", Server-Timing {HasHeader("Server-Timing")}, JSON {hasJson}, terminating chunk {complete}, "
    + $"thrown {thrown?.GetType().Name ?? "nothing"}: \"{thrown?.Message}\"";

var headerThrew = thrown is InvalidOperationException && thrown.Message.StartsWith("Headers are read-only");
if (!headerThrew || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL middlewares-014: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}, the header assignment must throw");
    return 1;
}

Console.WriteLine($"PASS middlewares-014: {observed}; only option {marked} matches");
return 0;

sealed class ExceptionRecorder : IStartupFilter
{
    public Exception? Thrown { get; private set; }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, inner) =>
        {
            try
            {
                await inner(context);
            }
            catch (Exception e)
            {
                Thrown = e;
                throw;
            }
        });
        next(app);
    };
}
