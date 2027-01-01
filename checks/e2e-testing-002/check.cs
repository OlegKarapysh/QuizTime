#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for e2e-testing-002 (marked answer: c). Downloads Chromium's headless shell on the first run.
// Opens the question's page and the page after the redesign in a real browser, and clicks with each option's locator. The
// redesigned page has only the three changes that the question names. As a control, all four locators must click "Pay
// now" today. An option matches if it clicks "Pay now" on both pages.

using Microsoft.Playwright;

const string marked = "c";

// The question's page:
const string today = """
    <form class="checkout">
      <div class="actions">
        <button class="btn btn-link" type="button">Cancel</button>
        <button class="btn btn-primary" type="submit">Pay now</button>
      </div>
    </form>
    """;

// New classes, a span around each button, and "Pay now" first:
const string redesigned = """
    <form class="payment">
      <div class="footer">
        <span class="cell"><button class="action strong" type="submit">Pay now</button></span>
        <span class="cell"><button class="action quiet" type="button">Cancel</button></span>
      </div>
    </form>
    """;

// Playwright keeps its browsers in a cache for all projects, and this does nothing when the right one is there.
if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0) throw new InvalidOperationException("Chromium wasn't installed.");
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
var page = await browser.NewPageAsync();

var options = new Dictionary<string, Func<ILocator>>
{
    ["a"] = () => page.Locator("form.checkout div.actions button.btn-primary"),
    ["b"] = () => page.Locator("form > div > button:nth-child(2)"),
    ["c"] = () => page.GetByRole(AriaRole.Button, new() { Name = "Pay now" }),
    ["d"] = () => page.Locator("form").GetByRole(AriaRole.Button).Last,
};
var results = new List<(string Id, string Today, string Redesigned)>();
foreach (var (id, locator) in options) results.Add((id, await ClickAsync(today, locator), await ClickAsync(redesigned, locator)));

// The test id of the explanation: it still finds the button when the text changes.
var testId = await ClickAsync(redesigned.Replace("type=\"submit\">Pay now", "type=\"submit\" data-testid=\"pay\">Buy"), () => page.GetByTestId("pay"));

var controls = results.All(result => result.Today == "Pay now") && testId == "Buy";
var matching = results.Where(result => controls && result.Redesigned == "Pay now").Select(result => result.Id).ToArray();
var observed = string.Join("; ", results.Select(result => $"{result.Id} clicks [{result.Today}] today and [{result.Redesigned}] after the redesign"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL e2e-testing-002: {observed}; test id: [{testId}]; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS e2e-testing-002: {observed}; only option {marked} matches");
return 0;

// Returns the text of the button that was clicked.
async Task<string> ClickAsync(string html, Func<ILocator> locator)
{
    await page.SetContentAsync(html);
    await page.EvaluateAsync("""
        () => document.querySelector("form").addEventListener("click", click => {
          click.preventDefault();
          document.title = click.target.textContent;
        })
        """);

    // Only a locator that finds nothing may run into the timeout, so a slow machine doesn't change the result.
    var found = await locator().CountAsync() > 0;
    try
    {
        await locator().ClickAsync(new() { Timeout = found ? 30_000 : 1_000 });
    }
    catch (TimeoutException) when (!found)
    {
        return "nothing: timeout";
    }

    return await page.TitleAsync();
}
