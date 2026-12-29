#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for http-002 (marked answer: c).
// The question shows no code. The check runs a product API on Kestrel that evaluates If-Match and If-None-Match as RFC
// 9110 sections 13.1.1 and 13.1.2 say, and plays the story once per option: Ben loads the page, Ann saves 12, Ben saves
// 9 the way the option describes. An option matches if Ben's save is refused with a 412 and Ann's price stays. Without
// any change, Ben's save must overwrite Ann's price, as in the question.

using System.Net.Http.Json;
using Microsoft.Net.Http.Headers;

const string marked = "c";

var product = new Product("Tea", 10);
var version = 1;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
app.MapGet("/products/3", (HttpResponse response) =>
{
    response.Headers.ETag = Tag().ToString();
    return product;
});
app.MapPut("/products/3", (Product input, HttpRequest request) => Save(request, () => product = input));
app.MapPatch("/products/3", (PriceChange input, HttpRequest request) => Save(request, () => product = product with { Price = input.Price }));

await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var unchanged = await PlayAsync(tag => PutAsync(null, null));
var results = new Dictionary<string, string>
{
    ["a"] = await PlayAsync(async tag => await PutAsync("If-Match", await LoadAsync())),
    ["b"] = await PlayAsync(tag => PutAsync("If-None-Match", tag)),
    ["c"] = await PlayAsync(tag => PutAsync("If-Match", tag)),
    ["d"] = await PlayAsync(tag => client.PatchAsJsonAsync("/products/3", new PriceChange(9))),
};
await app.StopAsync();

var observed = $"without a change [{unchanged}], " + string.Join(", ", results.Select(r => $"{r.Key} [{r.Value}]"));
var matching = results.Where(r => unchanged == "204, price 9" && r.Value == "412, price 12").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL http-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS http-002: {observed}; only option {marked} matches");
return 0;

EntityTagHeaderValue Tag() => new($"\"{version}\"");

IResult Save(HttpRequest request, Action save)
{
    var headers = request.GetTypedHeaders();
    var matches = headers.IfMatch.Count == 0 || headers.IfMatch.Any(tag => tag.Compare(Tag(), useStrongComparison: true));
    var differs = !headers.IfNoneMatch.Any(tag => tag.Compare(Tag(), useStrongComparison: false));
    if (!matches || !differs) return Results.StatusCode(StatusCodes.Status412PreconditionFailed);

    save();
    version++;
    return Results.NoContent();
}

async Task<string> PlayAsync(Func<string, Task<HttpResponseMessage>> benSaves)
{
    product = new Product("Tea", 10);
    version++;
    var tagOfThePage = await LoadAsync();
    using var ann = await client.PutAsJsonAsync("/products/3", new Product("Tea", 12));
    ann.EnsureSuccessStatusCode();
    using var ben = await benSaves(tagOfThePage);
    return $"{(int)ben.StatusCode}, price {product.Price}";
}

async Task<string> LoadAsync()
{
    using var response = await client.GetAsync("/products/3");
    return response.EnsureSuccessStatusCode().Headers.ETag!.ToString();
}

async Task<HttpResponseMessage> PutAsync(string? header, string? tag)
{
    using var request = new HttpRequestMessage(HttpMethod.Put, "/products/3") { Content = JsonContent.Create(new Product("Tea", 9)) };
    if (header is not null) request.Headers.Add(header, tag);
    return await client.SendAsync(request);
}

record Product(string Name, decimal Price);

record PriceChange(decimal Price);
