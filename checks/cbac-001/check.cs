#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for cbac-001 (marked answer: c).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) with JWT bearer authentication, and
// posts a review with each customer's token. Exactly one option must name the customers who get a 200. Control: with
// the allowed value "true" in the policy, as the explanation suggests, only Ana gets in.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "c";
var options = new Dictionary<string, string>
{
    ["a"] = "Ana",
    ["b"] = "Ana, Ben, Cleo",
    ["c"] = "Ana, Ben",
    ["d"] = "nobody",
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
builder.Services.AddAuthorization();
var app = builder.Build();

// --- snippet statements ---
app.MapPost("/reviews", () => Results.Ok())
    .RequireAuthorization(policy => policy.RequireClaim("email_verified"));
// --- end snippet statements ---

app.MapPost("/with-value", () => Results.Ok())
    .RequireAuthorization(policy => policy.RequireClaim("email_verified", "true"));

var tokens = new Dictionary<string, string>
{
    ["Ana"] = Token(new() { ["sub"] = "ana", ["email_verified"] = true }),
    ["Ben"] = Token(new() { ["sub"] = "ben", ["email_verified"] = false }),
    ["Cleo"] = Token(new() { ["sub"] = "cleo" }),
};

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var admitted = await Post("/reviews");
var withValue = await Post("/with-value");
await app.StopAsync();

var observed = $"let in: {admitted}; with the value \"true\" in the policy: {withValue}";
var matching = options.Where(o => o.Value == admitted).Select(o => o.Key).ToArray();

if (withValue != "Ana" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL cbac-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS cbac-001: {observed}; only option {marked} matches");
return 0;

string Token(Dictionary<string, object> claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = "https://id.example.com",
    Audience = "shop",
    Expires = DateTime.UtcNow.AddHours(1),
    Claims = claims,
    SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
});

async Task<string> Post(string path)
{
    var passed = new List<string>();
    foreach (var (customer, token) in tokens)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new("Bearer", token);
        using var response = await client.SendAsync(request);
        if ((int)response.StatusCode == 200) passed.Add(customer);
        else if ((int)response.StatusCode != 403) throw new InvalidOperationException($"{customer} got {(int)response.StatusCode}");
    }
    return passed.Count == 0 ? "nobody" : string.Join(", ", passed);
}
