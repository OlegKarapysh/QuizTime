#:sdk Microsoft.NET.Sdk.Web
#:package PuppeteerSharp@26.3.0
#:property PublishAot=false

// Check for puppeteer-004 (marked answer: b). The first run downloads Chrome's headless shell.
// Serves an order page with three live boxes. The server answers the first request of a box at once and keeps the next one
// open. The question's code must fail with a NavigationException while three requests are open. An option fixes the test if
// it returns the element with the status. All options have the same time to succeed, except c, which has four times as much.
// As controls for the explanation, Networkidle2 must work with two boxes, Networkidle0 must fail with a fetch every
// 300 ms, and QuerySelectorAsync right after Load must return null while the first answer is still on its way.

using PuppeteerSharp;

const string marked = "b";
const string found = "status: paid";
const int timeout = 5_000;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
var openRequests = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
var lateAnswer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
app.MapGet("/orders/42", (string run, int boxes = 3) => Results.Content($$"""
    <!doctype html><title>Order</title>
    <script>
      addEventListener('load', () => {
        for (const box of ['status', 'delivery', 'messages'].slice(0, {{boxes}})) show(box);
      });
      async function show(box) {
        for (let news = 0; ; news++) {
          const response = await fetch(`/news/${box}/${news}?run={{run}}`);
          const element = document.getElementById(box) ?? document.body.appendChild(document.createElement('p'));
          element.id = box;
          element.textContent = await response.text();
        }
      }
    </script>
    """, "text/html"));
app.MapGet("/news/{box}/{news:int}", async (string box, int news, string run, CancellationToken closed) =>
{
    if (news == 0)
    {
        if (run == "late") await lateAnswer.Task;
        return "paid";
    }

    openRequests.AddOrUpdate(run, 1, (_, open) => open + 1);
    await Task.Delay(Timeout.Infinite, closed);
    return "";
});
app.MapGet("/polling", () => Results.Content("<!doctype html><title>Order</title><script>addEventListener('load', () => setInterval(() => fetch('/quick'), 300));</script>", "text/html"));
app.MapGet("/quick", () => "nothing new");
await app.StartAsync();
var shop = app.Urls.First();
await using var browser = await LaunchAsync();

var runs = new Dictionary<string, Func<IPage, Task<IElementHandle?>>>
{
    ["question"] = async page => await QuestionAsync(new OrderPage(page, "question")),
    ["a"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=a", WaitUntilNavigation.Networkidle2);
        return await page.QuerySelectorAsync("#status");
    },
    ["b"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=b", WaitUntilNavigation.Load);
        return await page.WaitForSelectorAsync("#status");
    },
    ["c"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=c", new NavigationOptions { WaitUntil = [WaitUntilNavigation.Networkidle0], Timeout = 4 * timeout });
        return await page.QuerySelectorAsync("#status");
    },
    ["d"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=d", WaitUntilNavigation.Load);
        await page.WaitForNetworkIdleAsync();
        return await page.QuerySelectorAsync("#status");
    },
    ["two boxes, Networkidle2"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=two&boxes=2", WaitUntilNavigation.Networkidle2);
        return await page.QuerySelectorAsync("#status");
    },
    ["fetch every 300 ms, Networkidle0"] = async page =>
    {
        await page.GoToAsync($"{shop}/polling", WaitUntilNavigation.Networkidle0);
        return null;
    },
    ["QuerySelectorAsync after Load"] = async page =>
    {
        await page.GoToAsync($"{shop}/orders/42?run=late", WaitUntilNavigation.Load);
        var status = await page.QuerySelectorAsync("#status");
        lateAnswer.SetResult();
        return status;
    },
};
var results = (await Task.WhenAll(runs.Select(async run => (run.Key, Result: await RunAsync(run.Value))))).ToDictionary(r => r.Key, r => r.Result);

var controls = results["question"] == "NavigationException" && openRequests.GetValueOrDefault("question") == 3 && results["two boxes, Networkidle2"] == found
    && results["fetch every 300 ms, Networkidle0"] == "NavigationException" && results["QuerySelectorAsync after Load"] == "null";
var matching = new[] { "a", "b", "c", "d" }.Where(o => controls && results[o] == found).ToArray();
var observed = $"{string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"))}; open requests of the question's page: {openRequests.GetValueOrDefault("question")}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL puppeteer-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS puppeteer-004: {observed}; only option {marked} matches");
return 0;

async Task<IElementHandle?> QuestionAsync(OrderPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await page.GoToAsync($"{shop}/orders/42", WaitUntilNavigation.Networkidle0);
var status = await page.QuerySelectorAsync("#status");
// --- end snippet statements ---
#pragma warning restore format
    return status;
}

async Task<string> RunAsync(Func<IPage, Task<IElementHandle?>> test)
{
    // Chrome opens at most six connections to a server for all pages of a browser context, so each run gets its own context.
    await using var context = await browser.CreateBrowserContextAsync();
    await using var page = await context.NewPageAsync();
    page.DefaultTimeout = timeout;
    page.DefaultNavigationTimeout = timeout;
    try
    {
        return await test(page) is { } status ? $"status: {await status.EvaluateFunctionAsync<string>("e => e.textContent")}" : "null";
    }
    catch (Exception e) when (e is TimeoutException or NavigationException { InnerException: TimeoutException })
    {
        return e.GetType().Name;
    }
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

/// <summary>Adds the name of the run to the address of the question, so that the server can count its open requests.</summary>
sealed class OrderPage(IPage page, string run)
{
    public Task<IResponse> GoToAsync(string url, WaitUntilNavigation waitUntil) => page.GoToAsync($"{url}?run={run}", waitUntil);

    public Task<IElementHandle?> QuerySelectorAsync(string selector) => page.QuerySelectorAsync(selector)!;
}
