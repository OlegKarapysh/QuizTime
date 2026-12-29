#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for rbac-003 (marked answer: d).
// Runs the question's policies and endpoints unchanged on Kestrel (Production, a loopback port), with JWT bearer
// authentication registered before them, and calls the three endpoints with Olga's token. Exactly one option must list
// the statuses. Control: a token with all three roles gets 200 everywhere, so nothing else stands in Olga's way.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "d";
var options = new Dictionary<string, string>
{
    ["a"] = "200, 200, 200",
    ["b"] = "403, 200, 200",
    ["c"] = "401, 401, 200",
    ["d"] = "403, 403, 200",
};

var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication().AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
{
    ValidIssuer = "https://id.example.com",
    ValidAudience = "shop",
    IssuerSigningKey = key,
});

// --- snippet statements ---
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Clerk", policy => policy.RequireRole("Clerk"))
    .AddPolicy("Manager", policy => policy.RequireRole("Manager"))
    .AddPolicy("Owner", policy => policy.RequireRole("Owner"));

var app = builder.Build();

app.MapGet("/till", () => "Till").RequireAuthorization("Clerk");
app.MapGet("/discounts", () => "Discounts").RequireAuthorization("Manager");
app.MapGet("/payroll", () => "Payroll").RequireAuthorization("Owner");
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var olga = await Call("Owner");
var everyRole = await Call("Clerk", "Manager", "Owner");
await app.StopAsync();

var observed = $"Olga gets {olga}; a user with all three roles gets {everyRole}";
var matching = options.Where(o => o.Value == olga).Select(o => o.Key).ToArray();

if (everyRole != "200, 200, 200" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rbac-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rbac-003: {observed}; only option {marked} matches");
return 0;

async Task<string> Call(params string[] roles)
{
    var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://id.example.com",
        Audience = "shop",
        Expires = DateTime.UtcNow.AddHours(1),
        Claims = new Dictionary<string, object> { ["role"] = roles is [var single] ? single : roles },
        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
    });
    var statuses = new List<int>();
    foreach (var path in new[] { "/till", "/discounts", "/payroll" })
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", token);
        using var response = await client.SendAsync(request);
        statuses.Add((int)response.StatusCode);
    }
    return string.Join(", ", statuses);
}
