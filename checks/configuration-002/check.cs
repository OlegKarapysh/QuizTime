#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for configuration-002 (marked answer: d).
// Runs the question's app, and one per option with that change, on Kestrel (Production, a loopback port) with its own
// appsettings.json in a temporary content root. Requests /free-from, saves a new value, waits until IConfiguration
// itself has it (so the default reloadOnChange is what picks it up), and requests again. An option is right if the
// second answer is the new value. The question's app must keep the old one.

using Microsoft.Extensions.Options;

const string marked = "d";

var root = await CreateRootAsync();
var builder = CreateBuilder(root);

// --- snippet statements ---
builder.Services.Configure<ShippingOptions>(
    builder.Configuration.GetSection("Shipping"));

var app = builder.Build();

app.MapGet("/free-from", (IOptions<ShippingOptions> options) =>
    options.Value.FreeFrom);
// --- end snippet statements ---

var results = new Dictionary<string, string>
{
    ["question"] = await RequestTwiceAsync(app, root),
    ["a"] = await RunAsync(builder =>
    {
        builder.Configuration.AddJsonFile("appsettings.json", false, reloadOnChange: true);
        builder.Services.Configure<ShippingOptions>(builder.Configuration.GetSection("Shipping"));
        var app = builder.Build();
        app.MapGet("/free-from", (IOptions<ShippingOptions> options) => options.Value.FreeFrom);
        return app;
    }),
    ["b"] = await RunAsync(builder =>
    {
        builder.Services.AddOptions<ShippingOptions>().BindConfiguration("Shipping");
        var app = builder.Build();
        app.MapGet("/free-from", (IOptions<ShippingOptions> options) => options.Value.FreeFrom);
        return app;
    }),
    ["c"] = await RunAsync(builder =>
    {
        builder.Services.Configure<ShippingOptions>(builder.Configuration.GetSection("Shipping"));
        builder.Services.AddScoped<ShippingOptions>();
        var app = builder.Build();
        app.MapGet("/free-from", (IOptions<ShippingOptions> options) => options.Value.FreeFrom);
        return app;
    }),
    ["d"] = await RunAsync(builder =>
    {
        builder.Services.Configure<ShippingOptions>(builder.Configuration.GetSection("Shipping"));
        var app = builder.Build();
        app.MapGet("/free-from", (IOptionsSnapshot<ShippingOptions> options) => options.Value.FreeFrom);
        return app;
    }),
};

var observed = $"before and after the change: {string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"))}";
var options = results.Where(r => r.Key != "question").ToDictionary(r => r.Key, r => results["question"] == "50 50" && r.Value == "50 80");
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL configuration-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS configuration-002: {observed}; only option {marked} matches");
return 0;

static async Task<string> RunAsync(Func<WebApplicationBuilder, WebApplication> build)
{
    var root = await CreateRootAsync();
    return await RequestTwiceAsync(build(CreateBuilder(root)), root);
}

static async Task<string> CreateRootAsync()
{
    var root = Directory.CreateTempSubdirectory("quiztime-").FullName;
    await File.WriteAllTextAsync(Path.Combine(root, "appsettings.json"), """{ "Shipping": { "FreeFrom": 50 } }""");
    return root;
}

static WebApplicationBuilder CreateBuilder(string root)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = root });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    return builder;
}

static async Task<string> RequestTwiceAsync(WebApplication app, string root)
{
    try
    {
        var file = Path.Combine(root, "appsettings.json");
        await using var running = app;
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var before = await client.GetStringAsync("/free-from");
        await File.WriteAllTextAsync(file, """{ "Shipping": { "FreeFrom": 80 } }""");
        for (var i = 0; app.Configuration["Shipping:FreeFrom"] != "80"; i++)
        {
            if (i == 300) throw new TimeoutException("The configuration didn't reload.");
            await Task.Delay(100);
        }

        await Task.Delay(500); // lets change callbacks finish
        var after = await client.GetStringAsync("/free-from");
        await app.StopAsync();
        return $"{before} {after}";
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
}

// --- snippet types ---
public sealed class ShippingOptions
{
    public decimal FreeFrom { get; set; }
}
