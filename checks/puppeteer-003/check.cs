#:sdk Microsoft.NET.Sdk.Web
#:package PuppeteerSharp@26.3.0
#:property PublishAot=false

// Check for puppeteer-003 (marked answer: c). The first run downloads Chrome's headless shell.
// Runs the question's code on a page with the question's input element. The record must come back with two nulls. Option a
// needs a plain object with the names `id` and `value` to leave the record empty too. Option b needs the element to have no
// id or value just before the question's code. Option c needs the element's JSON to be empty. Option d needs the method to
// return a handle. As controls, a property that the element has of its own must be in the JSON, `id` and `value` must not
// be such properties, a plain object with the names `Id` and `Value` must leave the record empty, and a handle from each
// of the two methods in the explanation must give the value when it's passed as an argument.

using System.Text.Json;
using PuppeteerSharp;

const string marked = "c";

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
app.MapGet("/order", () => Results.Content("""<!doctype html><title>Order</title><input id="email" value="a@shop.example">""", "text/html"));
await app.StartAsync();
await using var browser = await LaunchAsync();
await using var page = await browser.NewPageAsync();
await page.GoToAsync($"{app.Urls.First()}/order");

var before = await page.EvaluateFunctionAsync<string>("() => { const e = document.querySelector('#email'); return `${e.id} ${e.value}`; }");
var question = await QuestionAsync(page);
var json = await page.EvaluateFunctionAsync<JsonElement>("() => document.querySelector('#email')");
var plainObject = await page.EvaluateFunctionAsync<Field>("() => { const e = document.querySelector('#email'); return { id: e.id, value: e.value }; }");
var pascalCase = await page.EvaluateFunctionAsync<Field>("() => { const e = document.querySelector('#email'); return { Id: e.id, Value: e.value }; }");
var result = await page.EvaluateFunctionAsync<object>("() => document.querySelector('#email')");

await using var handle = await page.EvaluateFunctionHandleAsync("() => document.querySelector('#email')");
await using var element = await page.QuerySelectorAsync("#email");
var fromHandles = $"{await page.EvaluateFunctionAsync<string>("e => e.value", handle)} {await page.EvaluateFunctionAsync<string>("e => e.value", element)}";
var own = await page.EvaluateFunctionAsync<string>("() => { const e = document.querySelector('#email'); return `${Object.hasOwn(e, 'id')} ${Object.hasOwn(e, 'value')}`; }");
var withOwnProperty = await page.EvaluateFunctionAsync<JsonElement>("() => { const e = document.querySelector('#email'); e.note = 'mine'; return e; }");

var controls = question is { Id: null, Value: null } && pascalCase is { Id: null, Value: null } && fromHandles == "a@shop.example a@shop.example" && own == "false false" && withOwnProperty.GetRawText() == """{"note":"mine"}""";
var matching = new Dictionary<string, bool>
{
    ["a"] = plainObject is not { Id: "email", Value: "a@shop.example" },
    ["b"] = before != "email a@shop.example",
    ["c"] = json.GetRawText() == "{}",
    ["d"] = result is IJSHandle,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's code: {question}; the element before it: [{before}]; the element as JSON: {json.GetRawText()}; with a property of its own: {withOwnProperty.GetRawText()}; "
    + $"id and value are its own properties: {own}; a plain object: {plainObject}, with names in PascalCase: {pascalCase}; the result is a {result.GetType().Name}; from handles: {fromHandles}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL puppeteer-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS puppeteer-003: {observed}; only option {marked} matches");
return 0;

static async Task<Field?> QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var field = await page.EvaluateFunctionAsync<Field>(
    "() => document.querySelector('#email')");
// --- end snippet statements ---
#pragma warning restore format
    return field;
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

// --- snippet types ---
record Field(string Id, string Value);
