#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for razor-pages-001 (marked answer: a).
// Opens the question's page on Kestrel; Pages/Orders.cshtml prints the value of Status. It must be empty on a GET. b
// needs it to be empty on a POST with the value in the query string, d needs a GET with the name in the property's
// case to work, and c needs the page with SupportsGet, whose OnGet has no parameter either, to stay empty.

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

const string marked = "a";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<OrderStore>();
// The POST below only shows what gets bound, so it doesn't need the antiforgery token.
builder.Services.AddRazorPages(o => o.Conventions.ConfigureFilter(new IgnoreAntiforgeryTokenAttribute()));
var app = builder.Build();
app.MapRazorPages();
await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var question = await ReadAsync(HttpMethod.Get, "/Orders?status=paid");
var sameCase = await ReadAsync(HttpMethod.Get, "/Orders?Status=paid");
var posted = await ReadAsync(HttpMethod.Post, "/Orders?status=paid");
var supportsGet = await ReadAsync(HttpMethod.Get, "/OrdersSupportsGet?status=paid");

var controls = question == "[]";
var observed = $"Status is {question} on GET ?status=paid, {sameCase} on GET ?Status=paid, {posted} on POST ?status=paid without a form, "
    + $"and {supportsGet} on GET with SupportsGet = true";
var options = new Dictionary<string, bool>
{
    ["a"] = supportsGet == "[paid]" && posted == "[paid]",
    ["b"] = posted == "[]",
    ["c"] = supportsGet == "[]",
    ["d"] = sameCase == "[paid]",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL razor-pages-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS razor-pages-001: {observed}; only option {marked} matches");
return 0;

async Task<string> ReadAsync(HttpMethod method, string url)
{
    using var response = await http.SendAsync(new HttpRequestMessage(method, url));
    return (await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync()).Trim();
}

public record Order(int Id, string Status);

public class OrderStore
{
    private readonly List<Order> _orders = [new(1, "paid"), new(2, "open")];

    public List<Order> Find(string? status) => [.. _orders.Where(o => status is null || o.Status == status)];
}

// The question's page with the fix and, like it, no parameter for OnGet.
public class OrdersSupportsGetModel(OrderStore store) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    public List<Order> Orders { get; private set; } = [];

    public void OnGet() => Orders = store.Find(Status);
}

// --- snippet types ---
public class OrdersModel(OrderStore store) : PageModel
{
    [BindProperty]
    public string? Status { get; set; }

    public List<Order> Orders { get; private set; } = [];

    public void OnGet() => Orders = store.Find(Status);
}
