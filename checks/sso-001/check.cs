#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Authentication.OpenIdConnect@10.0.16
#:property PublishAot=false

// Check for sso-001 (marked answer: d).
// Runs a small OpenID Connect provider with a session cookie of its own, and the orders app once with the question's
// endpoint and once per option. A browser signs in as Ada, signs out, and opens the orders again. An option matches if
// the provider then asks for a password. In the question's app Ada must be signed in again without one, and also if a
// second SignOutAsync is added and the redirect stays.

using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string marked = "d";
const string password = "the provider asks for a password";

var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "check" };
await using var provider = await StartProviderAsync();
var issuer = provider.Urls.First();

var question = await SignInOutInAsync("question");
var results = new Dictionary<string, string>();
foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await SignInOutInAsync(option);

var ownRedirect = await SignInOutInAsync("own redirect");
var controls = question == "first sign-in with a password, then orders of Ada" && ownRedirect == question;
var observed = $"after the sign-out, the next visitor of the question's app gets [{question}], "
    + $"with a second SignOutAsync before the redirect [{ownRedirect}]; "
    + string.Join("; ", results.Select(r => $"{r.Key} [{r.Value}]"));
var matching = results.Where(r => controls && r.Value == $"first sign-in with a password, then {password}").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sso-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sso-001: {observed}; only option {marked} matches");
return 0;

// The provider remembers who signed in with a password in a cookie, as real ones do.
async Task<WebApplication> StartProviderAsync()
{
    var app = CreateApp(_ => { });
    var nonces = new ConcurrentDictionary<string, string>();
    app.MapGet("/authorize", (HttpContext http, string redirect_uri, string state, string nonce) =>
    {
        if (!http.Request.Cookies.ContainsKey("provider-session")) return Results.Text(password);
        var code = Guid.NewGuid().ToString("N");
        nonces[code] = nonce;
        return Results.Redirect($"{redirect_uri}?code={code}&state={Uri.EscapeDataString(state)}");
    });
    app.MapPost("/password", (HttpContext http) => http.Response.Cookies.Append("provider-session", "ada"));
    app.MapPost("/token", async (HttpContext http) =>
    {
        var form = await http.Request.ReadFormAsync();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://login.test",
            Audience = "orders",
            Subject = new ClaimsIdentity([new("sub", "1"), new("name", "Ada"), new("nonce", nonces[form["code"]!])]),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
        return Results.Json(new { access_token = "unused", token_type = "Bearer", id_token = token });
    });
    app.MapGet("/logout", (HttpContext http, string post_logout_redirect_uri) =>
    {
        http.Response.Cookies.Delete("provider-session");
        return Results.Redirect(post_logout_redirect_uri);
    });
    await app.StartAsync();
    return app;
}

async Task<WebApplication> StartOrdersAppAsync(string option)
{
    var app = CreateApp(services =>
    {
        services.AddAuthorization();
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie(o => o.ExpireTimeSpan = option == "b" ? TimeSpan.FromSeconds(1) : TimeSpan.FromHours(8))
            .AddOpenIdConnect(o =>
            {
                o.ClientId = "orders";
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.ResponseMode = OpenIdConnectResponseMode.Query;
                o.TokenValidationParameters.NameClaimType = "name";
                // The check runs over HTTP, where a client doesn't send back cookies that are marked as secure.
                o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.Configuration = new OpenIdConnectConfiguration
                {
                    Issuer = "https://login.test",
                    AuthorizationEndpoint = $"{issuer}/authorize",
                    TokenEndpoint = $"{issuer}/token",
                    EndSessionEndpoint = $"{issuer}/logout",
                };
                o.Configuration.SigningKeys.Add(key);
            });
    });
    app.MapGet("/", (ClaimsPrincipal user) => $"orders of {user.Identity!.Name}").RequireAuthorization();
    app.MapGet("/bye", () => "goodbye");

    if (option is "question" or "b")
    {
#pragma warning disable format
// --- snippet statements ---
app.MapPost("/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/");
});
// --- end snippet statements ---
#pragma warning restore format
    }
    else if (option == "a")
    {
        app.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            foreach (var name in http.Request.Cookies.Keys) http.Response.Cookies.Delete(name);
            return Results.Redirect("/");
        });
    }
    else if (option == "c")
    {
        app.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/bye");
        });
    }
    else if (option == "d")
    {
        app.MapPost("/logout", () => Results.SignOut(authenticationSchemes:
            [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]));
    }
    else
    {
        app.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await http.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme);
            return Results.Redirect("/");
        });
    }

    await app.StartAsync();
    return app;
}

// Follows redirects like a browser, with one cookie jar per host and port.
async Task<string> SignInOutInAsync(string option)
{
    await using var orders = await StartOrdersAppAsync(option);
    var jars = new Dictionary<string, CookieContainer>();
    var home = orders.Urls.First();

    var first = await SendAsync(HttpMethod.Get, $"{home}/");
    if (first != password) return $"no password at first: {first}";
    await SendAsync(HttpMethod.Post, $"{issuer}/password");
    var signedIn = await SendAsync(HttpMethod.Get, $"{home}/");
    if (signedIn != "orders of Ada") return $"no sign-in: {signedIn}";

    await SendAsync(HttpMethod.Post, $"{home}/logout");
    if (option == "b") await Task.Delay(1200);
    return $"first sign-in with a password, then {await SendAsync(HttpMethod.Get, $"{home}/")}";

    async Task<string> SendAsync(HttpMethod method, string url)
    {
        for (var hops = 0; hops < 10; hops++)
        {
            var target = new Uri(url);
            if (!jars.TryGetValue(target.Authority, out var jar)) jars[target.Authority] = jar = new CookieContainer();
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = jar });
            using var response = await http.SendAsync(new HttpRequestMessage(method, target));
            if (response.Headers.Location is not { } location) return await response.Content.ReadAsStringAsync();
            url = new Uri(target, location).ToString();
            method = HttpMethod.Get;
        }

        return "too many redirects";
    }
}

static WebApplication CreateApp(Action<IServiceCollection> configure)
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    configure(builder.Services);
    return builder.Build();
}
