#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for design-patterns-002 (marked answer: a).
// Builds an app with the services as in the question, which must fail with the quoted message, and then with each
// option's change. It does so in Production and in Development, where the app also checks all registrations at startup.
// Each time it asks for one price twice. An option matches if that takes one query in both environments, because only
// then callers get cached prices.

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;

const string marked = "a";

var services = new ServiceCollection();

// --- snippet statements ---
services.AddMemoryCache();
services.AddScoped<IPrices, DbPrices>();
services.AddScoped<IPrices, CachedPrices>();
// --- end snippet statements ---

var today = Try(services);
var results = new Dictionary<string, string>
{
    ["a"] = Try(new ServiceCollection().AddMemoryCache()
        .AddScoped<DbPrices>()
        .AddScoped<IPrices>(sp => new CachedPrices(
            sp.GetRequiredService<DbPrices>(),
            sp.GetRequiredService<IMemoryCache>()))),
    ["b"] = Try(new ServiceCollection().AddMemoryCache()
        .AddScoped<IPrices, CachedPrices>()
        .AddScoped<IPrices, DbPrices>()),
    ["c"] = Try(WithTryAdd()),
    ["d"] = Try(new ServiceCollection().AddMemoryCache()
        .AddSingleton<IPrices, DbPrices>()
        .AddSingleton<IPrices, CachedPrices>()),
};

var controls = today == "circular dependency";
var observed = $"today: {today}; " + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key}: {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == "CachedPrices, 1 query for 2 calls");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL design-patterns-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS design-patterns-002: {observed}; only option {marked} matches");
return 0;

static IServiceCollection WithTryAdd()
{
    var services = new ServiceCollection().AddMemoryCache().AddScoped<IPrices, DbPrices>();
    services.TryAddScoped<IPrices, CachedPrices>();
    return services;
}

// The results in both environments, or one result if they are the same.
static string Try(IServiceCollection services)
{
    var production = TryIn("Production", services);
    var development = TryIn("Development", services);
    return production == development ? production : $"{production} in Production, {development} in Development";
}

// Asks for the same price twice, as two callers would, and counts the queries.
static string TryIn(string environment, IServiceCollection services)
{
    DbPrices.Queries = 0;
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
    foreach (var service in services) builder.Services.Add(service);
    try
    {
        using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var prices = scope.ServiceProvider.GetRequiredService<IPrices>();
        prices.Get(7);
        prices.Get(7);
        return $"{prices.GetType().Name}, {DbPrices.Queries} {(DbPrices.Queries == 1 ? "query" : "queries")} for 2 calls";
    }
    catch (Exception exception)
        when (exception.Message.Contains("A circular dependency was detected for the service of type 'IPrices'"))
    {
        return "circular dependency";
    }
}

interface IPrices
{
    decimal Get(int id);
}

class DbPrices : IPrices
{
    public static int Queries { get; set; }

    public decimal Get(int id)
    {
        Queries++;
        return 10;
    }
}

// --- snippet types ---
class CachedPrices(IPrices inner, IMemoryCache cache) : IPrices
{
    public decimal Get(int id) => cache.GetOrCreate(id, _ => inner.Get(id));
}
