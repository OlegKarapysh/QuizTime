#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for web-vulnerabilities-007 (marked answers: a, c).
// Runs an API with the question's CORS policy unchanged, and one per option with that change, on Kestrel (Production,
// a loopback port). For each it plays the browser for two pages: the SPA, which preflights because of X-Shop-Client
// and then sends GET, and evil.example, which sends a plain GET that needs no preflight. The Fetch Standard's CORS
// check for credentials mode "include" decides whether the page may read the response. An option is right if the SPA
// can read /me and evil.example can't. With the question's policy both must be able to.

using Microsoft.AspNetCore.Cors.Infrastructure;

string[] marked = ["a", "c"];
const string spa = "https://shop.example.com", evil = "https://evil.example";

var changes = new Dictionary<string, Action<CorsPolicyBuilder>>
{
    ["a"] = p => p.WithOrigins("https://shop.example.com").AllowAnyHeader().AllowAnyMethod().AllowCredentials(),
    ["b"] = p => p.SetIsOriginAllowed(_ => true).AllowAnyHeader().WithMethods("GET").AllowCredentials(),
    ["c"] = p => p.SetIsOriginAllowed(origin => origin == "https://shop.example.com").AllowAnyHeader().AllowAnyMethod().AllowCredentials(),
    ["d"] = p => p.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod(),
    ["e"] = p => p.SetIsOriginAllowed(_ => true).WithHeaders("X-Shop-Client").AllowAnyMethod().AllowCredentials(),
};

var builder = NewBuilder();

// --- snippet statements ---
builder.Services.AddCors(o => o.AddDefaultPolicy(policy => policy
    .SetIsOriginAllowed(_ => true)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));
// --- end snippet statements ---

var question = await WhoCanRead(builder);
var results = new Dictionary<string, (bool Spa, bool Evil)>();
foreach (var (id, change) in changes)
{
    var variant = NewBuilder();
    variant.Services.AddCors(o => o.AddDefaultPolicy(change));
    results[id] = await WhoCanRead(variant);
}

var observed = $"SPA/evil can read: question {question.Spa}/{question.Evil}, {string.Join(", ", results.Select(r => $"{r.Key} {r.Value.Spa}/{r.Value.Evil}"))}";
var options = results.ToDictionary(r => r.Key, r => question == (true, true) && r.Value == (true, false));
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-007: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-007: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

static WebApplicationBuilder NewBuilder()
{
    var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:0");
    return b;
}

static async Task<(bool Spa, bool Evil)> WhoCanRead(WebApplicationBuilder b)
{
    await using var app = b.Build();
    app.UseCors();
    app.MapGet("/me", () => new { name = "Ana" });
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    var spaCanRead = await Preflight(client, spa) && await Get(client, spa, shopClient: true);
    var evilCanRead = await Get(client, evil, shopClient: false);
    await app.StopAsync();
    return (spaCanRead, evilCanRead);
}

static async Task<bool> Preflight(HttpClient client, string origin)
{
    using var request = new HttpRequestMessage(HttpMethod.Options, "/me");
    request.Headers.Add("Origin", origin);
    request.Headers.Add("Access-Control-Request-Method", "GET");
    request.Headers.Add("Access-Control-Request-Headers", "x-shop-client");
    using var response = await client.SendAsync(request);
    return CorsCheck(response, origin) && (Header(response, "Access-Control-Allow-Headers") ?? "").Contains("x-shop-client", StringComparison.OrdinalIgnoreCase);
}

static async Task<bool> Get(HttpClient client, string origin, bool shopClient)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
    request.Headers.Add("Origin", origin);
    if (shopClient) request.Headers.Add("X-Shop-Client", "web");
    using var response = await client.SendAsync(request);
    return response.IsSuccessStatusCode && CorsCheck(response, origin);
}

static bool CorsCheck(HttpResponseMessage response, string origin) =>
    Header(response, "Access-Control-Allow-Origin") == origin && Header(response, "Access-Control-Allow-Credentials") == "true";

static string? Header(HttpResponseMessage response, string name) =>
    response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
