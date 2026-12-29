#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Authentication.OpenIdConnect@10.0.16
#:property PublishAot=false

// Check for sso-003 (marked answer: c).
// Runs the question's app and opens a protected page the way the load balancer does: over HTTP, with the public host and
// X-Forwarded-Proto. The address in the redirect to the provider must be the registered one except for its scheme. As
// controls, a request over plain HTTP without the header gets the same address, and with the forwarded headers
// processed the address is the registered one. Options a, b and d would need another path, host or an error in the app.

using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

const string marked = "c";
const string registered = "https://www.shop.example/signin-oidc";

var (address, cookies) = await OpenOrdersAsync(processHeaders: false, forwarded: true);
var (withoutHeader, _) = await OpenOrdersAsync(processHeaders: false, forwarded: false);
var (processed, _) = await OpenOrdersAsync(processHeaders: true, forwarded: true);

var controls = withoutHeader == address && processed == registered;
var observed = $"the app sends redirect_uri {address}, with the forwarded headers processed {processed}; correlation cookie set: {cookies}";
var uri = new Uri(address);
var options = new Dictionary<string, bool>
{
    ["a"] = uri.AbsolutePath != "/signin-oidc",
    ["b"] = uri.Host != "www.shop.example",
    ["c"] = address == "http://www.shop.example/signin-oidc",
    ["d"] = !cookies,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL sso-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS sso-003: {observed}; only option {marked} matches");
return 0;

async Task<(string RedirectUri, bool CorrelationCookie)> OpenOrdersAsync(bool processHeaders, bool forwarded)
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Configuration["Oidc:ClientId"] = "shop";
    builder.Services.AddAuthorization();
    builder.Services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, o =>
        o.Configuration = new OpenIdConnectConfiguration { AuthorizationEndpoint = "https://login.example/authorize" });
    if (processHeaders) builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedProto);
    if (processHeaders) builder.Services.AddTransient<IStartupFilter, ForwardedHeadersFirst>();

#pragma warning disable format
// --- snippet statements ---
builder.Services.AddAuthentication(o =>
    {
        o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
    })
    .AddCookie()
    .AddOpenIdConnect(o => builder.Configuration.Bind("Oidc", o));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
// --- end snippet statements ---
#pragma warning restore format

    app.MapGet("/orders", () => "orders").RequireAuthorization();
    await app.StartAsync();

    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
    var request = new HttpRequestMessage(HttpMethod.Get, $"{app.Urls.First()}/orders");
    request.Headers.Host = "www.shop.example";
    if (forwarded) request.Headers.Add("X-Forwarded-Proto", "https");
    using var response = await http.SendAsync(request);
    var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
    var hasCookie = response.Headers.TryGetValues("Set-Cookie", out var set) && set.Any(c => c.Contains("Correlation"));
    await app.DisposeAsync();
    return (query["redirect_uri"].ToString(), hasCookie);
}

class ForwardedHeadersFirst : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseForwardedHeaders();
        next(app);
    };
}
