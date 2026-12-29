#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.SignalR.Client@10.0.16
#:property PublishAot=false

// Check for signalr-001 (marked answer: c).
// Runs the question's hub on Kestrel. A client joins the group of order 7, gets one status, loses its connection and
// reconnects by itself with a new id, and then another status is sent. In the question it must get only the first
// one. The same run is repeated with each option's change; an option matches if the page gets both.

using System.Collections.Concurrent;
using System.Net.WebSockets;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

const string marked = "c";

var question = await RunAsync();
var results = new Dictionary<string, Result>
{
    ["a"] = await RunAsync(services => services.AddSingleton<OrderHub>()),
    ["b"] = await RunAsync(services => services.AddSingleton(new Filter(rejoin: true))),
    ["c"] = await RunAsync(reconnected: (page, _) => page.InvokeAsync("Follow", 7)),
    ["d"] = await RunAsync(reconnected: (_, hub) => hub.Clients.All.SendAsync("Refreshed")),
};

var controls = question == new Result(true, "packed") && results.Values.All(r => r.NewId && r.Received.StartsWith("packed"));
var observed = $"the server sends packed, the connection breaks and comes back with a new id, the server sends shipped; the page gets [{question.Received}]; "
    + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} [{r.Value.Received}]"));
var options = results.ToDictionary(r => r.Key, r => r.Value.Received == "packed, shipped");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL signalr-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS signalr-001: {observed}; only option {marked} matches");
return 0;

// One page follows order 7, gets a status, loses its connection, reconnects by itself, and another status is sent.
async Task<Result> RunAsync(Action<IServiceCollection>? register = null, Func<HubConnection, IHubContext<OrderHub>, Task>? reconnected = null)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddSignalR(o => o.AddFilter<Filter>());
    builder.Services.AddSingleton<OrderNotifier>();
    builder.Services.AddSingleton(new Filter(rejoin: false));
    register?.Invoke(builder.Services);
    await using var app = builder.Build();
    app.MapHub<OrderHub>("/orders");
    await app.StartAsync();
    var notifier = app.Services.GetRequiredService<OrderNotifier>();

    var received = new ConcurrentQueue<string>();
    var back = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    ClientWebSocket? network = null;
    await using var page = new HubConnectionBuilder()
        .WithUrl(app.Urls.First() + "/orders", o =>
        {
            o.WebSocketFactory = async (context, cancellationToken) =>
            {
                network = new ClientWebSocket();
                await network.ConnectAsync(context.Uri, cancellationToken);
                return network;
            };
        })
        .WithAutomaticReconnect([TimeSpan.Zero])
        .Build();
    page.On<string>("StatusChanged", received.Enqueue);
    page.Reconnected += async _ =>
    {
        if (reconnected is not null) await reconnected(page, app.Services.GetRequiredService<IHubContext<OrderHub>>());
        back.SetResult();
    };
    await page.StartAsync();
    await page.InvokeAsync("Follow", 7);
    var firstId = page.ConnectionId;

    // Messages of a connection stay in order, so the answer to a later call comes after a status that was sent before it.
    await notifier.StatusChangedAsync(7, "packed");
    await page.InvokeAsync("Follow", 0);
    network!.Abort();
    await back.Task.WaitAsync(TimeSpan.FromSeconds(20));
    await notifier.StatusChangedAsync(7, "shipped");
    await page.InvokeAsync("Follow", 0);
    return new Result(page.ConnectionId != firstId, string.Join(", ", received));
}

record Result(bool NewId, string Received);

// Does what the hub's OnDisconnectedAsync would do in one of the options.
class Filter(bool rejoin) : IHubFilter
{
    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        await next(context, exception);
        if (rejoin) await context.Hub.Groups.AddToGroupAsync(context.Context.ConnectionId, "order-7");
    }
}

// --- snippet types ---
public class OrderHub : Hub
{
    public Task Follow(int orderId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"order-{orderId}");
}

public class OrderNotifier(IHubContext<OrderHub> hub)
{
    public Task StatusChangedAsync(int orderId, string status) =>
        hub.Clients.Group($"order-{orderId}").SendAsync("StatusChanged", status);
}
