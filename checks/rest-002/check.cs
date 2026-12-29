#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for rest-002 (marked answer: a).
// Runs the question's endpoint on Kestrel with 100 orders in PostgreSQL 16. Without new orders, pages 1 and 2 must
// have nothing in common, although d, b and c would all make them overlap. With one new order between the two
// requests, page 2 must start with the last order of page 1. Paging by the last id must not repeat it.

using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

const string marked = "a";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")
    ?? throw new InvalidOperationException("QUIZTIME_PG is not set; run this check with tools/run-checks.");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddDbContext<ShopContext>(options => options.UseNpgsql(connectionString));
var app = builder.Build();

// --- snippet statements ---
app.MapGet("/orders", (int page, ShopContext db) => db.Orders
    .OrderByDescending(o => o.Id)
    .Skip((page - 1) * 20)
    .Take(20)
    .ToListAsync());
// --- end snippet statements ---

await app.StartAsync();
await using (var setup = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options))
{
    await setup.Database.EnsureCreatedAsync();
}

await AddOrdersAsync(100);
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var quiet = (await PageAsync(1), await PageAsync(2));
var first = await PageAsync(1);
await AddOrdersAsync(1);
var second = await PageAsync(2);
await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);
var last = first[^1];
var keyset = await db.Orders.Where(o => o.Id < last).OrderByDescending(o => o.Id).Take(20).Select(o => o.Id).ToListAsync();

var controls = first.Length == 20 && second.Length == 20 && first.Distinct().Count() == 20 && !keyset.Intersect(first).Any() && keyset[0] == last - 1;
var repeated = first.Intersect(second).ToArray();
var observed = $"without new orders pages 1 and 2 share {quiet.Item1.Intersect(quiet.Item2).Count()} orders; with one new order in between "
    + $"page 1 ends with {last} and page 2 starts with {second[0]}; paging by the last id repeats {keyset.Intersect(first).Count()}";
var options = new Dictionary<string, bool>
{
    // The other options don't need a new order for the overlap.
    ["a"] = !quiet.Item1.Intersect(quiet.Item2).Any() && repeated.SequenceEqual([last]) && second[0] == last,
    ["b"] = quiet.Item1.Intersect(quiet.Item2).Any(),
    ["c"] = quiet.Item1.Intersect(quiet.Item2).Any(),
    ["d"] = quiet.Item1.Intersect(quiet.Item2).Any(),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rest-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rest-002: {observed}; only option {marked} matches");
return 0;

async Task<int[]> PageAsync(int page) =>
    [.. (await http.GetFromJsonAsync<Order[]>($"/orders?page={page}"))!.Select(o => o.Id)];

async Task AddOrdersAsync(int count)
{
    await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql(connectionString).Options);
    db.Orders.AddRange(Enumerable.Range(0, count).Select(_ => new Order { Total = 10 }));
    await db.SaveChangesAsync();
}

class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

class Order
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}
