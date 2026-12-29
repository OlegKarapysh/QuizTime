#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for rbac-002 (marked answer: a).
// Runs the question's setup unchanged on Kestrel (Production, a loopback port) and confirms Ben's 403. Then it applies
// each option's change: b and c change only the token, d is the same setup with the two middlewares added before the
// endpoint, and a sets RoleClaimType. Exactly one change must turn the 403 into a 200. id.example.com can't be reached
// here, so the harness supplies its metadata (issuer and signing key).

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string marked = "a";
var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
var bensToken = Token("role", "Finance");

var builder = CreateBuilder();

// --- snippet statements ---
builder.Services.AddAuthentication().AddJwtBearer(o =>
{
    o.Authority = "https://id.example.com";
    o.Audience = "reports";
    o.MapInboundClaims = false; // keep the claim names from the token
});
builder.Services.AddAuthorization();

var app = builder.Build();

app.MapGet("/reports", () => new[] { "2026-Q3", "2026-Q4" })
    .RequireAuthorization(policy => policy.RequireRole("Finance"));
// --- end snippet statements ---

await app.StartAsync();
var unchanged = await GetReports(app, bensToken);
var renamed = await GetReports(app, Token("roles", "Finance"));
var array = await GetReports(app, Token("role", new[] { "Finance" }));
app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme)
    .TokenValidationParameters.RoleClaimType = "role";
var roleClaimType = await GetReports(app, bensToken);
await app.StopAsync();

var explicitBuilder = CreateBuilder();
explicitBuilder.Services.AddAuthentication().AddJwtBearer(o =>
{
    o.Authority = "https://id.example.com";
    o.Audience = "reports";
    o.MapInboundClaims = false;
});
explicitBuilder.Services.AddAuthorization();
var explicitApp = explicitBuilder.Build();
explicitApp.UseAuthentication();
explicitApp.UseAuthorization();
explicitApp.MapGet("/reports", () => new[] { "2026-Q3", "2026-Q4" })
    .RequireAuthorization(policy => policy.RequireRole("Finance"));
await explicitApp.StartAsync();
var middlewares = await GetReports(explicitApp, bensToken);
await explicitApp.StopAsync();

var statuses = new Dictionary<string, int> { ["a"] = roleClaimType, ["b"] = renamed, ["c"] = array, ["d"] = middlewares };
var observed = $"unchanged {unchanged}; with each change: {string.Join(", ", statuses.Select(s => $"{s.Key} {s.Value}"))}";
var matching = statuses.Where(s => s.Value == 200).Select(s => s.Key).ToArray();

if (unchanged != 403 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rbac-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rbac-002: {observed}; only option {marked} matches");
return 0;

WebApplicationBuilder CreateBuilder()
{
    var created = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    created.Logging.ClearProviders();
    created.WebHost.UseUrls("http://127.0.0.1:0");
    created.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        o.Configuration = new OpenIdConnectConfiguration { Issuer = "https://id.example.com", SigningKeys = { key } });
    return created;
}

string Token(string claim, object value) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = "https://id.example.com",
    Audience = "reports",
    Expires = DateTime.UtcNow.AddHours(1),
    Claims = new Dictionary<string, object> { ["sub"] = "ben", [claim] = value },
    SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
});

static async Task<int> GetReports(WebApplication target, string token)
{
    using var client = new HttpClient { BaseAddress = new Uri(target.Urls.First()) };
    using var request = new HttpRequestMessage(HttpMethod.Get, "/reports");
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}
