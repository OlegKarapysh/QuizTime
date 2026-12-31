#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for playwright-003 (marked answer: a). Downloads Playwright's headless Chromium if it isn't in its cache yet.
// Runs the question's code on a page that notes what its click handler saw, without a handler for the Dialog event and
// with one that accepts. Without it, the click must succeed, the assertion must fail and the server must get no request.
// Option a needs confirm() to return false, b needs it not to return, c needs an error in the page or no dialog in
// headless Chromium, and d needs a click that the browser doesn't trust. With the accepting handler, the order must be
// deleted, and with a handler that only listens, the click must not finish.

using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

const string marked = "a";

if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0)
    throw new InvalidOperationException("Playwright couldn't install its headless Chromium.");

var requests = 0;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
app.MapGet("/", () => Results.Content("""
    <ul><li>Order 17 <button>Delete</button></li></ul>
    <script>
      const notes = { trusted: null, confirmed: null };
      document.querySelector('button').onclick = async event => {
        notes.trusted = event.isTrusted;
        notes.confirmed = confirm('Delete order 17?');
        if (notes.confirmed) {
          await fetch('/orders/17', { method: 'DELETE' });
          document.querySelector('li').remove();
        }
      };
    </script>
    """, "text/html"));
app.MapDelete("/orders/17", () => { requests++; });
await app.StartAsync();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();

var question = await RunAsync(await OpenAsync());

var dialogs = new List<string>();
var acceptingPage = await OpenAsync();
acceptingPage.Page.Dialog += async (_, dialog) =>
{
    dialogs.Add($"{dialog.Type}: {dialog.Message}");
    await dialog.AcceptAsync();
};
var accepting = await RunAsync(acceptingPage);

var listeningPage = await OpenAsync();
listeningPage.Page.Dialog += (_, dialog) => dialogs.Add($"{dialog.Type}: {dialog.Message}");
var stuck = await Record(() => listeningPage.Page.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync(new() { Timeout = 2000 }));
await app.StopAsync();

var controls = question is { Error: PlaywrightException, Requests: 0 } && question.Error.Message.Contains("ToBeHiddenAsync")
    && accepting is { Error: null, Requests: 1, Confirmed: true } && stuck is TimeoutException;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.Confirmed == false,
    ["b"] = question.Confirmed is null && question.PageErrors == 0,
    ["c"] = question.PageErrors > 0 || dialogs is not ["confirm: Delete order 17?", "confirm: Delete order 17?"],
    ["d"] = question.Trusted != true || accepting.Trusted != true,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"without a handler: {Describe(question)}; with a handler that accepts: {Describe(accepting)}; "
    + $"dialogs seen by the handlers: {dialogs.Count}; with a handler that only listens, the click: {stuck?.GetType().Name ?? "succeeds"}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL playwright-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS playwright-003: {observed}; only option {marked} matches");
return 0;

async Task QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await page.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
await Expect(page.GetByText("Order 17")).ToBeHiddenAsync();
// --- end snippet statements ---
#pragma warning restore format
}

async Task<(IPage Page, List<string> Errors)> OpenAsync()
{
    var page = await browser.NewPageAsync();
    var errors = new List<string>();
    page.PageError += (_, error) => errors.Add(error);
    await page.GotoAsync(app.Urls.First());
    return (page, errors);
}

async Task<(Exception? Error, bool? Trusted, bool? Confirmed, int PageErrors, int Requests)> RunAsync((IPage Page, List<string> Errors) opened)
{
    requests = 0;
    var error = await Record(() => QuestionAsync(opened.Page));
    var trusted = await opened.Page.EvaluateAsync<bool?>("notes.trusted");
    var confirmed = await opened.Page.EvaluateAsync<bool?>("notes.confirmed");
    return (error, trusted, confirmed, opened.Errors.Count, requests);
}

static async Task<Exception?> Record(Func<Task> action)
{
    try
    {
        await action();
        return null;
    }
    catch (Exception e)
    {
        return e;
    }
}

static string Describe((Exception? Error, bool? Trusted, bool? Confirmed, int PageErrors, int Requests) run) =>
    $"trusted click {run.Trusted}, confirm() returned {run.Confirmed?.ToString() ?? "nothing"}, {run.PageErrors} page errors, "
    + $"{run.Requests} requests, {(run.Error is null ? "no error" : run.Error.Message.Split('\n')[0].Trim())}";
