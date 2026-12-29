#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for websockets-003 (marked answer: a).
// Starts the API on Kestrel with the question's pipeline and with each option's change, and opens the WebSocket with
// the Origin header of the shop's site and of another one. An option matches if the other site is refused while the
// shop's site still gets in. Today both must get in. ClientWebSocket sends the header that a browser would send.

using System.Net.WebSockets;

const string marked = "a";

const string shop = "https://shop.test";
var today = await TryAsync(Today);
var results = new Dictionary<string, (string Shop, string Other)>
{
    ["a"] = await TryAsync(app =>
    {
        app.UseCors(policy => policy.WithOrigins(shop).AllowCredentials());
        app.UseWebSockets(new WebSocketOptions { AllowedOrigins = { shop } });
    }),
    ["c"] = await TryAsync(app =>
    {
        app.UseWebSockets();
        app.UseCors(policy => policy.WithOrigins(shop).AllowCredentials());
    }),
    ["d"] = await TryAsync(Today, endpoint => endpoint.RequireCors(policy => policy.WithOrigins(shop).AllowCredentials())),
    ["b"] = await TryAsync(app =>
    {
        app.UseCors(policy => policy.WithOrigins(shop).AllowCredentials().WithHeaders("Upgrade"));
        app.UseWebSockets();
    }),
};

var controls = today == ("opens", "opens") && results.Values.All(r => r.Shop == "opens");
var observed = $"today (own site, other site) {today}; "
    + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value.Other != "opens");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL websockets-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS websockets-003: {observed}; only option {marked} matches");
return 0;

#pragma warning disable format
void Today(WebApplication app)
{
// --- snippet statements ---
app.UseCors(policy => policy.WithOrigins("https://shop.test").AllowCredentials());
app.UseWebSockets();
// --- end snippet statements ---
}
#pragma warning restore format

// Starts the API with this pipeline and opens the WebSocket as a page of the shop and as a page of another site would.
async Task<(string Shop, string Other)> TryAsync(Action<WebApplication> pipeline, Action<IEndpointConventionBuilder>? configure = null)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddCors();
    await using var app = builder.Build();
    pipeline(app);
    var endpoint = app.MapGet("/cart-updates", async (HttpContext context) =>
    {
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, default);
    });
    configure?.Invoke(endpoint);
    await app.StartAsync();
    return (await OpenAsync(app, shop), await OpenAsync(app, "https://other.test"));
}

async Task<string> OpenAsync(WebApplication app, string origin)
{
    using var client = new ClientWebSocket();
    client.Options.SetRequestHeader("Origin", origin);
    client.Options.CollectHttpResponseDetails = true;
    try
    {
        await client.ConnectAsync(new Uri(app.Urls.First().Replace("http", "ws") + "/cart-updates"), default);
        return "opens";
    }
    catch (WebSocketException)
    {
        return $"refused with {(int)client.HttpStatusCode}";
    }
}
