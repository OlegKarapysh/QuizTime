#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for authorization-002 (marked answer: c).
// Runs the question's policies and endpoint unchanged on Kestrel (Production, a loopback port) with a test
// authentication scheme that turns the X-Roles header into role claims, calls the endpoint as Ana, Ben and Cleo, and
// compares who got a 200 with every option.

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

const string marked = "c";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("Test", null);

// --- snippet statements ---
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Staff", policy => policy.RequireRole("Staff"))
    .AddPolicy("Finance", policy => policy.RequireRole("Finance"));

var app = builder.Build();

var admin = app.MapGroup("/admin").RequireAuthorization("Staff");

admin.MapGet("/payouts", () => new[] { "PO-501", "PO-502" })
    .RequireAuthorization("Finance");
// --- end snippet statements ---

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var (ana, ben, cleo) = (await GetPayouts("Staff"), await GetPayouts("Finance"), await GetPayouts("Staff,Finance"));
await app.StopAsync();

var observed = $"Ana {ana}, Ben {ben}, Cleo {cleo}";
var options = new Dictionary<string, bool>
{
    ["a"] = (ana, ben, cleo) == (200, 403, 200),
    ["b"] = (ana, ben, cleo) == (403, 200, 200),
    ["c"] = (ana, ben, cleo) == (403, 403, 200),
    ["d"] = (ana, ben, cleo) == (200, 200, 200),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL authorization-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS authorization-002: {observed}; only option {marked} matches");
return 0;

async Task<int> GetPayouts(string roles)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/admin/payouts");
    request.Headers.Add("X-Roles", roles);
    using var response = await client.SendAsync(request);
    return (int)response.StatusCode;
}

sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var roles = Request.Headers["X-Roles"].ToString().Split(',').Select(role => new Claim(ClaimTypes.Role, role));
        return Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity(roles, "Test")), "Test")));
    }
}
