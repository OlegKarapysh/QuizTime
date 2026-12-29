#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for jwt-001 (marked answer: b).
// Creates the question's token unchanged, then once per option with that option's change, and reads each one the way
// a customer could: from what the browser received, without any key. An option holds if the score can't be found that
// way, neither in the text nor in the decoded header and payload. The marked option must be the only one. For c the
// browser receives a real HttpOnly cookie from Kestrel. Control: the unchanged token gives the score away.

using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "b";
var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

// --- snippet statements ---
var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = "https://id.example.com",
    Audience = "shop",
    Expires = DateTime.UtcNow.AddHours(1),
    Claims = new Dictionary<string, object> { ["sub"] = "c-1042", ["risk_score"] = 87 },
    SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
});
// --- end snippet statements ---

using var rsa = RSA.Create(2048);
var hmac = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
var received = new Dictionary<string, string>
{
    ["a"] = Create(new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256), TimeSpan.FromHours(1), withScore: true),
    ["b"] = Create(hmac, TimeSpan.FromHours(1), withScore: false),
    ["c"] = await ReceiveAsHttpOnlyCookie(token),
    ["d"] = Create(hmac, TimeSpan.FromMinutes(1), withScore: true),
};

var unchanged = ScoreIn(token);
var found = received.ToDictionary(r => r.Key, r => ScoreIn(r.Value));
var observed = $"score read without a key: unchanged token {unchanged ?? "none"}; {string.Join(", ", found.Select(f => $"{f.Key} {f.Value ?? "none"}"))}";
var matching = found.Where(f => f.Value is null).Select(f => f.Key).ToArray();

if (unchanged != "87" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL jwt-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS jwt-001: {observed}; only option {marked} matches");
return 0;

string Create(SigningCredentials credentials, TimeSpan lifetime, bool withScore)
{
    var claims = new Dictionary<string, object> { ["sub"] = "c-1042" };
    if (withScore) claims["risk_score"] = 87;
    return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://id.example.com",
        Audience = "shop",
        Expires = DateTime.UtcNow.Add(lifetime),
        Claims = claims,
        SigningCredentials = credentials,
    });
}

// The value of risk_score in the decoded payload, or null. Uses base64url and JSON only, no key and no JWT library.
static string? ScoreIn(string jwt)
{
    var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(jwt.Split('.')[1]));
    using var json = System.Text.Json.JsonDocument.Parse(payload);
    return json.RootElement.TryGetProperty("risk_score", out var score) ? score.ToString() : null;
}

static async Task<string> ReceiveAsHttpOnlyCookie(string value)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var app = builder.Build();
    app.MapGet("/", (HttpResponse response) => response.Cookies.Append("access_token", value, new CookieOptions { HttpOnly = true }));
    await app.StartAsync();
    using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(app.Urls.First()) };
    using var response = await client.GetAsync("/");
    await app.StopAsync();
    var cookie = response.Headers.GetValues("Set-Cookie").Single();
    if (!cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Not HttpOnly: {cookie}");
    return cookie.Split(';')[0]["access_token=".Length..];
}
