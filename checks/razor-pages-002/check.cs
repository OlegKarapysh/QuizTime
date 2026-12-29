#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for razor-pages-002 (marked answer: d).
// Opens the question's page on Kestrel, then sends its form without a name; Pages/Create.cshtml prints the categories
// and the number of errors. The list must be there on the GET and empty after the POST. c needs the list to come back
// with [BindProperty], b a redirect, and a a list that OnPost has loaded itself to be empty too.

using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

const string marked = "d";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton<Catalog>();
// The antiforgery token isn't part of the question.
builder.Services.AddRazorPages(o => o.Conventions.ConfigureFilter(new IgnoreAntiforgeryTokenAttribute()));
var app = builder.Build();
app.MapRazorPages();
await app.StartAsync();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

var shown = await ReadAsync(await http.GetAsync("/Create"));
var refused = await ReadAsync(await PostAsync("/Create"));
var bound = await ReadAsync(await PostAsync("/CreateBound"));
var loaded = await ReadAsync(await PostAsync("/CreateLoaded"));

var controls = shown == (HttpStatusCode.OK, "categories [Desks, Lamps] errors 0") && refused.Body == "categories [] errors 1";
var observed = $"GET gives {shown}, POST without a name {refused}; with [BindProperty] on Categories {bound}; loaded in OnPost {loaded}";
var options = new Dictionary<string, bool>
{
    ["a"] = !loaded.Body.Contains("Desks"),
    ["b"] = refused.Status == HttpStatusCode.Redirect,
    ["c"] = bound.Body.Contains("Desks"),
    ["d"] = refused.Status == HttpStatusCode.OK && loaded.Body == "categories [Desks, Lamps] errors 1",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL razor-pages-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS razor-pages-002: {observed}; only option {marked} matches");
return 0;

// Sends the form as a browser would: the name is empty, and nothing is sent for the list.
Task<HttpResponseMessage> PostAsync(string url) => http.PostAsync(url, new FormUrlEncodedContent([new("Name", "")]));

static async Task<(HttpStatusCode Status, string Body)> ReadAsync(HttpResponseMessage response) =>
    (response.StatusCode, (await response.Content.ReadAsStringAsync()).Trim());

public class Catalog
{
    public List<string> GetCategories() => ["Desks", "Lamps"];

    public void Add(string name)
    {
    }
}

public class CreateBoundModel(Catalog catalog) : PageModel
{
    [BindProperty, Required]
    public string? Name { get; set; }

    [BindProperty]
    public List<string> Categories { get; set; } = [];

    public void OnGet() => Categories = catalog.GetCategories();

    public IActionResult OnPost() => Page();
}

public class CreateLoadedModel(Catalog catalog) : PageModel
{
    [BindProperty, Required]
    public string? Name { get; set; }

    public List<string> Categories { get; private set; } = [];

    public IActionResult OnPost()
    {
        Categories = catalog.GetCategories();
        return Page();
    }
}

// --- snippet types ---
public class CreateModel(Catalog catalog) : PageModel
{
    [BindProperty, Required]
    public string? Name { get; set; }

    public List<string> Categories { get; private set; } = [];

    public void OnGet() => Categories = catalog.GetCategories();

    public IActionResult OnPost()
    {
        if (!ModelState.IsValid) return Page();

        catalog.Add(Name!);
        return RedirectToPage("/Products");
    }
}
