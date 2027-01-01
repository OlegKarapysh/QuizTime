#:sdk Microsoft.NET.Sdk.Web
#:package Hangfire.AspNetCore@1.8.25
#:package Hangfire.PostgreSql@1.21.1
#:package Newtonsoft.Json@13.0.4
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for hangfire-002 (marked answer: b).
// Runs the question's job and the job with each option's change, while the mail server fails the first two attempts and
// then works again. The payment provider is a web service that counts its charges. The question's job must charge three
// times and send one receipt. An option solves the problem if its job charges once and sends one receipt.
// Hangfire keeps its default of 10 attempts; only the delays between them are cut to zero.

using System.Collections.Concurrent;
using System.Transactions;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;

const string marked = "b";
var connectionString = Environment.GetEnvironmentVariable("QUIZTIME_PG") ?? throw new InvalidOperationException("Set QUIZTIME_PG.");

var retries = GlobalJobFilters.Filters.Select(filter => filter.Instance).OfType<AutomaticRetryAttribute>().Single();
var defaultAttempts = retries.Attempts;
retries.DelaysInSeconds = [0];

var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString));
builder.Services.AddHttpClient<IPayments, PaymentsClient>((_, http) => http.BaseAddress = new Uri(PaymentProvider.Address));
builder.Services.AddSingleton<IEmailSender, UnreliableEmailSender>();
builder.Services.AddHangfire(c => c.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions { QueuePollInterval = TimeSpan.FromMilliseconds(100) }));
builder.Services.AddHangfireServer(o => o.WorkerCount = 5);
await using var app = builder.Build();
app.MapPost("/charges/{customerId:int}", (int customerId) => PaymentProvider.Charges.AddOrUpdate(customerId, 1, (_, count) => count + 1));

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
    await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
    db.Orders.AddRange(Enumerable.Range(1, 5).Select(id => new Order { Id = id, CustomerId = id, Total = 20 }));
    await db.SaveChangesAsync();
}

await app.StartAsync();
PaymentProvider.Address = app.Urls.Single();
var jobs = app.Services.GetRequiredService<IBackgroundJobClient>();
var monitoring = app.Services.GetRequiredService<JobStorage>().GetMonitoringApi();

var runs = await Task.WhenAll(
    RunAsync("question", 1, jobs.Enqueue<PaymentJob>(job => job.CompleteAsync(1))),
    RunAsync("a", 2, jobs.Enqueue<JobWithoutRetries>(job => job.CompleteAsync(2))),
    RunAsync("b", 3, jobs.Enqueue<JobWithPaidAt>(job => job.CompleteAsync(3))),
    RunAsync("c", 4, jobs.Enqueue<JobWithLock>(job => job.CompleteAsync(4))),
    RunAsync("d", 5, jobs.Enqueue<JobWithTransaction>(job => job.CompleteAsync(5))));
await app.StopAsync();

var question = runs[0];
var controls = defaultAttempts == 10 && question is { Charges: 3, Receipts: 1, State: "Succeeded" };
var matching = runs[1..].Where(run => controls && run is { Charges: 1, Receipts: 1 }).Select(run => run.Name).ToArray();
var observed = $"retries by default: {defaultAttempts}; "
    + string.Join("; ", runs.Select(run => $"{run.Name}: {run.Charges} charges, {run.Receipts} receipts, {run.State}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL hangfire-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS hangfire-002: {observed}; only option {marked} matches");
return 0;

async Task<(string Name, int Charges, int Receipts, string State)> RunAsync(string name, int orderId, string jobId)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    while (true)
    {
        var state = monitoring.JobDetails(jobId).History[0].StateName;
        if (state == SucceededState.StateName || state == FailedState.StateName)
            return (name, PaymentProvider.Charges.GetValueOrDefault(orderId), UnreliableEmailSender.Receipts.GetValueOrDefault(orderId), state);
        await Task.Delay(100, timeout.Token);
    }
}

public sealed class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public decimal Total { get; set; }
    public DateTime? PaidAt { get; set; }
}

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public interface IPayments
{
    Task ChargeAsync(int customerId, decimal amount);
}

public interface IEmailSender
{
    Task SendReceiptAsync(Order order);
}

public static class PaymentProvider
{
    public static string Address { get; set; } = "";
    public static ConcurrentDictionary<int, int> Charges { get; } = new();
}

public sealed class PaymentsClient(HttpClient http) : IPayments
{
    public async Task ChargeAsync(int customerId, decimal amount) =>
        (await http.PostAsJsonAsync($"/charges/{customerId}", new { amount })).EnsureSuccessStatusCode();
}

/// <summary>The mail server is down for the first two receipts of each order.</summary>
public sealed class UnreliableEmailSender : IEmailSender
{
    private readonly ConcurrentDictionary<int, int> _attempts = new();

    public static ConcurrentDictionary<int, int> Receipts { get; } = new();

    public async Task SendReceiptAsync(Order order)
    {
        await Task.Yield();
        if (_attempts.AddOrUpdate(order.Id, 1, (_, count) => count + 1) <= 2) throw new IOException("The mail server is down.");
        Receipts.AddOrUpdate(order.Id, 1, (_, count) => count + 1);
    }
}

public sealed class JobWithoutRetries(ShopDb db, IPayments payments, IEmailSender email)
{
    [AutomaticRetry(Attempts = 0)]
    public async Task CompleteAsync(int orderId)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        await payments.ChargeAsync(order.CustomerId, order.Total);
        await email.SendReceiptAsync(order);
    }
}

public sealed class JobWithPaidAt(ShopDb db, IPayments payments, IEmailSender email)
{
    public async Task CompleteAsync(int orderId)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        if (order.PaidAt is null)
        {
            await payments.ChargeAsync(order.CustomerId, order.Total);
            order.PaidAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        await email.SendReceiptAsync(order);
    }
}

public sealed class JobWithLock(ShopDb db, IPayments payments, IEmailSender email)
{
    [DisableConcurrentExecution(60)]
    public async Task CompleteAsync(int orderId)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        await payments.ChargeAsync(order.CustomerId, order.Total);
        await email.SendReceiptAsync(order);
    }
}

public sealed class JobWithTransaction(ShopDb db, IPayments payments, IEmailSender email)
{
    public async Task CompleteAsync(int orderId)
    {
        using var transaction = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        await payments.ChargeAsync(order.CustomerId, order.Total);
        await email.SendReceiptAsync(order);
        transaction.Complete();
    }
}

// --- snippet types ---
public class PaymentJob(ShopDb db, IPayments payments, IEmailSender email)
{
    public async Task CompleteAsync(int orderId)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        await payments.ChargeAsync(order.CustomerId, order.Total);
        await email.SendReceiptAsync(order);
    }
}
