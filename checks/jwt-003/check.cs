#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for jwt-003 (marked answer: a).
// Runs the question's setup unchanged on Kestrel (Production, a loopback port) and sends tokens the API has never seen:
// the tester's (lifetime 2 minutes, expired 3 minutes ago), the same one expired 10 minutes ago, and an hour-long one
// expired 3 minutes ago. Then it sets ClockSkew to zero and sends another token like the tester's. Each option predicts
// a different set of results, and only the marked one may match. id.example.com can't be reached here, so the harness
// supplies its metadata (issuer and signing key); Authority and Audience stay as the question sets them.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string marked = "a";
var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
    o.Configuration = new OpenIdConnectConfiguration { Issuer = "https://id.example.com", SigningKeys = { key } });

// --- snippet statements ---
builder.Services.AddAuthentication().AddJwtBearer(o =>
{
    o.Authority = "https://id.example.com";
    o.Audience = "shop";
});
builder.Services.AddAuthorization();

var app = builder.Build();

app.MapGet("/orders", () => new[] { "ORD-1", "ORD-2" })
    .RequireAuthorization();
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var tester = await GetOrders(lifetimeMinutes: 2, expiredMinutesAgo: 3);
var longExpired = await GetOrders(lifetimeMinutes: 2, expiredMinutesAgo: 10);
var hourLong = await GetOrders(lifetimeMinutes: 60, expiredMinutesAgo: 3);
var validation = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
var defaults = $"ValidateLifetime {validation.ValidateLifetime}, ClockSkew {validation.ClockSkew.TotalMinutes} min";
validation.ClockSkew = TimeSpan.Zero;
var withoutTolerance = await GetOrders(lifetimeMinutes: 2, expiredMinutesAgo: 3);
await app.StopAsync();

var observed = $"tester's token {tester}, expired 10 min ago {longExpired}, hour-long one expired 3 min ago {hourLong}, tester's with zero ClockSkew {withoutTolerance}; defaults: {defaults}";
var options = new Dictionary<string, bool>
{
    ["a"] = longExpired == 401 && hourLong == 200 && withoutTolerance == 401,
    ["b"] = longExpired == 200, // exp isn't checked at all
    ["c"] = hourLong == 401, // only very short lifetimes get extra time
    ["d"] = longExpired == 200, // every first use is accepted
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (tester != 200 || !validation.ValidateLifetime || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL jwt-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS jwt-003: {observed}; only option {marked} matches");
return 0;

async Task<int> GetOrders(int lifetimeMinutes, int expiredMinutesAgo)
{
    var expires = DateTime.UtcNow.AddMinutes(-expiredMinutesAgo);
    var issued = expires.AddMinutes(-lifetimeMinutes);
    var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://id.example.com",
        Audience = "shop",
        IssuedAt = issued,
        NotBefore = issued,
        Expires = expires,
        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
    });
    using var request = new HttpRequestMessage(HttpMethod.Get, "/orders");
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}
