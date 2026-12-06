#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.12
#:property PublishAot=false

// Check for authorization-001 (marked answer: b).
// Hosts the question's controller unchanged on Kestrel (Production, a loopback port) behind the JwtBearer handler,
// mints signed tokens with a test key, and sends POST /api/refunds/7/approve with a Support-only token.
// A Finance-only token is the control: it must get 200, so the endpoint and the tokens work.
// Each option names a status code; the check passes only if exactly the marked option names the observed one.

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

var options = new Dictionary<string, int>
{
    ["a"] = 200,
    ["b"] = 403,
    ["c"] = 401,
    ["d"] = 200,
};
const string marked = "b";

const string issuer = "https://id.example.com";
const string audience = "shop-api";
var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = key,
    });
builder.Services.AddAuthorization();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.StartAsync();

string Token(string role) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = issuer,
    Audience = audience,
    Subject = new ClaimsIdentity([new Claim("sub", "user-1"), new Claim("role", role)]),
    SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
});

using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

async Task<int> Approve(string role)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/refunds/7/approve");
    request.Headers.Authorization = new("Bearer", Token(role));
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}

var support = await Approve("Support");
var finance = await Approve("Finance");
await app.StopAsync();

var matching = options.Where(o => o.Value == support).Select(o => o.Key).ToArray();
if (finance != 200 || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authorization-001: Support got {support}, Finance control got {finance}; matching options [{string.Join(", ", matching)}]; expected only {marked} and a 200 control");
    return 1;
}

Console.WriteLine($"PASS authorization-001: Support-only token got {support} (Finance-only control got {finance}), only option {marked} matches");
return 0;

// --- snippet types ---
[ApiController]
[Route("api/refunds")]
[Authorize(Roles = "Finance")]
public class RefundsController : ControllerBase
{
    [HttpGet("{id:int}")]
    public IActionResult Get(int id) => Ok(new { id, status = "pending" });

    [HttpPost("{id:int}/approve")]
    [Authorize(Roles = "Support,Finance")]
    public IActionResult Approve(int id) => Ok(new { id, status = "approved" });
}
