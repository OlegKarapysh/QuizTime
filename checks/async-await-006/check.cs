#:sdk Microsoft.NET.Sdk.Web

// Check for async-await-006 (marked answer: b).
// The snippet is a whole ASP.NET Core app, and the claim is that it crashes, so the check reruns this file as a child
// process (CHECK_CHILD=1) that runs only the snippet on a free loopback port in Production. The parent sends
// POST /customers/sync, records the status code, then waits up to 15 seconds for the child to exit and classifies how
// it ended: crashed with an unhandled HttpRequestException, or still serving. That this file compiles rules out the
// option that says it doesn't. It passes only if exactly one option matches and it is the marked one.
// Exit code 0 = pass.

if (Environment.GetEnvironmentVariable("CHECK_CHILD") != "1") return await Harness.DecideAsync();

// --- snippet statements ---
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapPost("/customers/sync", (ILogger<Program> logger) =>
{
    List<int> ids = [1, 2, 3];
    ids.ForEach(async id => await SyncCustomerAsync(id));
    logger.LogInformation("Sync finished");
    return Results.Ok();
});

app.Run();

static async Task SyncCustomerAsync(int id)
{
    await Task.Delay(200); // stands in for the CRM call
    if (id == 2) throw new HttpRequestException($"CRM rejected customer {id}");
    Console.WriteLine($"Synced customer {id}");
}
// --- end snippet statements ---

return 0;

static class Harness
{
    private const string Id = "async-await-006";
    private const string Marked = "b";

    private static readonly Dictionary<string, string> Options = new()
    {
        ["a"] = "500",
        ["b"] = "200, process crashed with HttpRequestException",
        ["c"] = "200, still serving",
        ["d"] = "does not compile",
    };

    public static async Task<int> DecideAsync()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["CHECK_CHILD"] = "1",
                ["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}",
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
            },
        };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);

        using var child = System.Diagnostics.Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        string observed;
        try
        {
            var status = await PostAsync(port, child);
            var exited = child.WaitForExit(TimeSpan.FromSeconds(15));
            if (!exited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            var output = await stdout + await stderr;
            var crashed = exited && child.ExitCode != 0 && output.Contains("Unhandled exception. System.Net.Http.HttpRequestException: CRM rejected customer 2");
            observed = (status, exited, crashed) switch
            {
                (500, _, _) => "500",
                (200, true, true) => "200, process crashed with HttpRequestException",
                (200, false, _) => "200, still serving",
                _ => $"status {status}, exited {exited}, exit code {(exited ? child.ExitCode : -1)}, output \"{output.Trim()}\"",
            };
        }
        finally
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
        }

        var matching = Options.Where(o => o.Value == observed).Select(o => o.Key).ToArray();
        if (matching is not [Marked])
        {
            Console.Error.WriteLine($"FAIL {Id}: observed {observed}; matching options [{string.Join(", ", matching)}]; marked {Marked}");
            return 1;
        }

        Console.WriteLine($"PASS {Id}: POST returned 200, then the process exited with an unhandled HttpRequestException; only option {Marked} matches");
        return 0;
    }

    // Retries only while the connection is refused (the child is still starting), so the POST is sent once.
    private static async Task<int> PostAsync(int port, System.Diagnostics.Process child)
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                using var socket = new System.Net.Sockets.TcpClient();
                await socket.ConnectAsync(System.Net.IPAddress.Loopback, port);
                break;
            }
            catch (System.Net.Sockets.SocketException) when (DateTime.UtcNow < deadline && !child.HasExited)
            {
                await Task.Delay(100);
            }
        }

        using var response = await client.PostAsync("/customers/sync", null);
        return (int)response.StatusCode;
    }
}
