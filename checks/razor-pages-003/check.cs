#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for razor-pages-003 (marked answer: d).
// Opens the cart page on Kestrel with a client that keeps cookies, like a browser, and sends the question's POST:
// 400, and the handler doesn't run. The same POST with the page's token in the header must run it. a is tried with a
// CORS policy that allows every origin, b with the cookies that the client sends anyway. With
// [IgnoreAntiforgeryToken] the POST works, but it must also be refused from another site for c to keep the page safe.

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

const string marked = "d";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var carts = new CartStore();
builder.Services.AddSingleton(carts);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.SetIsOriginAllowed(_ => true).AllowAnyMethod().AllowAnyHeader().AllowCredentials()));
builder.Services.AddRazorPages();
var app = builder.Build();
app.UseCors();
app.MapRazorPages();
await app.StartAsync();

// One cookie container, like a browser that has opened the page. The CORS policy allows every origin.
using var browser = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(app.Urls.First()) };
var page = await browser.GetStringAsync("/Cart");
var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
using var anotherSite = new HttpClient { BaseAddress = browser.BaseAddress };

var question = await PostAsync(browser, "/Cart");
var withToken = await PostAsync(browser, "/Cart", token);
var ownOrigin = await PostAsync(browser, "/Cart", origin: app.Urls.First());
var ignored = await PostAsync(browser, "/CartIgnored");
var foreignChecked = await PostAsync(anotherSite, "/Cart", origin: "https://other.test");
var foreignIgnored = await PostAsync(anotherSite, "/CartIgnored", origin: "https://other.test");

var controls = question == "400, runs 0" && token != "" && foreignChecked == "400, runs 0";
var observed = $"today {question}; with the token in the header {withToken}; with cookies, and a CORS policy for the page's origin {ownOrigin}; "
    + $"with [IgnoreAntiforgeryToken] {ignored}, and from another site {foreignIgnored} instead of {foreignChecked}";
var options = new Dictionary<string, bool>
{
    ["a"] = ownOrigin == "200, runs 1",
    ["b"] = question == "200, runs 1",
    ["c"] = ignored == "200, runs 1" && foreignIgnored == "400, runs 0",
    ["d"] = withToken == "200, runs 1",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL razor-pages-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS razor-pages-003: {observed}; only option {marked} matches");
return 0;

async Task<string> PostAsync(HttpClient client, string path, string? token = null, string? origin = null)
{
    var before = carts.Removed;
    using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}?handler=Remove&id=7");
    if (token is not null) request.Headers.Add("RequestVerificationToken", token);
    if (origin is not null) request.Headers.Add("Origin", origin);
    using var response = await client.SendAsync(request);
    return $"{(int)response.StatusCode}, runs {carts.Removed - before}";
}

public class CartStore
{
    public int Removed { get; private set; }

    public Task RemoveAsync(int id)
    {
        Removed++;
        return Task.CompletedTask;
    }
}

[IgnoreAntiforgeryToken]
public class CartIgnoredModel(CartStore carts) : CartModel(carts);

// --- snippet types ---
public class CartModel(CartStore carts) : PageModel
{
    public async Task<IActionResult> OnPostRemoveAsync(int id)
    {
        await carts.RemoveAsync(id);
        return new OkResult();
    }
}
