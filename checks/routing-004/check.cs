#:sdk Microsoft.NET.Sdk.Web

// Check for routing-004 (marked answer: c).
// Runs the question's pipeline unchanged on Kestrel (Production, a loopback port), sends GET /basket, and passes only
// if exactly one option matches the status and body and it is the marked one.
// Two controls back the explanation: the same rewrite with UseRouting after it returns "cart", and without the /{page}
// route the rewritten request gets a 404 instead of reaching /cart.

var options = new Dictionary<string, string>
{
    ["a"] = "200 cart",
    ["b"] = "200 page cart",
    ["c"] = "200 page basket",
    ["d"] = "404 ",
};
const string marked = "c";

var app = CreateApp();

// --- snippet statements ---
app.Use(async (context, next) =>
{
    // Old links still use the old name
    if (context.Request.Path == "/basket")
        context.Request.Path = "/cart";

    await next(context);
});

app.MapGet("/cart", () => "cart");
app.MapGet("/{page}", (string page) => $"page {page}");
// --- end snippet statements ---

var observed = await GetBasketAsync(app);

var routedAfter = CreateApp();
AddRewrite(routedAfter);
routedAfter.UseRouting();
routedAfter.MapGet("/cart", () => "cart");
routedAfter.MapGet("/{page}", (string page) => $"page {page}");
var withUseRouting = await GetBasketAsync(routedAfter);

var cartOnly = CreateApp();
AddRewrite(cartOnly);
cartOnly.MapGet("/cart", () => "cart");
var withoutPage = await GetBasketAsync(cartOnly);

var matching = options.Where(o => o.Value == observed).Select(o => o.Key).ToArray();
var controls = $"UseRouting after the rewrite: \"{withUseRouting}\"; without /{{page}}: \"{withoutPage}\"";
if (matching is not [marked] || withUseRouting != "200 cart" || withoutPage != "404 ")
{
    Console.Error.WriteLine($"FAIL routing-004: got \"{observed}\"; {controls}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS routing-004: got \"{observed}\", only option {marked} matches; {controls}");
return 0;

static WebApplication CreateApp()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    return builder.Build();
}

static void AddRewrite(WebApplication app) => app.Use(async (context, next) =>
{
    if (context.Request.Path == "/basket")
        context.Request.Path = "/cart";

    await next(context);
});

static async Task<string> GetBasketAsync(WebApplication app)
{
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    using var response = await client.GetAsync("/basket");
    var result = $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";
    await app.StopAsync();
    return result;
}
