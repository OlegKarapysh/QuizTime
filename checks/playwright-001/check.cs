#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for playwright-001 (marked answer: d). Downloads Playwright's headless Chromium if it isn't in its cache yet.
// Runs the question's code on a page with order 18 alone, and on one with orders 17 and 18. Alone it must pass. With two
// orders it must fail, and the page notes which buttons were clicked. Option a needs a click on 17 only, b needs a click
// that doesn't wait for its button, c needs a click before the failure and two elements with the text, and d needs an
// exception about two matches before any click. As controls, .First must click 17, and the narrowed locator only 18.

using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

const string marked = "d";

if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0)
    throw new InvalidOperationException("Playwright couldn't install its headless Chromium.");
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();

var oneOrder = await RunAsync(QuestionAsync, 18);
var twoOrders = await RunAsync(QuestionAsync, 17, 18);
var first = await RunAsync(page => page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).First.ClickAsync(), 17, 18);
var narrowed = await RunAsync(async page =>
{
    var order = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Order 18" });
    await order.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
    await Expect(page.GetByText("Order 18 is cancelled")).ToBeVisibleAsync();
}, 17, 18);
var clickWaits = await ClickWaitsForButtonAsync();

var controls = oneOrder is { Error: null, Clicked: "18" } && twoOrders.Error is PlaywrightException
    && first is { Error: null, Clicked: "17" } && narrowed is { Error: null, Clicked: "18", Messages: 1 };
var matching = new Dictionary<string, bool>
{
    ["a"] = twoOrders.Clicked == "17",
    ["b"] = !clickWaits,
    ["c"] = twoOrders.Clicked != "" || narrowed.Messages > 1,
    ["d"] = twoOrders.Clicked == "" && twoOrders.Error?.Message is { } message && message.Contains("ClickAsync")
        && message.Contains("strict mode violation") && message.Contains("resolved to 2 elements"),
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"with order 18 alone: {Describe(oneOrder)}; with orders 17 and 18: {Describe(twoOrders)}; "
    + $"with .First: {Describe(first)}; with the narrowed locator: {Describe(narrowed)}; a click waits for its button: {clickWaits}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL playwright-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS playwright-001: {observed}; only option {marked} matches");
return 0;

async Task QuestionAsync(IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
await Expect(page.GetByText("Order 18 is cancelled")).ToBeVisibleAsync();
// --- end snippet statements ---
#pragma warning restore format
}

async Task<(Exception? Error, string Clicked, int Messages)> RunAsync(Func<IPage, Task> test, params int[] orders)
{
    var page = await OpenAsync(orders);
    var error = await Record(() => test(page));
    return (error, await page.EvaluateAsync<string>("clicked.join()"), await page.GetByText("Order 18 is cancelled").CountAsync());
}

// The button comes only after the click has had time to look for it.
async Task<bool> ClickWaitsForButtonAsync()
{
    var page = await OpenAsync();
    var click = page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
    await Task.WhenAny(click, Task.Delay(500));
    var waited = !click.IsCompleted;
    await page.EvaluateAsync("show(18)");
    return await Record(() => click) is null && waited && await page.EvaluateAsync<string>("clicked.join()") == "18";
}

async Task<IPage> OpenAsync(params int[] orders)
{
    var page = await browser.NewPageAsync();
    await page.SetContentAsync("""
        <ul></ul>
        <p></p>
        <script>
          const clicked = [];
          function show(id) {
            const row = document.createElement('li');
            row.innerHTML = `Order ${id} <button>Cancel</button>`;
            row.querySelector('button').onclick = () => {
              clicked.push(id);
              row.remove();
              document.querySelector('p').textContent = `Order ${id} is cancelled`;
            };
            document.querySelector('ul').append(row);
          }
        </script>
        """);
    foreach (var id in orders)
        await page.EvaluateAsync($"show({id})");
    return page;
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

static string Describe((Exception? Error, string Clicked, int Messages) run) =>
    $"clicked [{run.Clicked}], {(run.Error is null ? "no error" : run.Error.Message.Split('\n')[0].TrimEnd(':', ' '))}";
