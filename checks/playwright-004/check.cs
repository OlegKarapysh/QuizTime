#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

// Check for playwright-004 (marked answer: c). Downloads Playwright's headless Chromium if it isn't in its cache yet.
// Signs in to a page that works like the app in the question, runs the question's code and looks at both contexts and at
// state.json. The new context must show the right language and the sign-in form. Option a needs the token to be missing
// when the state is saved, b needs the app's script to start without the restored language, c needs a file with the
// language and without the token, also with every option switched on, and d needs the token in the file. As a control,
// session storage that is copied with a script must bring the sign-in back.

using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

const string marked = "c";

if (Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) != 0)
    throw new InvalidOperationException("Playwright couldn't install its headless Chromium.");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var app = builder.Build();
app.MapGet("/orders", () => Results.Content("""
    <h1></h1>
    <button>Sign in</button>
    <script>
      const languageAtStart = localStorage.getItem('language');
      function show() {
        const signedIn = sessionStorage.getItem('token') !== null;
        document.querySelector('h1').textContent = signedIn ? 'Orders' : 'Welcome';
        document.querySelector('button').hidden = signedIn;
      }
      document.querySelector('button').onclick = () => {
        sessionStorage.setItem('token', 'token-of-the-user');
        localStorage.setItem('language', 'uk');
        show();
      };
      show();
    </script>
    """, "text/html"));
await app.StartAsync();
var ordersUrl = $"{app.Urls.First()}/orders";

// The question's code writes state.json to the current folder.
var startFolder = Directory.GetCurrentDirectory();
var folder = Directory.CreateTempSubdirectory("playwright-004-").FullName;
Directory.SetCurrentDirectory(folder);
try
{
    using var playwright = await Playwright.CreateAsync();
    await using var browser = await playwright.Chromium.LaunchAsync();
    var signInContext = await browser.NewContextAsync();
    var signedInPage = await signInContext.NewPageAsync();
    await signedInPage.GotoAsync(ordersUrl);
    await signedInPage.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();

    var testPage = await QuestionAsync(browser, signedInPage);

    var state = File.ReadAllText("state.json");
    var fullState = await signInContext.StorageStateAsync(new() { IndexedDB = true, Opfs = true, Credentials = true });
    var tokenWhenSaved = await signedInPage.EvaluateAsync<string?>("sessionStorage.getItem('token')");
    var heading = await testPage.TextContentAsync("h1");
    var languageAtStart = await testPage.EvaluateAsync<string?>("languageAtStart");

    var session = await signedInPage.EvaluateAsync<string>("JSON.stringify(sessionStorage)");
    var copiedContext = await browser.NewContextAsync(new() { StorageStatePath = "state.json" });
    await copiedContext.AddInitScriptAsync($"for (const [name, value] of Object.entries({session})) sessionStorage.setItem(name, value);");
    var copiedPage = await copiedContext.NewPageAsync();
    await copiedPage.GotoAsync(ordersUrl);
    var copiedHeading = await copiedPage.TextContentAsync("h1");

    var controls = heading == "Welcome" && copiedHeading == "Orders";
    var matching = new Dictionary<string, bool>
    {
        ["a"] = tokenWhenSaved is null,
        ["b"] = languageAtStart != "uk",
        ["c"] = state.Contains("\"language\"") && !state.Contains("token-of-the-user") && !fullState.Contains("token-of-the-user"),
        ["d"] = state.Contains("token-of-the-user"),
    }.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
    var observed = $"state.json: {state}; the signed-in page has the token: {tokenWhenSaved is not null}; new context: heading {heading}, "
        + $"language at the start {languageAtStart}; every option on, the state has the token: {fullState.Contains("token-of-the-user")}; "
        + $"with the session storage copied: heading {copiedHeading}";

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL playwright-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS playwright-004: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.SetCurrentDirectory(startFolder);
    Directory.Delete(folder, recursive: true);
    await app.StopAsync();
}

async Task<IPage> QuestionAsync(IBrowser browser, IPage page)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
// Once, after the sign-in:
await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Orders" })).ToBeVisibleAsync();
await page.Context.StorageStateAsync(new() { Path = "state.json" });

// In each test:
var context = await browser.NewContextAsync(new() { StorageStatePath = "state.json" });
var testPage = await context.NewPageAsync();
await testPage.GotoAsync(ordersUrl);
// --- end snippet statements ---
#pragma warning restore format
    return testPage;
}
