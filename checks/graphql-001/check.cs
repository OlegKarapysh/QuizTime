#:sdk Microsoft.NET.Sdk.Web
#:package HotChocolate.AspNetCore@16.8.3
#:package HotChocolate.Data@16.8.3
#:package HotChocolate.Types.Analyzers@16.8.3
#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:property PublishAot=false

// Check for graphql-001 (marked answer: b).
// Runs the question's query on SQLite with 50 orders of 50 customers, once with the question's resolver and once with
// each option's resolver, and counts the SELECT commands that EF Core sends. The question's resolver must need 51, and an
// option matches if it returns the same customers with 2. As a control, the DataLoader of option c gets by with 2 when
// all the orders belong to one customer: then its cache helps.

using System.Collections.Concurrent;
using System.Data.Common;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shop;

const string marked = "b";
const string query = "{ orders { id customer { name } } }";

var question = await CountAsync(schema => schema.AddObjectType<Order>(OrderNode.Initialize));
var options = new Dictionary<string, (int Selects, string Json)>
{
    ["a"] = await CountAsync(schema => schema.AddObjectType<Order>(FindAsyncNode.Initialize)),
    ["b"] = await CountAsync(schema => schema.AddObjectType<Order>(ListLoaderNode.Initialize)),
    ["c"] = await CountAsync(schema => schema.AddObjectType<Order>(OneIdLoaderNode.Initialize)),
    ["d"] = await CountAsync(schema => schema.AddObjectType<Order>(QueryableNode.Initialize)),
};
var oneCustomer = await CountAsync(schema => schema.AddObjectType<Order>(OneIdLoaderNode.Initialize), customers: 1);

var controls = question.Selects == 51 && question.Json.Contains("Customer 50") && oneCustomer.Selects == 2;
var matching = options.Where(o => controls && o.Value.Selects == 2 && o.Value.Json == question.Json).Select(o => o.Key).ToArray();
var observed = $"SQL queries: {question.Selects} with the question's resolver, {string.Join(", ", options.Select(o => $"{o.Key} {o.Value.Selects}"))}; " +
    $"option c with one customer for all orders: {oneCustomer.Selects}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL graphql-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS graphql-001: {observed}; only option {marked} needs 2");
return 0;

static async Task<(int Selects, string Json)> CountAsync(Action<IRequestExecutorBuilder> addResolver, int customers = 50)
{
    // The in-memory database lives as long as this connection; every DbContext opens one of its own.
    await using var connection = new SqliteConnection($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared");
    await connection.OpenAsync();
    var selects = new SelectLog();
    var services = new ServiceCollection();
    services.AddDbContext<ShopContext>(db => db.UseSqlite(connection.ConnectionString).AddInterceptors(selects));
    var schema = services.AddGraphQLServer()
        .AddQueryType<Query>()
        .AddDataLoader<ICustomerByIdDataLoader, CustomerByIdDataLoader>()
        .AddDataLoader<ICustomerByOneIdDataLoader, CustomerByOneIdDataLoader>();
    addResolver(schema);

    await using var provider = services.BuildServiceProvider();
    await using (var scope = provider.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
        await db.Database.EnsureCreatedAsync();
        db.Customers.AddRange(Enumerable.Range(1, customers).Select(id => new Customer { Id = id, Name = $"Customer {id}" }));
        db.Orders.AddRange(Enumerable.Range(1, 50).Select(id => new Order { Id = id, CustomerId = Math.Min(id, customers) }));
        await db.SaveChangesAsync();
    }

    selects.Commands.Clear();
    var json = (await provider.ExecuteRequestAsync(query)).ToJson();
    return (selects.Commands.Count, json);
}

// The source generator of Hot Chocolate needs its types in a namespace.
namespace Shop
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this namespace.
// --- snippet statements ---
[ObjectType<Order>]
public static partial class OrderNode
{
    public static Task<Customer?> GetCustomerAsync(
        [Parent] Order order, ShopContext db, CancellationToken ct)
        => db.Customers.FirstOrDefaultAsync(c => c.Id == order.CustomerId, ct);
}
// --- end snippet statements ---
#pragma warning restore format

    [ObjectType<Order>]
    public static partial class FindAsyncNode
    {
        public static async Task<Customer?> GetCustomerAsync([Parent] Order order, ShopContext db, CancellationToken ct)
            => await db.Customers.FindAsync([order.CustomerId], ct);
    }

    [ObjectType<Order>]
    public static partial class ListLoaderNode
    {
        public static Task<Customer?> GetCustomerAsync([Parent] Order order, ICustomerByIdDataLoader customerById, CancellationToken ct)
            => customerById.LoadAsync(order.CustomerId, ct);
    }

    [ObjectType<Order>]
    public static partial class OneIdLoaderNode
    {
        public static Task<Customer?> GetCustomerAsync([Parent] Order order, ICustomerByOneIdDataLoader customerById, CancellationToken ct)
            => customerById.LoadAsync(order.CustomerId, ct);
    }

    [ObjectType<Order>]
    public static partial class QueryableNode
    {
        [UseFirstOrDefault]
        public static IQueryable<Customer> GetCustomer([Parent] Order order, ShopContext db)
            => db.Customers.Where(c => c.Id == order.CustomerId);
    }

    public static class CustomerDataLoaders
    {
        [DataLoader]
        public static Task<Dictionary<int, Customer>> GetCustomerByIdAsync(IReadOnlyList<int> ids, ShopContext db, CancellationToken ct)
            => db.Customers.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

        [DataLoader]
        public static Task<Customer?> GetCustomerByOneIdAsync(int id, ShopContext db, CancellationToken ct)
            => db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    public class Query
    {
        public Task<List<Order>> GetOrdersAsync(ShopContext db, CancellationToken ct) => db.Orders.OrderBy(o => o.Id).ToListAsync(ct);
    }

    public class Order
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
    }

    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
    {
        public DbSet<Order> Orders => Set<Order>();
        public DbSet<Customer> Customers => Set<Customer>();
    }
}

/// <summary>Keeps the text of every command that reads rows. Resolvers run at the same time, so it must be thread-safe.</summary>
sealed class SelectLog : DbCommandInterceptor
{
    public ConcurrentQueue<string> Commands { get; } = new();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Enqueue(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Enqueue(command.CommandText);
        return result;
    }
}
