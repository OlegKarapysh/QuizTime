#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for cbac-002 (marked answer: b).
// Runs the question's endpoint unchanged on Kestrel (Production, a loopback port) with JWT bearer authentication and
// confirms the 403. Then it tries each option's policy with tokens whose scope claim is one string: orders.write alone,
// with others before and after it, and texts that only look like it. An option holds if exactly the tokens that were
// granted orders.write get in. Control: with the scopes as a JSON array, the original policy lets the token in.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "b";
var policies = new Dictionary<string, Action<AuthorizationPolicyBuilder>>
{
    ["a"] = policy => policy.RequireClaim("scope", "orders.read", "orders.write"),
    ["b"] = policy => policy.RequireAssertion(context =>
        context.User.FindFirst("scope")?.Value.Split(' ').Contains("orders.write") == true),
    ["c"] = policy => policy.RequireAssertion(context =>
        context.User.FindFirst("scope")?.Value.Contains("orders.write") == true),
    ["d"] = policy => policy.RequireClaim("scope", "orders.read orders.write"),
};
string[] granted = ["orders.write", "orders.read orders.write", "orders.write orders.read", "profile orders.write orders.read"];
string[] notGranted = ["orders.read", "orders.write.drafts", "orders.read orders.write.drafts", "profile"];

var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication().AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
{
    ValidIssuer = "https://id.example.com",
    ValidAudience = "orders",
    IssuerSigningKey = key,
});
builder.Services.AddAuthorization();
var app = builder.Build();

// --- snippet statements ---
app.MapPost("/orders", () => Results.Ok())
    .RequireAuthorization(policy => policy.RequireClaim("scope", "orders.write"));
// --- end snippet statements ---

foreach (var (id, policy) in policies) app.MapPost($"/{id}", () => Results.Ok()).RequireAuthorization(policy);

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var original = await Post("/orders", "orders.read orders.write");
var asArray = await Post("/orders", new[] { "orders.read", "orders.write" });

var results = new Dictionary<string, (int Refused, int LetIn)>();
foreach (var id in policies.Keys)
{
    var refused = 0;
    foreach (var scope in granted)
        if (await Post($"/{id}", scope) != 200) refused++;
    var letIn = 0;
    foreach (var scope in notGranted)
        if (await Post($"/{id}", scope) == 200) letIn++;
    results[id] = (refused, letIn);
}
await app.StopAsync();

var observed = $"the original policy gives {original}, with an array {asArray}; {string.Join("; ", results.Select(r => $"{r.Key} refuses {r.Value.Refused} of {granted.Length} granted and lets in {r.Value.LetIn} of {notGranted.Length} others"))}";
var matching = results.Where(r => r.Value is (0, 0)).Select(r => r.Key).ToArray();

if (original != 403 || asArray != 200 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL cbac-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS cbac-002: {observed}; only option {marked} matches");
return 0;

async Task<int> Post(string path, object scope)
{
    var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://id.example.com",
        Audience = "orders",
        Expires = DateTime.UtcNow.AddHours(1),
        Claims = new Dictionary<string, object> { ["sub"] = "client-1", ["scope"] = scope },
        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
    });
    using var request = new HttpRequestMessage(HttpMethod.Post, path);
    request.Headers.Authorization = new("Bearer", token);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}
