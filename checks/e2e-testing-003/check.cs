#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Mvc.Testing@10.0.16
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for e2e-testing-003 (marked answer: d). Downloads Chromium's headless shell on the first run, and needs a
// computer where nothing listens on port 80.
// This file is both the Shop and the test. It runs the question's code with a real browser, which must fail with the
// quoted error. Then the same factory runs on Kestrel, and the browser, which still has no cookies, opens the page.
// Option a needs a caller without cookies to be turned away, b needs the app to be gone after the first response, and c
// needs a port on which the app answers. Option d needs the in-memory server without such a port, and Kestrel to help.

using System.Net.NetworkInformation;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Playwright;

const string marked = "d";
var title = $"Orders {Environment.ProcessId}";

// Started by the factory, this file is the Shop.
if (args.Length > 0)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    var app = builder.Build();
    app.MapGet("/orders", () => Results.Content($"<!DOCTYPE html><title>Orders {Environment.ProcessId}</title>", "text/html"));
    app.Run();
    return 0;
}

// The factory looks for a solution file to find the app's content root. A file-based app has none, so say where it is.
Environment.SetEnvironmentVariable(
    $"ASPNETCORE_TEST_CONTENTROOT_{typeof(Program).Assembly.GetName().Name!.ToUpperInvariant()}", AppContext.BaseDirectory);

// Playwright keeps its browsers in a cache for all projects, and this does nothing when the right one is there.
if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0) throw new InvalidOperationException("Chromium wasn't installed.");
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
var page = await browser.NewPageAsync();

var question = await QuestionAsync();
var kestrel = await KestrelAsync();

var controls = question is { First: 200, Error: "net::ERR_CONNECTION_REFUSED at http://localhost/orders" };
var options = new Dictionary<string, bool>
{
    ["a"] = question.WithoutCookies != 200 || kestrel.Title != title,
    ["b"] = question.Second != 200,
    ["c"] = question.Ports > 0,
    ["d"] = question is { InMemory: true, Ports: 0 } && kestrel == (title, 1),
};
var matching = options.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"client: {question.First}, browser: {question.Error}, client again: {question.Second}, a new client: {question.WithoutCookies}; "
    + $"in-memory server: {question.InMemory}, open ports of the app: {question.Ports}; on Kestrel, the browser shows [{kestrel.Title.Split(' ')[0]}], open ports: {kestrel.Ports}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL e2e-testing-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS e2e-testing-003: {observed}; only option {marked} matches");
return 0;

async Task<(int First, string Error, int Second, int WithoutCookies, bool InMemory, int Ports)> QuestionAsync()
{
    var page = new RecordingPage(browser);
    var before = OpenPorts();
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await using var factory = new WebApplicationFactory<Program>();
using var client = factory.CreateClient();
var response = await client.GetAsync("/orders"); // 200 OK

var url = new Uri(client.BaseAddress!, "/orders"); // http://localhost/orders
await page.GotoAsync(url.ToString());
// --- end snippet statements ---
#pragma warning restore format

    using var newClient = factory.CreateClient();
    return ((int)response.StatusCode, page.Error, (int)(await client.GetAsync("/orders")).StatusCode, (int)(await newClient.GetAsync("/orders")).StatusCode,
        factory.Services.GetRequiredService<IServer>() is TestServer, await CountPortsAsync(before));
}

// The fix of the explanation.
async Task<(string Title, int Ports)> KestrelAsync()
{
    var before = OpenPorts();
    await using var factory = new WebApplicationFactory<Program>();
    factory.UseKestrel(0);
    factory.StartServer();
    await page.GotoAsync(new Uri(factory.ClientOptions.BaseAddress, "/orders").ToString());
    return (await page.TitleAsync(), await CountPortsAsync(before));
}

static HashSet<int> OpenPorts() => [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(listener => listener.Port)];

// Counts the ports that opened since then and on which this app answers. Other programs may open ports meanwhile.
async Task<int> CountPortsAsync(HashSet<int> before)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    var count = 0;
    foreach (var port in OpenPorts().Except(before))
    {
        try
        {
            if ((await http.GetStringAsync($"http://127.0.0.1:{port}/orders")).Contains(title)) count++;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // Not this app.
        }
    }

    return count;
}

/// <summary>Opens the address in a new page of the browser and keeps the error, so that the rest of the check can run.</summary>
sealed class RecordingPage(IBrowser browser)
{
    public string Error { get; private set; } = "none";

    public async Task GotoAsync(string url)
    {
        var page = await browser.NewPageAsync();
        try
        {
            await page.GotoAsync(url);
        }
        catch (PlaywrightException exception)
        {
            Error = exception.Message.Split('\n')[0].Replace("Page.GotoAsync: ", "");
        }
    }
}
