#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for docker-003 (marked answer: a).
// Plays a deployment in one process: a user signs in at the old app, and the new app gets the same cookie. Both have
// the same content root, as two containers of one image do. A container's own files are a folder of its own here, and
// a volume is a folder that both apps get. For option d, one cache object that both apps get takes the place of Redis.
// An option matches if the new app knows the user.

using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

const string marked = "a";

var sharedCache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
var root = Directory.CreateTempSubdirectory("docker-003-").FullName;
try
{
    var question = await DeployAsync("question");
    var results = new Dictionary<string, string>();
    foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await DeployAsync(option);

    var controls = question == "before: Ada, after: signed out";
    var observed = $"the question's app [{question}]; " + string.Join("; ", results.Select(r => $"{r.Key} [{r.Value}]"));
    var matching = results.Where(r => controls && r.Value == "before: Ada, after: Ada").Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL docker-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS docker-003: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

async Task<string> DeployAsync(string option)
{
    using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
    string cookie, before;
    await using (var old = await StartAsync(option, "old"))
    {
        using var signIn = await http.PostAsync($"{old.Urls.First()}/sign-in", null);
        cookie = string.Join("; ", signIn.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        before = await GetUserAsync(old);
        await old.StopAsync();
    }

    await using var replacement = await StartAsync(option, "new");
    return $"before: {before}, after: {await GetUserAsync(replacement)}";

    async Task<string> GetUserAsync(WebApplication app)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{app.Urls.First()}/me");
        request.Headers.Add("Cookie", cookie);
        using var response = await http.SendAsync(request);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadAsStringAsync() : "signed out";
    }
}

async Task<WebApplication> StartAsync(string option, string container)
{
    var image = Directory.CreateDirectory(Path.Combine(root, option, "app")).FullName;
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = image });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");

#pragma warning disable format
// --- snippet statements ---
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => o.ExpireTimeSpan = TimeSpan.FromDays(30));
// --- end snippet statements ---
#pragma warning restore format

    var keys = Path.Combine(root, option, option == "a" ? "volume" : container);
    builder.Services.AddDataProtection().PersistKeysToFileSystem(Directory.CreateDirectory(keys));
    builder.Services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, o =>
    {
        if (option == "c") o.ExpireTimeSpan = TimeSpan.FromDays(365);
    });
    if (option == "d") builder.Services.AddSingleton<IDistributedCache>(sharedCache).AddSession();

    builder.Services.AddAuthorization();
    var app = builder.Build();
    if (option == "d") app.UseSession();
    app.MapPost("/sign-in", async (HttpContext http) =>
    {
        if (option == "d") http.Session.SetString("user", "Ada");
        await http.SignInAsync(
            new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "Ada")], "password")),
            new AuthenticationProperties { IsPersistent = option == "b" });
    });
    app.MapGet("/me", (ClaimsPrincipal user) => user.Identity!.Name).RequireAuthorization();
    await app.StartAsync();
    return app;
}
