#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for e2e-testing-004 (marked answer: b). Downloads Chromium's headless shell on the first run.
// Opens the question's page in two headless browsers. They get their system time zone from the TZ environment variable:
// Europe/Berlin as on the laptops, and UTC as on the CI server. The first must show 2.7.2026 and the second 1.7.2026.
// Both get the same text, so option a would need a different answer from the server. Option c needs the laptop's browser
// to run in UTC, and option d needs the German language to change the date in UTC. As a control, a context with the time
// zone Europe/Berlin must show 2.7.2026 in the browser that runs in UTC.

using System.Collections;
using Microsoft.Playwright;

const string marked = "b";

// The question's page:
const string html = """
    <p>Placed on <time id="placed" datetime="2026-07-01T22:30:00Z"></time></p>
    <script>
      const placed = document.getElementById("placed");
      placed.textContent = new Date(placed.dateTime).toLocaleDateString("de-DE");
    </script>
    """;

// Playwright keeps its browsers in a cache for all projects, and this does nothing when the right one is there.
if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0) throw new InvalidOperationException("Chromium wasn't installed.");
using var playwright = await Playwright.CreateAsync();
await using var laptop = await LaunchAsync("Europe/Berlin");
await using var server = await LaunchAsync("UTC");

var onLaptop = await ShowAsync(laptop, new());
var onServer = await ShowAsync(server, new());
var german = await ShowAsync(server, new() { Locale = "de-DE" });
var berlin = await ShowAsync(server, new() { TimezoneId = "Europe/Berlin" });

var controls = onLaptop.Date == "2.7.2026" && onServer.Date == "1.7.2026" && berlin.Date == "2.7.2026";
var options = new Dictionary<string, bool>
{
    ["a"] = onLaptop.Received != onServer.Received || !onServer.Received.Contains("2026-07-01T22:30:00Z"),
    ["b"] = onLaptop.TimeZone == "Europe/Berlin" && onServer.TimeZone == "UTC",
    ["c"] = onLaptop.TimeZone == "UTC",
    ["d"] = german.Date != onServer.Date,
};
var matching = options.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"laptop: {onLaptop.Date} in {onLaptop.TimeZone}; CI server: {onServer.Date} in {onServer.TimeZone}, "
    + $"with the locale de-DE: {german.Date}, with the time zone of Berlin: {berlin.Date}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL e2e-testing-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS e2e-testing-004: {observed}; only option {marked} matches");
return 0;

Task<IBrowser> LaunchAsync(string timeZone)
{
    var environment = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);
    environment["TZ"] = timeZone;
    return playwright.Chromium.LaunchAsync(new() { Env = environment });
}

static async Task<(string Date, string TimeZone, string Received)> ShowAsync(IBrowser browser, BrowserNewContextOptions options)
{
    await using var context = await browser.NewContextAsync(options);
    await context.RouteAsync("**/*", route => route.FulfillAsync(new() { ContentType = "text/html", Body = html }));
    var page = await context.NewPageAsync();
    var response = await page.GotoAsync("http://shop.test/orders/1");
    return (await page.InnerTextAsync("#placed"), await page.EvaluateAsync<string>("() => Intl.DateTimeFormat().resolvedOptions().timeZone"), await response!.TextAsync());
}
