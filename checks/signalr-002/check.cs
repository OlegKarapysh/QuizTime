#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.SignalR.Client@10.0.16
#:property PublishAot=false

// Check for signalr-002 (marked answer: d).
// Runs the question's app twice on Kestrel, as two servers, with two pages on the first one and one on the second. No
// page ever calls the hub. A position posted to the first server must reach both of its pages and not the third one
// (a needs none of them to get it, b exactly one). A position posted to the second server must reach the third page,
// so that every page has got one message in the end (c needs a lost one).

using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

const string marked = "d";

await using var first = await StartServerAsync();
await using var second = await StartServerAsync();
using var http = new HttpClient();

// Three pages: two on the first server and one on the second. None of them ever calls a hub method.
var received = new int[3];
var pages = new List<HubConnection>();
foreach (var server in new[] { first, first, second })
{
    var index = pages.Count;
    var page = new HubConnectionBuilder().WithUrl($"{server.Urls.First()}/courier-hub").Build();
    page.On<int, Position>("Moved", (_, _) => Interlocked.Increment(ref received[index]));
    await page.StartAsync();
    pages.Add(page);
}

await MoveAsync(first);
await Task.Delay(1000);
var afterFirst = received.ToArray();
await MoveAsync(second);
await Task.Delay(1000);
var afterSecond = received.ToArray();
foreach (var page in pages) await page.DisposeAsync();

var controls = afterSecond.All(count => count == 1);
var observed = $"positions received by two pages on the first server and one on the second: [{string.Join(", ", afterFirst)}] after a POST to the first, "
    + $"[{string.Join(", ", afterSecond)}] after another one to the second";
var options = new Dictionary<string, bool>
{
    ["a"] = afterFirst.SequenceEqual([0, 0, 0]),
    ["b"] = afterFirst.Sum() == 1,
    ["c"] = afterSecond.Any(count => count == 0),
    ["d"] = afterFirst.SequenceEqual([1, 1, 0]),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL signalr-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS signalr-002: {observed}; only option {marked} matches");
return 0;

async Task MoveAsync(WebApplication server) =>
    (await http.PostAsJsonAsync($"{server.Urls.First()}/couriers/3/position", new Position(49.8, 24.0))).EnsureSuccessStatusCode();

#pragma warning disable format
async Task<WebApplication> StartServerAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSignalR();
    var app = builder.Build();

// --- snippet statements ---
app.MapHub<CourierHub>("/courier-hub");

app.MapPost("/couriers/{id:int}/position", async (
    int id, Position position, IHubContext<CourierHub> hub) =>
{
    await hub.Clients.All.SendAsync("Moved", id, position);
    return Results.NoContent();
});
// --- end snippet statements ---

    await app.StartAsync();
    return app;
}
#pragma warning restore format

class CourierHub : Hub;

record Position(double Latitude, double Longitude);
