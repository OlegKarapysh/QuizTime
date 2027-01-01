#:sdk Microsoft.NET.Sdk.Web
#:package PuppeteerSharp@26.3.0
#:property PublishAot=false

// Check for puppeteer-001 (marked answer: a). The first run downloads Chrome's headless shell.
// Runs the question's code and each option twice against a small shop. In the late run, the click returns only when the
// checkout page has loaded, as for a test process that gets no processor time after the click. In the early run, the
// server holds the checkout page back until the test waits. The question's code must fail in the late run only, on the
// complete checkout page. An option fixes the test if it reads the title in both runs. All options have the same time to
// succeed, except b, which has four times as much. As a control, a wait for an element of the checkout page works too.

using PuppeteerSharp;

const string marked = "a";
const string timedOut = "TimeoutException";
const int timeout = 5_000;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
var checkouts = new System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource>();
app.MapGet("/cart/{test}", (string test) => Results.Content($"<!doctype html><title>Cart</title><a id=checkout href=/checkout/{test}>Checkout</a>", "text/html"));
app.MapGet("/checkout/{test}", async (string test) =>
{
    await checkouts[test].Task;
    return Results.Content("<!doctype html><title>Checkout</title><h1>Checkout</h1>", "text/html");
});
await app.StartAsync();
await using var browser = await LaunchAsync();

var runs = new Dictionary<string, Func<TestPage, Task<string>>>
{
    ["question"] = QuestionAsync,
    ["a"] = async page =>
    {
        var navigation = page.WaitForNavigationAsync();
        await page.ClickAsync("#checkout");
        await navigation;
        return await page.GetTitleAsync();
    },
    ["b"] = async page =>
    {
        await page.ClickAsync("#checkout");
        await page.WaitForNavigationAsync(new NavigationOptions { Timeout = 4 * timeout });
        return await page.GetTitleAsync();
    },
    ["c"] = async page =>
    {
        await page.ClickAsync("#checkout");
        await page.WaitForNavigationAsync(new NavigationOptions { WaitUntil = [WaitUntilNavigation.Networkidle0] });
        return await page.GetTitleAsync();
    },
    ["d"] = async page =>
    {
        await page.ClickAsync("#checkout");
        await Task.Delay(500);
        await page.WaitForNavigationAsync();
        return await page.GetTitleAsync();
    },
    ["selector"] = async page =>
    {
        await page.ClickAsync("#checkout");
        await page.WaitForSelectorAsync("h1");
        return await page.GetTitleAsync();
    },
};
var results = (await Task.WhenAll(runs.Select(async run => (run.Key, Late: await RunAsync(run.Key, run.Value, late: true), Early: await RunAsync(run.Key, run.Value, late: false)))))
    .ToDictionary(r => r.Key, r => (r.Late, r.Early));

var controls = results["question"] == ((timedOut, "Checkout"), ("Checkout", "Checkout")) && results["selector"] == (("Checkout", "Checkout"), ("Checkout", "Checkout"));
var matching = new[] { "a", "b", "c", "d" }.Where(o => controls && results[o].Late.Result == "Checkout" && results[o].Early.Result == "Checkout").ToArray();
var observed = string.Join("; ", results.Select(r => $"{r.Key}: late {r.Value.Late.Result} (page {r.Value.Late.Page}), early {r.Value.Early.Result}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL puppeteer-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS puppeteer-001: {observed}; only option {marked} matches");
return 0;

async Task<string> QuestionAsync(TestPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await page.ClickAsync("#checkout");
await page.WaitForNavigationAsync();
var title = await page.GetTitleAsync();
// --- end snippet statements ---
#pragma warning restore format
    return title;
}

// Returns the title that the test read, or its exception, and the title of the page that was open at the end.
async Task<(string Result, string Page)> RunAsync(string name, Func<TestPage, Task<string>> test, bool late)
{
    var id = $"{name}-{(late ? "late" : "early")}";
    checkouts[id] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var page = await browser.NewPageAsync();
    await page.GoToAsync($"{app.Urls.First()}/cart/{id}");
    page.DefaultTimeout = timeout;
    page.DefaultNavigationTimeout = timeout;
    string result;
    try
    {
        result = await test(new TestPage(page, late, checkouts[id]));
    }
    catch (TimeoutException e) when (e.Message.StartsWith("Navigation timeout of "))
    {
        result = timedOut;
    }

    return (result, await page.GetTitleAsync());
}

// Downloads the build of the headless shell that this version of PuppeteerSharp is made for, once for all puppeteer-* checks.
static async Task<IBrowser> LaunchAsync()
{
    var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
    var fetcher = new BrowserFetcher(new BrowserFetcherOptions
    {
        Browser = SupportedBrowser.ChromeHeadlessShell,
        Path = Path.Combine(folder, "quiztime-browsers"),
        Retry = 3,
    });
    var shell = await fetcher.DownloadAsync();
    // Ubuntu doesn't let a downloaded browser set up its sandbox. The pages here are the check's own, so it can do without.
    return await Puppeteer.LaunchAsync(new LaunchOptions { ExecutablePath = shell.GetExecutablePath(), Args = OperatingSystem.IsLinux() ? ["--no-sandbox"] : [] });
}

/// <summary>Passes the calls of a test on to the page, and decides whether the checkout page comes before the test waits for it.</summary>
sealed class TestPage(IPage page, bool late, TaskCompletionSource checkout)
{
    public async Task ClickAsync(string selector)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Load += (_, _) => loaded.TrySetResult();
        await page.ClickAsync(selector);
        if (!late) return;
        checkout.TrySetResult();
        await loaded.Task;
    }

    public Task WaitForNavigationAsync(NavigationOptions? options = null)
    {
        var navigation = page.WaitForNavigationAsync(options);
        checkout.TrySetResult();
        return navigation;
    }

    public Task WaitForSelectorAsync(string selector)
    {
        var element = page.WaitForSelectorAsync(selector);
        checkout.TrySetResult();
        return element;
    }

    public Task<string> GetTitleAsync() => page.GetTitleAsync();
}
