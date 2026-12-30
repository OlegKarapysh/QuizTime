#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for websockets-002 (marked answer: b).
// Connects one screen to the question's endpoint on Kestrel: the client must lose the connection and the server's
// send must fail, although the socket is still in the list. A second endpoint differs in one thing, its handler
// waits. That connection must stay open for a second although nothing reads from it (c), and a send from outside the
// request must arrive (d). For a the socket would have to be gone from the list that holds it.

using System.Net.WebSockets;
using System.Text;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<ScreenList>();
var app = builder.Build();
app.UseWebSockets();

// --- snippet statements ---
app.Map("/screens", async (HttpContext context, ScreenList screens) =>
{
    var socket = await context.WebSockets.AcceptWebSocketAsync();
    screens.Add(socket);
});
// --- end snippet statements ---

var done = new TaskCompletionSource();
WebSocket? waiting = null;
app.Map("/screens-waiting", async (HttpContext context) =>
{
    waiting = await context.WebSockets.AcceptWebSocketAsync();
    await done.Task;
});
await app.StartAsync();
var screens = app.Services.GetRequiredService<ScreenList>();

using var screen = await ConnectAsync("/screens");
var received = await ReceiveAsync(screen);
var kept = screens.Sockets.Count;
GC.Collect();
var sent = await SendAsync(screens.Sockets[0]);

using var other = await ConnectAsync("/screens-waiting");
var receiving = ReceiveAsync(other);
await Task.Delay(1000);
var open = !receiving.IsCompleted;
var sentWaiting = await SendAsync(waiting!);
var receivedWaiting = await receiving;
done.SetResult();

var controls = kept == 1 && received != "order 7" && sent != "sent";
var observed = $"the question's handler: the screen gets [{received}], the server's send gives [{sent}]; a handler that waits and never reads: "
    + $"open after a second {open}, the server's send gives [{sentWaiting}], the screen gets [{receivedWaiting}]";
var options = new Dictionary<string, bool>
{
    ["a"] = !screens.Sockets.Contains(screens.Sockets[0]),
    ["b"] = open && sentWaiting == "sent" && receivedWaiting == "order 7",
    ["c"] = !open,
    ["d"] = sentWaiting != "sent",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL websockets-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS websockets-002: {observed}; only option {marked} matches");
return 0;

async Task<ClientWebSocket> ConnectAsync(string path)
{
    var client = new ClientWebSocket();
    await client.ConnectAsync(new Uri(app.Urls.First().Replace("http", "ws") + path), default);
    return client;
}

async Task<string> ReceiveAsync(WebSocket client)
{
    var buffer = new byte[64];
    try
    {
        var result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), default).WaitAsync(TimeSpan.FromSeconds(20));
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }
    catch (WebSocketException exception)
    {
        return exception.GetType().Name;
    }
}

// What the background service does with a new order.
async Task<string> SendAsync(WebSocket socket)
{
    try
    {
        await socket.SendAsync("order 7"u8.ToArray(), WebSocketMessageType.Text, true, default);
        return "sent";
    }
    catch (WebSocketException exception)
    {
        return exception.GetType().Name;
    }
}

class ScreenList
{
    public List<WebSocket> Sockets { get; } = [];

    public void Add(WebSocket socket) => Sockets.Add(socket);
}
