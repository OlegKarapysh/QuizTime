#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for jwt-002 (marked answer: c).
// Runs the question's setup unchanged on Kestrel (Production, a loopback port). A small stand-in for the identity
// provider answers the handler's own downloads (metadata and signing keys) and records them. It issues Ana's token
// with the role it has stored, then takes the role away, then signs her out. The same token goes to /discounts after
// each step, and the last status decides. Controls: a token issued after the change gets 403, and the API asked the
// provider for nothing but metadata and keys.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "c";
using var provider = new IdentityProvider();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o => o.BackchannelHttpHandler = provider);

// --- snippet statements ---
builder.Services.AddAuthentication().AddJwtBearer(o =>
{
    o.Authority = "https://id.example.com";
    o.Audience = "shop";
});
builder.Services.AddAuthorization();

var app = builder.Build();

app.MapGet("/discounts", () => new[] { "SPRING", "VIP" })
    .RequireAuthorization(policy => policy.RequireRole("Manager"));
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var copy = provider.SignIn("ana");
var before = await GetDiscounts(copy);
provider.RemoveRole("ana");
var afterRoleChange = await GetDiscounts(copy);
provider.SignOut("ana");
var afterSignOut = await GetDiscounts(copy);
var newToken = await GetDiscounts(provider.SignIn("ana"));
await app.StopAsync();

var asked = string.Join(", ", provider.Requests.Distinct().Order(StringComparer.Ordinal));
var observed = $"the copied token gets {before}, after the role change {afterRoleChange}, after the sign-out {afterSignOut}; a new token gets {newToken}; the API asked the provider for {asked}";
var options = new Dictionary<string, bool>
{
    ["a"] = afterRoleChange == 200 && afterSignOut == 401,
    ["b"] = afterSignOut == 403,
    ["c"] = afterRoleChange == 200 && afterSignOut == 200,
    ["d"] = afterRoleChange == 401 && afterSignOut == 401,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
var controls = before == 200 && newToken == 403 && asked == "/.well-known/jwks.json, /.well-known/openid-configuration";

if (!controls || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL jwt-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS jwt-002: {observed}; only option {marked} matches");
return 0;

async Task<int> GetDiscounts(string token)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/discounts");
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}

class IdentityProvider : HttpMessageHandler
{
    private const string Issuer = "https://id.example.com";
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "k1" };
    private readonly Dictionary<string, string?> _roles = new() { ["ana"] = "Manager" };
    private readonly HashSet<string> _sessions = [];

    public List<string> Requests { get; } = [];

    public string SignIn(string user)
    {
        _sessions.Add(user);
        var claims = new Dictionary<string, object> { ["sub"] = user };
        if (_roles[user] is { } role) claims["role"] = role;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "shop",
            Expires = DateTime.UtcNow.AddMinutes(30),
            Claims = claims,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
    }

    public void RemoveRole(string user) => _roles[user] = null;

    public void SignOut(string user) => _sessions.Remove(user);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        lock (Requests) Requests.Add(path);
        var parameters = _key.Rsa.ExportParameters(false);
        object? body = path switch
        {
            "/.well-known/openid-configuration" => new { issuer = Issuer, jwks_uri = Issuer + "/.well-known/jwks.json" },
            "/.well-known/jwks.json" => new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA", use = "sig", kid = _key.KeyId, alg = "RS256",
                        n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            },
            _ => null,
        };
        return Task.FromResult(body is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), null, "application/json") });
    }
}
