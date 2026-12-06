#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.12
#:property PublishAot=false

// Check for authentication-001 (marked answer: b).
// Runs the question's Billing setup unchanged on Kestrel (Production, a loopback port) with a test signing key in
// Idp:SigningKey, mints an unexpired token for the Feedback widget (iss https://id.example.com, aud feedback) with
// that key, and sends it on GET /invoices. Two controls prove the handler does validate: a token from another issuer
// and a token signed with another key must both get 401. Each option names a status code (b also the invoices); the
// check passes only if exactly the marked option matches what the Feedback token got.

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

var options = new Dictionary<string, Func<int, string, bool>>
{
    ["a"] = (status, _) => status == 401,
    ["b"] = (status, body) => status == 200 && body.Contains("INV-1001"),
    ["c"] = (status, _) => status == 403,
    ["d"] = (status, _) => status == 401,
};
const string marked = "b";

var keyBytes = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Configuration["Idp:SigningKey"] = Convert.ToBase64String(keyBytes);

// --- snippet statements ---
var signingKey = new SymmetricSecurityKey(
    Convert.FromBase64String(builder.Configuration["Idp:SigningKey"]!));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = "https://id.example.com",
        IssuerSigningKey = signingKey,
        ValidateAudience = false, // every token comes from our own IdP
    });
builder.Services.AddAuthorization();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/invoices", () => new[] { "INV-1001", "INV-1002" })
    .RequireAuthorization();
// --- end snippet statements ---

await app.StartAsync();

string Token(string issuer, string audience, byte[] key) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = issuer,
    Audience = audience,
    Subject = new ClaimsIdentity([new Claim("sub", "user-1")]),
    Expires = DateTime.UtcNow.AddHours(1),
    SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
});

using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

async Task<(int Status, string Body)> GetInvoices(string token)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/invoices");
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
}

var feedback = await GetInvoices(Token("https://id.example.com", "feedback", keyBytes));
var otherIssuer = await GetInvoices(Token("https://other.example.com", "feedback", keyBytes));
var otherKey = await GetInvoices(Token("https://id.example.com", "feedback", new byte[32]));
await app.StopAsync();

var matching = options.Where(o => o.Value(feedback.Status, feedback.Body)).Select(o => o.Key).ToArray();
if (otherIssuer.Status != 401 || otherKey.Status != 401 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authentication-001: Feedback token got {feedback.Status} \"{feedback.Body}\", other issuer {otherIssuer.Status}, other key {otherKey.Status}; matching options [{string.Join(", ", matching)}]; expected only {marked} and 401 for both controls");
    return 1;
}

Console.WriteLine($"PASS authentication-001: Feedback token got {feedback.Status} {feedback.Body} (other issuer and other key got 401), only option {marked} matches");
return 0;
