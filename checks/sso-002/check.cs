#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for sso-002 (marked answer: b).
// Runs the shop and the portal as two apps with content roots of their own and one folder for the keys. A user signs in
// to the shop, and the portal gets the shop's cookie. An option matches if the portal then knows the user. Without a
// change it must not, although the portal can read the key that protects the cookie.

using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

const string marked = "b";

var root = Directory.CreateTempSubdirectory("sso-002-").FullName;
try
{
    var question = await UseShopCookieInPortalAsync("question");
    var results = new Dictionary<string, string>();
    foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await UseShopCookieInPortalAsync(option);

    var controls = question == "shop: Ada, portal: not signed in, same key: True";
    var observed = $"without a change [{question}]; " + string.Join("; ", results.Select(r => $"{r.Key} [{r.Value}]"));
    var matching = results.Where(r => controls && r.Value.StartsWith("shop: Ada, portal: Ada")).Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL sso-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS sso-002: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

async Task<string> UseShopCookieInPortalAsync(string option)
{
    var keys = Directory.CreateDirectory(Path.Combine(root, option, "keys")).FullName;
    await using var shop = await StartAsync("shop", option, keys);
    await using var portal = await StartAsync("portal", option, keys);
    using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });

    using var signIn = await http.PostAsync($"{shop.Urls.First()}/sign-in", null);
    var cookie = signIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    var shopKey = shop.Services.GetRequiredService<IKeyManager>().GetAllKeys().Single().KeyId;
    var sameKey = portal.Services.GetRequiredService<IKeyManager>().GetAllKeys().Any(key => key.KeyId == shopKey);
    return $"shop: {await GetUserAsync(shop)}, portal: {await GetUserAsync(portal)}, same key: {sameKey}";

    async Task<string> GetUserAsync(WebApplication app)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{app.Urls.First()}/me");
        // The browser sends the cookie to both hosts under its name. In option c the portal looks for another name.
        request.Headers.Add("Cookie", cookie);
        using var response = await http.SendAsync(request);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadAsStringAsync() : "not signed in";
    }
}

async Task<WebApplication> StartAsync(string name, string option, string keys)
{
    var folder = Directory.CreateDirectory(Path.Combine(root, option, name)).FullName;
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = folder });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");

#pragma warning disable format
// --- snippet statements ---
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo("/var/shop-keys"));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = ".Shop.Auth";
        o.Cookie.Domain = ".shop.example";
    });
// --- end snippet statements ---
#pragma warning restore format

    // The question's folder doesn't exist on this machine, so both apps get another shared one.
    var protection = builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys));
    if (option == "b") protection.SetApplicationName("Shop");
    builder.Services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, o =>
    {
        if (option == "a") o.Cookie.SameSite = SameSiteMode.None;
        if (option == "c") o.Cookie.Name = $".{name}.Auth";
        if (option == "d") o.ExpireTimeSpan = TimeSpan.FromDays(30);
    });

    builder.Services.AddAuthorization();
    var app = builder.Build();
    app.MapPost("/sign-in", (HttpContext http) =>
        http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "Ada")], "password"))));
    app.MapGet("/me", (ClaimsPrincipal user) => user.Identity!.Name).RequireAuthorization();
    await app.StartAsync();
    return app;
}
