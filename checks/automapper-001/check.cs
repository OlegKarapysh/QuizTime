#:package AutoMapper@17.0.0
#:package Microsoft.EntityFrameworkCore.Sqlite@10.0.16
#:package Microsoft.Extensions.Logging.Console@10.0.16
#:package Npgsql.EntityFrameworkCore.PostgreSQL@10.0.4
#:property PublishAot=false

// Check for automapper-001 (marked answer: c).
// Runs the question's code on SQLite and keeps the SQL: it must read the long text, no customer, and give no name.
// Then it runs the code once per option, with that option's change. An option matches only if the names are there and
// the SQL reads neither the text nor the other columns of the customer. As a control, the SQL that Npgsql makes for
// PostgreSQL with the marked option's change must read the same three columns. ProjectTo must not run a custom
// resolver or AfterMap, as the explanation says.

using AutoMapper;
using AutoMapper.QueryableExtensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

const string marked = "c";

using var loggerFactory = LoggerFactory.Create(logging => logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace));
var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Order, OrderDto>(), loggerFactory).CreateMapper();
var projectionMapper = new MapperConfiguration(cfg => cfg.CreateProjection<Order, OrderDto>(), loggerFactory).CreateMapper();

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var log = new List<string>();
await using (var setup = CreateContext())
{
    await setup.Database.EnsureCreatedAsync();
    setup.Orders.Add(new Order { Status = "open", Total = 5, Notes = "a long text", Customer = new Customer { Name = "Ada", Email = "ada@shop.test" } });
    setup.Orders.Add(new Order { Status = "closed", Total = 7, Notes = "a long text", Customer = new Customer { Name = "Bob", Email = "bob@shop.test" } });
    await setup.SaveChangesAsync();
}

var question = await RunAsync(async db =>
{
#pragma warning disable format
// --- snippet statements ---
// The profile has one line for orders: CreateMap<Order, OrderDto>();
var orders = await db.Orders
    .Where(o => o.Status == "open")
    .ToListAsync();
var result = mapper.Map<List<OrderDto>>(orders);
// --- end snippet statements ---
#pragma warning restore format
    return result;
});
var options = new Dictionary<string, Result>
{
    ["a"] = await RunAsync(async db =>
        mapper.Map<List<OrderDto>>(await db.Orders.Where(o => o.Status == "open").Include(o => o.Customer).ToListAsync())),
    ["b"] = await RunAsync(async db =>
        projectionMapper.Map<List<OrderDto>>(await db.Orders.Where(o => o.Status == "open").ToListAsync())),
    ["c"] = await RunAsync(db =>
        db.Orders.Where(o => o.Status == "open").ProjectTo<OrderDto>(mapper.ConfigurationProvider).ToListAsync()),
    ["d"] = await RunAsync(db =>
        db.Orders.Where(o => o.Status == "open").Select(o => mapper.Map<OrderDto>(o)).ToListAsync()),
};
string postgresSql;
await using (var db = new ShopDb(new DbContextOptionsBuilder<ShopDb>().UseNpgsql("Host=not-used").Options))
    postgresSql = db.Orders.Where(o => o.Status == "open").ProjectTo<OrderDto>(mapper.ConfigurationProvider).ToQueryString();

var unsupported = new MapperConfiguration(cfg => cfg.CreateMap<Order, EditableOrderDto>()
    .ForMember(dto => dto.Total, member => member.MapFrom<DoubleTotal>())
    .AfterMap((_, dto) => dto.Id = -1), loggerFactory).CreateMapper();
var mapRuns = unsupported.Map<EditableOrderDto>(new Order { Id = 1, Status = "open", Total = 5, Notes = "" });
EditableOrderDto projectToRuns;
await using (var db = CreateContext())
    projectToRuns = db.Orders.Where(o => o.Status == "open").ProjectTo<EditableOrderDto>(unsupported.ConfigurationProvider).Single();

var controls = question is { Outcome: "5, no name", Columns: "Id, CustomerId, Notes, Status, Total" }
    && Columns(postgresSql) == "Id, Total, Name"
    && mapRuns is { Id: -1, Total: 10 } && projectToRuns is { Id: > 0, Total: 5 };
var matching = options.Where(o => controls && o.Value is { Outcome: "5, Ada", Columns: "Id, Total, Name" }).Select(o => o.Key).ToArray();
var observed = $"the question's code: {question}; {string.Join("; ", options.Select(o => $"{o.Key}: {o.Value}"))}; on PostgreSQL, c reads [{Columns(postgresSql)}]; "
    + $"total with a resolver that doubles it: Map {mapRuns.Total:0}, ProjectTo {projectToRuns.Total:0}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL automapper-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS automapper-001: {observed}; only option {marked} matches");
return 0;

async Task<Result> RunAsync(Func<ShopDb, Task<List<OrderDto>>> code)
{
    await using var db = CreateContext();
    log.Clear();
    string outcome;
    try
    {
        var order = (await code(db)).Single();
        outcome = $"{order.Total:0}, {order.CustomerName ?? "no name"}";
    }
    catch (AutoMapperConfigurationException e)
    {
        outcome = e.Message;
    }

    return new Result(outcome, Columns(log.Single()));
}

// The columns between SELECT and FROM, without quotes and table names.
static string Columns(string sql)
{
    var start = sql.IndexOf("SELECT ", StringComparison.Ordinal) + "SELECT ".Length;
    var list = sql[start..sql.IndexOf("FROM", start, StringComparison.Ordinal)].Replace("\"", "");
    return string.Join(", ", list.Split(',').Select(column => column.Trim()).Select(column => column[(column.IndexOf('.') + 1)..]));
}

ShopDb CreateContext() => new(new DbContextOptionsBuilder<ShopDb>()
    .UseSqlite(connection)
    .LogTo(log.Add, [RelationalEventId.CommandExecuted])
    .Options);

record Result(string Outcome, string Columns)
{
    public override string ToString() => $"[{Outcome}] from [{Columns}]";
}

class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

class Order
{
    public int Id { get; set; }
    public required string Status { get; set; }
    public decimal Total { get; set; }
    public required string Notes { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
}

class Customer
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
}

class EditableOrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}

class DoubleTotal : IValueResolver<Order, EditableOrderDto, decimal>
{
    public decimal Resolve(Order source, EditableOrderDto destination, decimal member, ResolutionContext context) => source.Total * 2;
}

// --- snippet types ---
public record OrderDto(int Id, decimal Total, string? CustomerName);
