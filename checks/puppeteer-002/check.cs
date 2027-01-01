#:sdk Microsoft.NET.Sdk.Web
#:package PuppeteerSharp@26.3.0
#:property PublishAot=false

// Check for puppeteer-002 (marked answer: d). The first run downloads Chrome's headless shell.
// Runs the question's code on a page with three products of at least 100 and one below that. It must throw, because the
// browser knows no `minPrice`. Then each option's suspect runs without the variable: the NodeList with its filter (a), the
// comparison of a string with a number (b), and the length as an int (c). An option matches if its suspect fails there.
// Option d needs the browser to know no `minPrice`, and the same function to work once it gets the value as an argument.
// As a control, the value written into the script by string interpolation must work too.

using PuppeteerSharp;

const string marked = "d";

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
app.MapGet("/products", () => Results.Content("""
    <!doctype html><title>Products</title><ul>
    <li class="product" data-price="50">Pen</li><li class="product" data-price="100">Lamp</li>
    <li class="product" data-price="150">Chair</li><li class="product" data-price="1000">Desk</li></ul>
    """, "text/html"));
await app.StartAsync();
await using var browser = await LaunchAsync();
await using var page = await browser.NewPageAsync();
await page.GoToAsync($"{app.Urls.First()}/products");

var question = await TryAsync(async () => await QuestionAsync(page));
var filter = await TryAsync(async () => await page.EvaluateFunctionAsync<string>("() => [...document.querySelectorAll('.product')].filter(p => true).map(p => p.textContent).join()"));
var comparison = await TryAsync(async () => await page.EvaluateFunctionAsync<bool>("() => document.querySelectorAll('.product')[3].dataset.price >= 100"));
var length = await TryAsync(async () => await page.EvaluateFunctionAsync<int>("() => [...document.querySelectorAll('.product')].length"));
var typeInBrowser = await TryAsync(async () => await page.EvaluateFunctionAsync<string>("() => typeof minPrice"));
var argument = await TryAsync(async () => await page.EvaluateFunctionAsync<int>("""
    min => [...document.querySelectorAll(".product")]
        .filter(p => p.dataset.price >= min).length
    """, 100));
var interpolated = await TryAsync(async () => await page.EvaluateFunctionAsync<int>($$"""
    () => [...document.querySelectorAll(".product")]
        .filter(p => p.dataset.price >= {{100}}).length
    """));

var controls = question == "EvaluationFailedException: Evaluation failed: ReferenceError: minPrice is not defined" && interpolated == "3";
var matching = new Dictionary<string, bool>
{
    ["a"] = filter != "Pen,Lamp,Chair,Desk",
    ["b"] = comparison != "True",
    ["c"] = length != "4",
    ["d"] = typeInBrowser == "undefined" && argument == "3",
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's code: [{question}]; filter on all products: [{filter}]; '1000' >= 100: {comparison}; length: {length}; "
    + $"minPrice in the browser: {typeInBrowser}; with an argument: {argument}; with interpolation: {interpolated}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL puppeteer-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS puppeteer-002: {observed}; only option {marked} matches");
return 0;

static async Task<int> QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var minPrice = 100;
var count = await page.EvaluateFunctionAsync<int>("""
    () => [...document.querySelectorAll(".product")]
        .filter(p => p.dataset.price >= minPrice).length
    """);
// --- end snippet statements ---
#pragma warning restore format
    return count;
}

// The result as text, or the type of the exception with the first line of its message.
static async Task<string> TryAsync(Func<Task<object>> run)
{
    try
    {
        return $"{await run()}";
    }
    catch (PuppeteerException e)
    {
        return $"{e.GetType().Name}: {e.Message.Split('\n')[0].TrimEnd()}";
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
