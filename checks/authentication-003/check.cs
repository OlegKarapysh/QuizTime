#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for authentication-003 (marked answer: c).
// Runs the question's setup unchanged on Kestrel (Production, a loopback port), sends the three requests in order and
// compares the status codes with every option. id.example.com can't be reached here, so the harness supplies its
// metadata (issuer and signing key) in place of the download. Control: a manager's valid token gets 200, so the role
// and the token format are right.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string marked = "c";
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
    o.Audience = "reports";
});
builder.Services.AddAuthorization();

var app = builder.Build();

app.MapGet("/reports/sales", () => new[] { "2026-Q3", "2026-Q4" })
    .RequireAuthorization(policy => policy.RequireRole("manager"));
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

int[] statuses =
[
    await GetReport(null),
    await GetReport(Token("manager", expiresIn: TimeSpan.FromHours(-1))),
    await GetReport(Token("clerk", expiresIn: TimeSpan.FromHours(1))),
];
var control = await GetReport(Token("manager", expiresIn: TimeSpan.FromHours(1)));
await app.StopAsync();

var observed = $"{string.Join(", ", statuses)}; a manager's valid token {control}";
var options = new Dictionary<string, int[]>
{
    ["a"] = [401, 403, 403],
    ["b"] = [403, 401, 403],
    ["c"] = [401, 401, 403],
    ["d"] = [401, 401, 401],
}.ToDictionary(o => o.Key, o => control == 200 && o.Value.SequenceEqual(statuses));
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authentication-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS authentication-003: {observed}; only option {marked} matches");
return 0;

string Token(string role, TimeSpan expiresIn)
{
    var expires = DateTimeOffset.UtcNow.Add(expiresIn).ToUnixTimeSeconds();
    var payload = $$"""{ "iss": "https://id.example.com", "aud": "reports", "sub": "u-17", "role": "{{role}}", "exp": {{expires}} }""";
    return new JsonWebTokenHandler().CreateToken(payload, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
}

async Task<int> GetReport(string? token)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/reports/sales");
    if (token is not null) request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}
