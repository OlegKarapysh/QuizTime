#:sdk Microsoft.NET.Sdk.Web

// Check for async-await-003 (marked answer: d).
// The snippet is a whole ASP.NET Core app, and the claim is that it crashes, so the check reruns this file as a child
// process (CHECK_CHILD=1) that runs only the snippet on a free loopback port in Production. The parent sends
// POST /orders/42/confirm, records the status code, then waits up to 15 seconds for the child to exit and classifies
// how it ended: crashed with an unhandled HttpRequestException, or still serving (with or without the exception logged).
// It passes only if exactly one option matches and it is the marked one. Exit code 0 = pass.

if (Environment.GetEnvironmentVariable("CHECK_CHILD") != "1") return await Harness.DecideAsync();

// --- snippet statements ---
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderNotifier>();
var app = builder.Build();

app.MapPost("/orders/{id:int}/confirm", (int id, OrderNotifier notifier) =>
{
    notifier.SendConfirmation(id);
    return Results.Accepted();
});

app.Run();
// --- end snippet statements ---

return 0;

static class Harness
{
    private const string Id = "async-await-003";
    private const string Marked = "d";

    private static readonly Dictionary<string, string> Options = new()
    {
        ["a"] = "500",
        ["b"] = "202, still serving, exception logged",
        ["c"] = "202, still serving, nothing logged",
        ["d"] = "202, process crashed with HttpRequestException",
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
            var crashed = exited && child.ExitCode != 0 && output.Contains("Unhandled exception. System.Net.Http.HttpRequestException: Mail relay unavailable");
            var logged = output.Contains("HttpRequestException");
            observed = (status, exited, crashed, logged) switch
            {
                (500, _, _, _) => "500",
                (202, true, true, _) => "202, process crashed with HttpRequestException",
                (202, false, _, true) => "202, still serving, exception logged",
                (202, false, _, false) => "202, still serving, nothing logged",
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

        Console.WriteLine($"PASS {Id}: POST returned 202, then the process exited with an unhandled HttpRequestException; only option {Marked} matches");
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

        using var response = await client.PostAsync("/orders/42/confirm", null);
        return (int)response.StatusCode;
    }
}

// --- snippet types ---
class OrderNotifier
{
    public async void SendConfirmation(int orderId)
    {
        await SendAsync(orderId);
        Console.WriteLine($"Confirmation sent for order {orderId}");
    }

    private static async Task SendAsync(int orderId)
    {
        await Task.Delay(200); // stands in for the mail relay call
        throw new HttpRequestException("Mail relay unavailable");
    }
}
