#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for microservices-003 (marked answer: b). Needs PostgreSQL (QUIZTIME_PG).
// The payment service is an HTTP service that remembers its charges. An order is placed whose number is taken, so that
// saving fails, once with the question's code and once per option. An option matches if no charge is left for the
// order that wasn't saved. A valid order must keep its charge.

using System.Collections.Concurrent;
using System.Data;
using System.Transactions;
using Microsoft.EntityFrameworkCore;

const string marked = "b";

var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG")!;
var charges = new ConcurrentDictionary<int, string>();
string? transactionHeader = null;
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var service = builder.Build();
service.MapPost("/charges/{orderNumber}", (string orderNumber, HttpContext http) =>
{
    transactionHeader = http.Request.Headers["X-Transaction"];
    var id = charges.Count + 1;
    charges[id] = orderNumber;
    return id;
});
service.MapDelete("/charges/{id:int}", (int id) => charges.TryRemove(id, out _));
await service.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(service.Urls.First()) };
var payments = new PaymentClient(http);

await using (var setup = CreateContext()) await setup.Database.EnsureCreatedAsync();
var valid = await PlaceAsync("question", "2026-0001");
var question = await PlaceAsync("question", "2026-0001");
var results = new Dictionary<string, string>();
foreach (var option in new[] { "a", "b", "c", "d" }) results[option] = await PlaceAsync(option, "2026-0001");
var headerSent = !string.IsNullOrEmpty(transactionHeader);
await service.StopAsync();

var controls = valid == "saved, 1 charge" && question == "not saved, 1 charge" && headerSent;
var observed = $"a valid order: {valid}; an order with a number that is taken: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == "not saved, 0 charges").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL microservices-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS microservices-003: {observed}; only option {marked} matches");
return 0;

async Task<string> PlaceAsync(string option, string number)
{
    charges.Clear();
    var order = new Order { Number = number, Total = 20 };
    await using var db = CreateContext();
    var saved = true;
    try
    {
        await (option switch
        {
            "a" => WithTransactionScopeAsync(db, order),
            "b" => WithCancellationAsync(db, order),
            "c" => SerializableAsync(db, order),
            "d" => WithTransactionIdAsync(db, order),
            _ => QuestionAsync(db, order),
        });
    }
    catch (DbUpdateException)
    {
        saved = false;
    }

    return $"{(saved ? "saved" : "not saved")}, {charges.Count} {(charges.Count == 1 ? "charge" : "charges")}";
}

async Task QuestionAsync(ShopDb db, Order order)
{
#pragma warning disable format
// --- snippet statements ---
await using var transaction = await db.Database.BeginTransactionAsync();
await payments.ChargeAsync(order.Number, order.Total);
db.Orders.Add(order);
await db.SaveChangesAsync();
await transaction.CommitAsync();
// --- end snippet statements ---
#pragma warning restore format
}

async Task WithTransactionScopeAsync(ShopDb db, Order order)
{
    using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
    await payments.ChargeAsync(order.Number, order.Total);
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    scope.Complete();
}

async Task WithCancellationAsync(ShopDb db, Order order)
{
    await using var transaction = await db.Database.BeginTransactionAsync();
    var charge = await payments.ChargeAsync(order.Number, order.Total);
    try
    {
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
    catch
    {
        await payments.CancelAsync(charge);
        throw;
    }
}

async Task SerializableAsync(ShopDb db, Order order)
{
    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
    await payments.ChargeAsync(order.Number, order.Total);
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
}

async Task WithTransactionIdAsync(ShopDb db, Order order)
{
    await using var transaction = await db.Database.BeginTransactionAsync();
    await payments.ChargeAsync(order.Number, order.Total, transaction.TransactionId.ToString());
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
}

ShopDb CreateContext() => new(new DbContextOptionsBuilder<ShopDb>().UseNpgsql(connectionString).Options);

class PaymentClient(HttpClient http)
{
    public async Task<int> ChargeAsync(string orderNumber, decimal amount, string? transactionId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/charges/{orderNumber}?amount={amount}");
        if (transactionId is not null) request.Headers.Add("X-Transaction", transactionId);
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<int>();
    }

    public async Task CancelAsync(int chargeId)
    {
        using var response = await http.DeleteAsync($"/charges/{chargeId}");
        response.EnsureSuccessStatusCode();
    }
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Order>().HasIndex(o => o.Number).IsUnique();
}

class Order
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public decimal Total { get; set; }
}
