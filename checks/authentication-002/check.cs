#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for authentication-002 (marked answer: b).
// Runs the question's setup unchanged on Kestrel (Production, a loopback port) and sends one token per option, with
// the option's payload plus iss and exp, signed with the key the identity provider would publish. Exactly one option
// must get 200. id.example.com can't be reached here, so the harness supplies its metadata (issuer and signing key)
// in place of the download; Authority and Audience stay as the question sets them. Control: the token of the marked
// option from another issuer gets 401.

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string marked = "b";
var payloads = new Dictionary<string, string>
{
    ["a"] = """{ "aud": "shop-spa", "scope": "billing.read" }""",
    ["b"] = """{ "aud": ["shop-spa", "billing"], "scope": "profile" }""",
    ["c"] = """{ "azp": "billing", "scope": "billing.read profile" }""",
    ["d"] = """{ "aud": "billing/invoices", "scope": "billing.read" }""",
};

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
    o.Audience = "billing";
});
builder.Services.AddAuthorization();

var app = builder.Build();

app.MapGet("/invoices", () => new[] { "INV-1001", "INV-1002" })
    .RequireAuthorization();
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var statuses = new Dictionary<string, int>();
foreach (var (id, payload) in payloads) statuses[id] = await GetInvoices(payload, "https://id.example.com");
var otherIssuer = await GetInvoices(payloads[marked], "https://other.example.com");
await app.StopAsync();

var observed = $"status per token: {string.Join(", ", statuses.Select(s => $"{s.Key} {s.Value}"))}; {marked}'s payload from another issuer {otherIssuer}";
var options = statuses.ToDictionary(s => s.Key, s => s.Value == 200 && otherIssuer == 401);
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authentication-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS authentication-002: {observed}; only option {marked} matches");
return 0;

async Task<int> GetInvoices(string payload, string issuer)
{
    var json = JsonNode.Parse(payload)!;
    json["iss"] = issuer;
    json["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
    var token = new JsonWebTokenHandler().CreateToken(json.ToJsonString(), new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
    using var request = new HttpRequestMessage(HttpMethod.Get, "/invoices");
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}
