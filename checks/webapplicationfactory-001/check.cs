#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Mvc.Testing@10.0.16
#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for webapplicationfactory-001 (marked answer: b).
// This file is both the API, which registers the context with Npgsql, and the test, which starts it with the
// question's factory and then with each option's change. The question's factory must fail with the quoted message at
// the first query. An option matches if the query runs on SQLite. PostgreSQL isn't needed, because no option reaches
// it.

using System.Data.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

const string marked = "b";

// Started by the factory, this file is the Shop's API.
if (args.Length > 0)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    builder.Services.AddDbContext<ShopContext>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=shop"));
    var app = builder.Build();
    app.MapGet("/orders/count", async (ShopContext db) =>
    {
        try
        {
            return $"{db.Database.ProviderName!.Split('.').Last()}, {await db.Orders.CountAsync()} orders";
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message.Contains("Only a single database provider can be registered") ? "two providers" : exception.Message;
        }
    });
    app.Run();
    return 0;
}

// The factory looks for a solution file to find the app's content root. A file-based app has none, so say where it is.
Environment.SetEnvironmentVariable(
    $"ASPNETCORE_TEST_CONTENTROOT_{typeof(Program).Assembly.GetName().Name!.ToUpperInvariant()}", AppContext.BaseDirectory);

using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();
using (var setup = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).Options)) setup.Database.EnsureCreated();

var today = await QueryAsync(new ShopFactory(connection));
var results = new Dictionary<string, string>
{
    ["b"] = await QueryAsync(Factory(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IDbContextOptionsConfiguration<ShopContext>>();
        services.AddDbContext<ShopContext>(options => options.UseSqlite(connection));
    }))),
    ["d"] = await QueryAsync(Factory(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<DbContextOptions<ShopContext>>();
        services.AddDbContext<ShopContext>(options => options.UseSqlite(connection));
    }))),
    ["a"] = await QueryAsync(Factory(builder => builder.ConfigureServices(services =>
        services.AddDbContext<ShopContext>(options => options.UseSqlite(connection))))),
    ["c"] = await QueryAsync(Factory(builder => builder.ConfigureTestServices(services =>
        services.AddDbContextPool<ShopContext>(options => options.UseSqlite(connection))))),
};

var controls = today == "two providers";
var observed = $"today: {today}; " + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key}: {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == "Sqlite, 0 orders");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL webapplicationfactory-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS webapplicationfactory-001: {observed}; only option {marked} matches");
return 0;

static WebApplicationFactory<Program> Factory(Action<IWebHostBuilder> configure) =>
    new WebApplicationFactory<Program>().WithWebHostBuilder(configure);

static async Task<string> QueryAsync(WebApplicationFactory<Program> factory)
{
    await using var _ = factory;
    try
    {
        using var client = factory.CreateClient();
        return await client.GetStringAsync("/orders/count");
    }
    catch (AggregateException exception)
    {
        // The container checks its registrations when the app starts.
        return $"the app doesn't start, {exception.InnerExceptions[0].Message.Split(" Lifetime:")[0]}";
    }
}

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public class Order
{
    public int Id { get; set; }
}

// --- snippet types ---
public class ShopFactory(DbConnection connection) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
            services.AddDbContext<ShopContext>(options => options.UseSqlite(connection)));
}
