#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for playwright-002 (marked answer: b). Downloads Playwright's headless Chromium if it isn't in its cache yet.
// The server holds back the answer to the payment until the test has ended, or until two seconds after the request, the
// longest time in the question. So a test that reads the text once must end first and see Open. The question's code must
// fail that way, and an option matches when its test passes. A page whose status never changes must fail option b too,
// and TextContentAsync must use its timeout only when the element is missing.

using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

const string marked = "b";

if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0)
    throw new InvalidOperationException("Playwright couldn't install its headless Chromium.");

var requested = new TaskCompletionSource();
var answer = new TaskCompletionSource();
var newStatus = "Paid";
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
app.MapGet("/", () => Results.Content("""
    <p data-testid="status">Open</p>
    <button>Pay</button>
    <script>
      document.querySelector('button').onclick = async () => {
        const response = await fetch('/payments', { method: 'POST' });
        document.querySelector('p').textContent = await response.text();
      };
    </script>
    """, "text/html"));
app.MapPost("/payments", async () =>
{
    requested.SetResult();
    await answer.Task;
    return newStatus;
});
await app.StartAsync();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();

var question = await RunAsync(QuestionAsync);
var results = new Dictionary<string, (Exception? Error, bool EndedFirst)>
{
    ["a"] = await RunAsync(async page =>
    {
        var status = await PayAsync(page);
        var text = await status.TextContentAsync(new() { Timeout = 10_000 });
        Assert.Equal("Paid", text);
    }),
    ["b"] = await RunAsync(async page =>
    {
        var status = await PayAsync(page);
        await Expect(status).ToHaveTextAsync("Paid");
    }),
    ["c"] = await RunAsync(async page =>
    {
        var status = await PayAsync(page);
        await status.WaitForAsync();
        var text = await status.TextContentAsync();
        Assert.Equal("Paid", text);
    }),
    ["d"] = await RunAsync(async page =>
    {
        var status = await PayAsync(page);
        await page.WaitForLoadStateAsync();
        var text = await status.TextContentAsync();
        Assert.Equal("Paid", text);
    }),
};
newStatus = "Refused";
var refused = await RunAsync(async page =>
{
    var status = await PayAsync(page);
    await Expect(status).ToHaveTextAsync("Paid");
});
var emptyPage = await browser.NewPageAsync();
var missing = await Record(() => emptyPage.GetByTestId("status").TextContentAsync(new() { Timeout = 300 }));
await app.StopAsync();

var controls = ReadsOpen(question) && refused.Error is PlaywrightException && missing is TimeoutException;
var matching = results.Where(result => controls && result.Value.Error is null).Select(result => result.Key).ToArray();
var observed = $"the question's code: {Describe(question)}; {string.Join("; ", results.Select(r => $"{r.Key}: {Describe(r.Value)}"))}; "
    + $"b when the payment is refused: {(refused.Error is null ? "passes" : "fails")}; TextContentAsync without the element: {missing?.GetType().Name}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL playwright-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS playwright-002: {observed}; only option {marked} matches");
return 0;

async Task QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var status = page.GetByTestId("status");
await page.GetByRole(AriaRole.Button, new() { Name = "Pay" }).ClickAsync();
var text = await status.TextContentAsync();
Assert.Equal("Paid", text);
// --- end snippet statements ---
#pragma warning restore format
}

// The first two lines of the question's code, which no option changes.
async Task<ILocator> PayAsync(IPage page)
{
    var status = page.GetByTestId("status");
    await page.GetByRole(AriaRole.Button, new() { Name = "Pay" }).ClickAsync();
    return status;
}

async Task<(Exception? Error, bool EndedFirst)> RunAsync(Func<IPage, Task> test)
{
    requested = new TaskCompletionSource();
    answer = new TaskCompletionSource();
    var page = await browser.NewPageAsync();
    await page.GotoAsync(app.Urls.First());
    var run = Record(() => test(page));
    await requested.Task;
    await Task.WhenAny(run, Task.Delay(2000));
    var endedFirst = run.IsCompleted;
    answer.SetResult();
    return (await run, endedFirst);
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

static bool ReadsOpen((Exception? Error, bool EndedFirst) run) =>
    run is { EndedFirst: true, Error: Xunit.Sdk.EqualException e } && e.Message.Contains("\"Open\"");

static string Describe((Exception? Error, bool EndedFirst) run) =>
    $"{(run.Error is null ? "passes" : ReadsOpen(run) ? "reads Open and fails" : run.Error.Message)} {(run.EndedFirst ? "before" : "after")} the answer";
