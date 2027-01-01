#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for e2e-testing-001 (marked answer: a). Downloads Chromium's headless shell on the first run.
// This file is both the Shop, which keeps one cart per customer, and the two tests, which run in a real browser. One
// test is the question's code, the other does the same with product 8. One after the other, both must pass. To make
// them overlap in every run, the Shop holds a request until both tests have sent it: first the one that adds the
// product, then the one for the cart page. Then both must fail with two products. Each option's change runs with the
// same overlap, and an option matches if both tests pass. Option d runs a second time with a cart page that updates
// itself, because there a longer wait could make a difference.

using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

const string marked = "a";
const string anna = "anna@shop.example";

// Playwright keeps its browsers in a cache for all projects, and this does nothing when the right one is there.
if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0) throw new InvalidOperationException("Chromium wasn't installed.");
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
SetDefaultExpectTimeout(8_000);

Task<Result> OtherAsync(Shop shop) => TestAsync(shop, page => StepsAsync(page, anna, 8));

Result[] sequential, parallel;
await using (var shop = await Shop.StartAsync(testsAtOnce: 1))
{
    sequential = [await TestAsync(shop, QuestionAsync), await OtherAsync(shop)];
}

await using (var shop = await Shop.StartAsync(testsAtOnce: 2))
{
    parallel = await Task.WhenAll(TestAsync(shop, QuestionAsync), OtherAsync(shop));
}

var changes = new Dictionary<string, Func<Shop, int, Task<Result>>>
{
    ["a"] = (shop, product) => TestAsync(shop, page => StepsAsync(page, $"customer-{product}@shop.example", product)),
    ["b"] = (shop, product) => TestAsync(shop, page => StepsAsync(page, anna, product), ownBrowser: true),
    ["c"] = (shop, product) => TestAsync(shop, page => StepsAsync(page, anna, product, emptyFirst: true)),
    ["d"] = (shop, product) => TestAsync(shop, page => StepsAsync(page, anna, product, timeout: 20_000)),
};
var runs = await Task.WhenAll(changes.Keys.Append("d on a live page").Select(async run =>
{
    var change = changes[run[..1]];
    await using var shop = await Shop.StartAsync(testsAtOnce: 2, livePage: run.EndsWith("live page"));
    return (Name: run, Tests: await Task.WhenAll(change(shop, 7), change(shop, 8)));
}));

var controls = sequential.All(test => test is { Passed: true, Products: 1 }) && parallel.All(test => test is { Passed: false, Products: 2 });
var matching = runs.Where(run => controls && run.Tests.All(test => test.Passed)).Select(run => run.Name[..1]).Distinct().ToArray();
var observed = $"one after the other: {Show(sequential)}; in parallel: {Show(parallel)}; " + string.Join("; ", runs.Select(run => $"{run.Name}: {Show(run.Tests)}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL e2e-testing-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS e2e-testing-001: {observed}; only option {marked} matches");
return 0;

static string Show(Result[] tests) => string.Join(" and ", tests.Select(test => $"{(test.Passed ? "passed" : "failed")} with {test.Products} in the cart"));

// Runs a test in a browser context of its own, and empties the cart after it.
async Task<Result> TestAsync(Shop shop, Func<IPage, Task> test, bool ownBrowser = false)
{
    var testBrowser = ownBrowser ? await playwright.Chromium.LaunchAsync() : browser;
    await using var context = await testBrowser.NewContextAsync(new() { BaseURL = shop.Url });
    var page = await context.NewPageAsync();
    var passed = true;
    try
    {
        await test(page);
    }
    catch (PlaywrightException exception) when (exception.Message.Contains("ToHaveCount"))
    {
        passed = false;
    }

    var products = await page.GetByRole(AriaRole.Listitem).CountAsync();
    await EmptyCartAsync(page);
    if (ownBrowser) await testBrowser.CloseAsync();
    return new Result(passed, products);
}

// The steps of the question's test, with the options' changes.
async Task StepsAsync(IPage page, string customer, int product, bool emptyFirst = false, int timeout = 8_000)
{
    await SignInAsync(page, customer);
    if (emptyFirst) await EmptyCartAsync(page);
    await page.GotoAsync($"/products/{product}");
    await page.GetByRole(AriaRole.Button, new() { Name = "Add to cart" }).ClickAsync();
    await Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1, new() { Timeout = timeout });
}

static async Task SignInAsync(IPage page, string email)
{
    await page.GotoAsync("/login");
    await page.GetByLabel("Email").FillAsync(email);
    await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
    await page.GetByText($"Signed in as {email}").WaitForAsync();
}

static async Task EmptyCartAsync(IPage page) => await page.APIRequest.PostAsync("/cart/empty");

async Task QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await SignInAsync(page, "anna@shop.example");
await page.GotoAsync("/products/7");
await page.GetByRole(AriaRole.Button, new() { Name = "Add to cart" }).ClickAsync();
// The Shop then opens the cart page, which has one list item per product.
await Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
// --- end snippet statements ---
#pragma warning restore format
}

record Result(bool Passed, int Products);

/// <summary>The web app under test. It keeps the carts by customer, and a cookie says who the customer is.</summary>
sealed class Shop : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<int>> _carts = [];
    private Dictionary<string, int[]> _shown = [];

    private Shop(int testsAtOnce, bool livePage)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();

        var adding = new MeetingPoint(testsAtOnce);
        // All tests get the cart as it is when the last of them asks for it, so a cart that is emptied later changes nothing.
        var opening = new MeetingPoint(testsAtOnce, () =>
        {
            lock (_lock) _shown = _carts.ToDictionary(cart => cart.Key, cart => cart.Value.ToArray());
        });

        _app.MapGet("/login", () => Html("<form method='post'><label>Email <input name='email'></label><button>Sign in</button></form>"));
        _app.MapPost("/login", async (HttpContext context) =>
        {
            var email = (await context.Request.ReadFormAsync())["email"].ToString();
            context.Response.Cookies.Append("customer", email);
            return Html($"<p>Signed in as {email}</p>");
        });
        _app.MapGet("/products/{id:int}", (int id) => Html($"<form method='post' action='/cart/{id}'><button>Add to cart</button></form>"));
        _app.MapPost("/cart/{id:int}", async (int id, HttpContext context) =>
        {
            await adding.ArriveAsync();
            lock (_lock)
            {
                var customer = Customer(context);
                if (!_carts.TryGetValue(customer, out var cart)) _carts[customer] = cart = [];
                cart.Add(id);
            }

            return Results.Redirect("/cart");
        });
        _app.MapGet("/cart", async (HttpContext context) =>
        {
            await opening.ArriveAsync();
            return Html($"<ul>{Items(_shown[Customer(context)])}</ul>" + (livePage ? Refresh : ""));
        });
        _app.MapGet("/cart/items", (HttpContext context) =>
        {
            lock (_lock) return Items(_carts.GetValueOrDefault(Customer(context), []));
        });
        _app.MapPost("/cart/empty", (HttpContext context) =>
        {
            lock (_lock) _carts.Remove(Customer(context));
        });
    }

    public string Url => _app.Urls.Single();

    public static async Task<Shop> StartAsync(int testsAtOnce, bool livePage = false)
    {
        var shop = new Shop(testsAtOnce, livePage);
        await shop._app.StartAsync();
        return shop;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private const string Refresh = """
        <script>
          setInterval(async () => {
            const items = await fetch("/cart/items");
            document.querySelector("ul").innerHTML = await items.text();
          }, 100);
        </script>
        """;

    private static string Items(IEnumerable<int> products) => string.Concat(products.Select(id => $"<li>Product {id}</li>"));

    private static IResult Html(string body) => Results.Content($"<!DOCTYPE html><title>Shop</title>{body}", "text/html");

    private static string Customer(HttpContext context) => context.Request.Cookies["customer"]!;
}

/// <summary>Holds each caller until the given number of callers has arrived.</summary>
sealed class MeetingPoint(int callers, Action? whenAllArrived = null)
{
    private readonly Lock _lock = new();
    private TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;

    public Task ArriveAsync()
    {
        lock (_lock)
        {
            var all = _all;
            if (++_arrived < callers) return all.Task;
            whenAllArrived?.Invoke();
            (_all, _arrived) = (new(TaskCreationOptions.RunContinuationsAsynchronously), 0);
            all.SetResult();
            return all.Task;
        }
    }
}
