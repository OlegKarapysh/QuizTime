#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Mvc.Testing@10.0.16
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for webapplicationfactory-003 (marked answer: d).
// This file is both the API, with the cart in a singleton, and the tests, which it runs the way xUnit runs one class:
// one factory, and one test after the other. The second test must fail as quoted, although nothing runs at the same
// time (a), and pass with another factory in the same process (b). c needs a client or a cookie that both tests
// share.

using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;
using Xunit.Sdk;

const string marked = "d";

// Started by the factory, this file is the Shop's API.
if (args.Length > 0)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    builder.Services.AddSingleton<CartStore>();
    var app = builder.Build();
    app.MapPost("/cart/items", (int productId, CartStore cart) => cart.Products.Add(productId));
    app.MapGet("/cart/count", (CartStore cart) => $"{cart.Products.Count}");
    app.Run();
    return 0;
}

// The factory looks for a solution file to find the app's content root. A file-based app has none, so say where it is.
Environment.SetEnvironmentVariable(
    $"ASPNETCORE_TEST_CONTENTROOT_{typeof(Program).Assembly.GetName().Name!.ToUpperInvariant()}", AppContext.BaseDirectory);

// As xUnit does for a class: one fixture, a new object of the class for each test, one test after the other.
await using var shared = new WebApplicationFactory<Program>();
var first = await RunAsync(() => new CartTests(shared).Adding_a_product_works());
var second = await RunAsync(() => new CartTests(shared).A_new_cart_is_empty());

await using var alone = new WebApplicationFactory<Program>();
var secondAlone = await RunAsync(() => new CartTests(alone).A_new_cart_is_empty());
var ownHost = await RunAsync(() => new CartTests(shared.WithWebHostBuilder(_ => { })).A_new_cart_is_empty());
var sameClient = ReferenceEquals(shared.CreateClient(), shared.CreateClient());
var cookies = (await shared.CreateClient().PostAsync("/cart/items?productId=8", null)).Headers.Contains("Set-Cookie");

var controls = first == "green" && secondAlone == "green" && ownHost == "green";
var observed = $"one after the other with one factory: {first}, then {second}; the second test with another factory {secondAlone}, "
    + $"with an app of its own {ownHost}; CreateClient returns the same client {sameClient}, the app sets cookies {cookies}";
var options = new Dictionary<string, bool>
{
    ["a"] = second == "green",
    ["b"] = secondAlone != "green",
    ["c"] = sameClient || cookies,
    ["d"] = second == "red: Expected 0, Actual 1" && !sameClient,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL webapplicationfactory-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS webapplicationfactory-003: {observed}; only option {marked} matches");
return 0;

static async Task<string> RunAsync(Func<Task> test)
{
    try
    {
        await test();
        return "green";
    }
    catch (EqualException exception)
    {
        var values = exception.Message.Split('\n').Where(line => line.Contains(':')).Select(line => line.Split(':')[^1].Trim(' ', '"', '\r')).ToArray();
        return $"red: Expected {values[^2]}, Actual {values[^1]}";
    }
}

class CartStore
{
    public List<int> Products { get; } = [];
}

// Only markers here: the check runs the tests itself instead of the xUnit runner.
class FactAttribute : Attribute;

interface IClassFixture<T>;

// --- snippet types ---
public class CartTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Adding_a_product_works()
    {
        var response = await factory.CreateClient().PostAsync("/cart/items?productId=7", null);
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_new_cart_is_empty() =>
        Assert.Equal("0", await factory.CreateClient().GetStringAsync("/cart/count"));
}
