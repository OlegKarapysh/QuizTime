#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for websockets-001 (marked answer: c).
// Sends a small basket and one of 10 KB to the question's loop on Kestrel, each on a connection of its own, so no two
// messages can mix, and with ASCII text only, so one character is one byte. The small one must be saved. For c the
// large one must fail with the text ending too early, while an endpoint that reads until EndOfMessage gets every byte
// of it. b needs that endpoint to get less, and a and d need the large basket to work here.

using System.Net.WebSockets;
using System.Text.Json;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
app.UseWebSockets();

var saved = new List<Basket>();
var failure = "";
var whole = 0;
app.Map("/tills", async (HttpContext context) =>
{
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    try
    {
        await ReceiveAsync(socket, context.RequestAborted);
    }
    catch (JsonException exception)
    {
        failure = exception.Message;
    }
});
app.Map("/tills-in-parts", async (HttpContext context) =>
{
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[4096];
    WebSocketReceiveResult result;
    do
    {
        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), context.RequestAborted);
        whole += result.Count;
    }
    while (!result.EndOfMessage);
});
await app.StartAsync();

// Only ASCII, so one byte per character.
var small = JsonSerializer.SerializeToUtf8Bytes(new Basket(["Lamp"]));
var large = JsonSerializer.SerializeToUtf8Bytes(new Basket([new string('x', 10_000)]));
await SendAsync("/tills", small);
var savedSmall = saved.Count;
var failedSmall = failure;
await SendAsync("/tills", large);
await SendAsync("/tills-in-parts", large);

var controls = savedSmall == 1 && failedSmall == "" && large.All(b => b < 128);
var observed = $"small baskets saved {savedSmall}; one large basket of {large.Length} bytes: saved {saved.Count - savedSmall}, "
    + $"failure [{failure}]; reading until EndOfMessage gives {whole} bytes";
var options = new Dictionary<string, bool>
{
    ["a"] = failure == "",
    ["b"] = whole < large.Length,
    ["c"] = failure != "" && whole == large.Length,
    ["d"] = failure == "",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL websockets-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS websockets-001: {observed}; only option {marked} matches");
return 0;

Task SaveAsync(Basket? basket)
{
    saved.Add(basket!);
    return Task.CompletedTask;
}

// Sends one message on a connection of its own and waits until the server is done with it.
async Task SendAsync(string path, byte[] message)
{
    using var client = new ClientWebSocket();
    await client.ConnectAsync(new Uri(app.Urls.First().Replace("http", "ws") + path), default);
    await client.SendAsync(message, WebSocketMessageType.Text, true, default);
    await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, default);
    try
    {
        await client.ReceiveAsync(new byte[16], default);
    }
    catch (WebSocketException)
    {
        // The handler returned without a close message.
    }
}

#pragma warning disable format
async Task ReceiveAsync(WebSocket socket, CancellationToken stopping)
{
// --- snippet statements ---
var buffer = new byte[4096];
while (true)
{
    var result = await socket.ReceiveAsync(buffer, stopping);
    if (result.MessageType == WebSocketMessageType.Close) break;

    var basket = JsonSerializer.Deserialize<Basket>(buffer.AsSpan(0, result.Count));
    await SaveAsync(basket);
}
// --- end snippet statements ---
}
#pragma warning restore format

record Basket(string[] Products);
