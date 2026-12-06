#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for web-vulnerabilities-004 (marked answer: a).
// Runs the question's CORS and cookie setup unchanged on Kestrel (Production, a loopback port). A harness-only
// endpoint signs a user in to get the auth cookie. Then it sends what the browser sends for the fetch: GET /api/me
// with Origin https://evil.example and the cookie, and, although a simple GET needs none, a preflight too. It applies
// the Fetch Standard's CORS check for credentials mode "include" (Access-Control-Allow-Origin equals the origin and
// Access-Control-Allow-Credentials is true) to both responses. Each option is evaluated against what was observed;
// the check passes only if exactly the marked option holds. A control confirms the code comment: AllowAnyOrigin()
// with AllowCredentials() throws when the policy is built.

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Cors.Infrastructure;

const string marked = "a";
const string origin = "https://evil.example";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");

// --- snippet statements ---
builder.Services.AddCors(o => o.AddPolicy("spa", p => p
    .SetIsOriginAllowed(_ => true) // AllowAnyOrigin() threw with AllowCredentials()
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.SameSite = SameSiteMode.None; // the SPA is on another site
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    });
builder.Services.AddAuthorization();

var app = builder.Build();
app.UseCors("spa");
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/me", (ClaimsPrincipal user) => new { name = user.Identity!.Name })
    .RequireAuthorization();
// --- end snippet statements ---

app.MapPost("/test/sign-in", (HttpContext context) =>
    context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "ann")], "test"))));

await app.StartAsync();
using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
{
    BaseAddress = new Uri(app.Urls.First()),
};

using var signIn = await client.PostAsync("/test/sign-in", null);
var setCookie = signIn.Headers.GetValues("Set-Cookie").Single();
var cookie = setCookie[..setCookie.IndexOf(';')];
var cookieIsCrossSite = setCookie.Contains("samesite=none", StringComparison.OrdinalIgnoreCase);

using var get = new HttpRequestMessage(HttpMethod.Get, "/api/me");
get.Headers.Add("Origin", origin);
get.Headers.Add("Cookie", cookie);
using var response = await client.SendAsync(get);
var status = (int)response.StatusCode;
var body = await response.Content.ReadAsStringAsync();
var allowOrigin = Header(response, "Access-Control-Allow-Origin");
var allowCredentials = Header(response, "Access-Control-Allow-Credentials");

using var options = new HttpRequestMessage(HttpMethod.Options, "/api/me");
options.Headers.Add("Origin", origin);
options.Headers.Add("Access-Control-Request-Method", "GET");
using var preflight = await client.SendAsync(options);
await app.StopAsync();

var wildcardRejected = false;
try
{
    new CorsPolicyBuilder().AllowAnyOrigin().AllowCredentials().Build();
}
catch (InvalidOperationException)
{
    wildcardRejected = true;
}

var holds = new Dictionary<string, bool>
{
    ["a"] = status == 200 && body.Contains("\"ann\"") && CorsCheck(response),
    ["b"] = allowOrigin == "*",
    ["c"] = !CorsCheck(preflight),
    ["d"] = status == 401,
};
var matching = holds.Where(o => o.Value).Select(o => o.Key).ToArray();
var observed = $"cookie SameSite=None {cookieIsCrossSite}; GET {status} {body}, Allow-Origin {allowOrigin}, Allow-Credentials {allowCredentials}; " +
    $"preflight {(int)preflight.StatusCode} passes {CorsCheck(preflight)}; AllowAnyOrigin+AllowCredentials rejected {wildcardRejected}";

if (!cookieIsCrossSite || !wildcardRejected || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL web-vulnerabilities-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS web-vulnerabilities-004: {observed}; only option {marked} holds");
return 0;

static string? Header(HttpResponseMessage message, string name) =>
    message.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

// Fetch Standard 4.10 CORS check, for a request whose credentials mode is "include".
static bool CorsCheck(HttpResponseMessage message) =>
    Header(message, "Access-Control-Allow-Origin") == origin && Header(message, "Access-Control-Allow-Credentials") == "true";
