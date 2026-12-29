#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:property PublishAot=false

// Check for cqrs-mediator-001 (marked answer: d).
// Runs the question's endpoints on Kestrel. The background service waits for a signal before it reads the channel, so
// the order of the steps is fixed: POST, look at the database and the channel, GET, signal, GET. Option a needs the
// order to be missing in the database after the POST, option b needs the handler to be still running then (no event in
// the channel), option c needs the event to be lost, and option d needs a view that is there once the service has run.

using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

const string marked = "d";

var database = Path.Combine(Path.GetTempPath(), $"cqrs-mediator-001-{Guid.NewGuid():N}.db");
try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddDbContext<ShopDb>(o => o.UseSqlite($"Data Source={database};Pooling=False"));
    builder.Services.AddSingleton(Channel.CreateUnbounded<OrderPlaced>());
    builder.Services.AddSingleton<Signals>();
    builder.Services.AddHostedService<OrderViewUpdater>();
    await using var app = builder.Build();

#pragma warning disable format
// --- snippet statements ---
app.MapPost("/orders", async (NewOrder request, ShopDb db, Channel<OrderPlaced> events) =>
{
    var order = new Order { Address = request.Address };
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    await events.Writer.WriteAsync(new OrderPlaced(order.Id));
    return Results.Created($"/orders/{order.Id}", null);
});

app.MapGet("/orders/{id:int}", async (int id, ShopDb db) =>
    await db.OrderViews.FindAsync(id) is { } view ? Results.Ok(view) : Results.NotFound());
// --- end snippet statements ---
#pragma warning restore format

    await using (var scope = app.Services.CreateAsyncScope())
        await scope.ServiceProvider.GetRequiredService<ShopDb>().Database.EnsureCreatedAsync();
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    var signals = app.Services.GetRequiredService<Signals>();

    using var created = await client.PostAsJsonAsync("/orders", new NewOrder("Main Street 1"));
    var orderSaved = await CountOrdersAsync() == 1;
    var eventInChannel = app.Services.GetRequiredService<Channel<OrderPlaced>>().Reader.Count == 1;
    using var before = await client.GetAsync(created.Headers.Location);
    signals.MayRead.SetResult();
    var viewWritten = await Task.WhenAny(signals.ViewWritten.Task, Task.Delay(TimeSpan.FromSeconds(20))) == signals.ViewWritten.Task;
    using var after = await client.GetAsync(created.Headers.Location);
    await app.StopAsync();

    var controls = (int)created.StatusCode == 201 && (int)before.StatusCode == 404;
    var observed = $"POST {(int)created.StatusCode}, then the order is saved: {orderSaved}, the event is in the channel: {eventInChannel}; "
        + $"GET before the service has run {(int)before.StatusCode}, afterwards {(int)after.StatusCode}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = !orderSaved,
        ["b"] = !eventInChannel,
        ["c"] = !viewWritten,
        ["d"] = orderSaved && viewWritten && (int)after.StatusCode == 200,
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL cqrs-mediator-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS cqrs-mediator-001: {observed}; only option {marked} matches");
    return 0;

    async Task<int> CountOrdersAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ShopDb>().Orders.CountAsync();
    }
}
finally
{
    File.Delete(database);
}

class Signals
{
    public TaskCompletionSource MayRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource ViewWritten { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

class OrderViewUpdater(IServiceScopeFactory scopes, Channel<OrderPlaced> events, Signals signals) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await signals.MayRead.Task.WaitAsync(stoppingToken);
        await foreach (var placed in events.Reader.ReadAllAsync(stoppingToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
            var order = await db.Orders.SingleAsync(o => o.Id == placed.OrderId, stoppingToken);
            db.OrderViews.Add(new OrderView { Id = order.Id, Text = $"Order {order.Id} to {order.Address}" });
            await db.SaveChangesAsync(stoppingToken);
            signals.ViewWritten.TrySetResult();
        }
    }
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderView> OrderViews => Set<OrderView>();
}

class Order
{
    public int Id { get; set; }
    public required string Address { get; set; }
}

class OrderView
{
    [System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.None)]
    public int Id { get; set; }
    public required string Text { get; set; }
}

record NewOrder(string Address);

record OrderPlaced(int OrderId);
