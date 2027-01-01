#:sdk Microsoft.NET.Sdk.Web
#:package Hangfire.AspNetCore@1.8.25
#:package Hangfire.PostgreSql@1.21.1
#:package Newtonsoft.Json@13.0.4
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for hangfire-001 (marked answer: d).
// Places an order with the question's code, saves a new address in another request, and then starts the scheduled job,
// as Hangfire does when its time comes. The invoice must have the old address. Option a needs the job's DbContext to
// track the order already, and b needs the new address to be missing in the database when the job starts. c needs a
// query for the order: the Hangfire server starts only after the address has changed, so it can't have read the old one
// before. d needs the old address in what Hangfire stored when the job was scheduled. As a control, a job that gets the
// id and loads the order must use the new address.

using System.Collections.Concurrent;
using System.Threading.Channels;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

const string marked = "d";
var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("Set QUIZTIME_PG.");

var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString).LogTo(Observed.Sql.Enqueue, [RelationalEventId.CommandExecuting]));
builder.Services.AddScoped<IInvoiceSender, RecordingSender>();
builder.Services.AddHangfire(c => c.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions { QueuePollInterval = TimeSpan.FromMilliseconds(200) }));
builder.Services.AddHangfireServer(o => o.WorkerCount = 2);
await using var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var setup = scope.ServiceProvider.GetRequiredService<ShopDb>();
    await setup.Database.ExecuteSqlRawAsync(setup.Database.GenerateCreateScript());
    setup.Customers.Add(new Customer { Email = "customer@example.com" });
    await setup.SaveChangesAsync();
}

var order = new Order { CustomerId = 1, Address = "old" };
await using (var request = app.Services.CreateAsyncScope())
{
    await PlaceAsync(order, request.ServiceProvider.GetRequiredService<ShopDb>(), request.ServiceProvider.GetRequiredService<IBackgroundJobClient>());
}

var scheduled = app.Services.GetRequiredService<JobStorage>().GetMonitoringApi().ScheduledJobs(0, 10).Single();
string stored;
await using (var connection = new NpgsqlConnection(connectionString))
{
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand("SELECT arguments::text FROM hangfire.job", connection);
    stored = (string)(await command.ExecuteScalarAsync())!;
}

await using (var request = app.Services.CreateAsyncScope())
{
    var db = request.ServiceProvider.GetRequiredService<ShopDb>();
    (await db.Orders.SingleAsync(o => o.Id == order.Id)).Address = "new";
    await db.SaveChangesAsync();
}

string saved;
await using (var request = app.Services.CreateAsyncScope())
    saved = await request.ServiceProvider.GetRequiredService<ShopDb>().Orders.Select(o => o.Address).SingleAsync();

// The job's time comes: its state changes from Scheduled to Enqueued.
var jobs = app.Services.GetRequiredService<IBackgroundJobClient>();
await app.StartAsync();
Observed.Sql.Clear();
if (!jobs.ChangeState(scheduled.Key, new EnqueuedState(), ScheduledState.StateName)) throw new InvalidOperationException("The job wasn't scheduled.");
var question = await Observed.Invoices.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
var orderQueries = Observed.Sql.Count(sql => sql.Contains("\"Orders\""));
var customerQueries = Observed.Sql.Count(sql => sql.Contains("\"Customers\""));

jobs.Enqueue<InvoiceByIdJob>(job => job.SendAsync(order.Id));
var byId = await Observed.Invoices.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
await app.StopAsync();

var controls = question.Address == "old" && byId.Address == "new" && customerQueries == 1;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.TrackedOrders != 0,
    ["b"] = saved != "new",
    ["c"] = orderQueries != 0,
    ["d"] = stored.Contains("\\\"Address\\\":\\\"old\\\""),
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"stored with the job: {stored}; address in the database before the job: {saved}; address on the invoice: {question.Address}; "
    + $"orders tracked by the job's DbContext: {question.TrackedOrders}; queries for the order: {orderQueries}; with the id as argument: {byId.Address}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL hangfire-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS hangfire-001: {observed}; only option {marked} matches");
return 0;

static async Task PlaceAsync(Order order, ShopDb db, IBackgroundJobClient jobs)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
// In the request that places an order:
db.Orders.Add(order);
await db.SaveChangesAsync();
jobs.Schedule<InvoiceJob>(job => job.SendAsync(order), TimeSpan.FromHours(1));
// --- end snippet statements ---
#pragma warning restore format
}

public sealed class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Address { get; set; } = "";
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
}

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Customer> Customers => Set<Customer>();
}

public interface IInvoiceSender
{
    Task SendAsync(string email, Order order);
}

public sealed record Invoice(string Address, int TrackedOrders);

public static class Observed
{
    public static ConcurrentQueue<string> Sql { get; } = new();
    public static Channel<Invoice> Invoices { get; } = Channel.CreateUnbounded<Invoice>();
}

/// <summary>Has the same DbContext as the job that calls it.</summary>
public sealed class RecordingSender(ShopDb db) : IInvoiceSender
{
    public async Task SendAsync(string email, Order order) =>
        await Observed.Invoices.Writer.WriteAsync(new Invoice(order.Address, db.ChangeTracker.Entries<Order>().Count()));
}

public sealed class InvoiceByIdJob(ShopDb db, IInvoiceSender sender)
{
    public async Task SendAsync(int orderId)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        await sender.SendAsync("customer@example.com", order);
    }
}

// --- snippet types ---
// The job:
public class InvoiceJob(ShopDb db, IInvoiceSender sender)
{
    public async Task SendAsync(Order order)
    {
        var customer = await db.Customers.SingleAsync(c => c.Id == order.CustomerId);
        await sender.SendAsync(customer.Email, order);
    }
}
