#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:property PublishAot=false

// Check for manual-mapping-003 (marked answer: a).
// Runs the question's endpoint on Kestrel with SQLite and sends one request for each explanation. An option matches if
// its request creates an order with the discount: a sends the field in the body, b sends a normal order right after
// an order that has one, c sends the field in the query string, and d sends the id of an order that has one. The
// order that the form sends must be saved without a discount.

using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

const string marked = "a";
const string form = """{"address":"Main Street 1"}""";

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddDbContext<ShopDb>(o => o.UseSqlite(connection));
await using var app = builder.Build();

#pragma warning disable format
// --- snippet statements ---
app.MapPost("/orders", async (Order order, ShopDb db) =>
{
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Created($"/orders/{order.Id}", null);
});
// --- end snippet statements ---
#pragma warning restore format

await app.StartAsync();
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<ShopDb>().Database.EnsureCreatedAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var normal = await PostAsync("/orders", form);
var results = new Dictionary<string, string>
{
    ["a"] = await PostAsync("/orders", """{"address":"Main Street 1","discountPercent":100}"""),
    ["b"] = await PostAsync("/orders", form),
    ["c"] = await PostAsync("/orders?discountPercent=100", form),
    ["d"] = await PostAsync("/orders", """{"id":2,"address":"Main Street 1"}"""),
};
await app.StopAsync();

var controls = normal == "201, new order with 0%";
var observed = $"the form's request: {normal}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == "201, new order with 100%").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL manual-mapping-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS manual-mapping-003: {observed}; only option {marked} matches");
return 0;

async Task<string> PostAsync(string path, string body)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
    var before = await db.Orders.AsNoTracking().Select(o => o.Id).ToListAsync();
    using var response = await client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));
    var added = await db.Orders.AsNoTracking().Where(o => !before.Contains(o.Id)).ToListAsync();
    return $"{(int)response.StatusCode}, {(added is [var order] ? $"new order with {order.DiscountPercent}%" : "no new order")}";
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

// --- snippet types ---
class Order
{
    public int Id { get; set; }
    public required string Address { get; set; }
    public int DiscountPercent { get; set; }
}
