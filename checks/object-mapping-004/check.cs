#:sdk Microsoft.NET.Sdk.Web
#:package Mapster@10.0.16
#:package Microsoft.EntityFrameworkCore.InMemory@10.0.16
#:property PublishAot=false

// Check for object-mapping-004 (marked answer: c).
// Runs the question's API in a process of its own, because the question's request ends it. An order whose customer has
// no orders must be mapped without a problem, so Mapster can compile the mapping of the classes (option d). Then
// `GET /orders/7` must load the order (option b), and end the process with a stack overflow inside the mapping and
// without a logged exception (option c). In a second process, PreserveReference lets the mapping end, so that the JSON
// serializer gets the cycle: it must throw an exception, and the process must go on (option a). In a third one, `Orders`
// is left out of the customer's DTO, and the request must work.

using System.Diagnostics;
using Mapster;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

const string marked = "c";

if (args is [var mode])
{
    await ServeAsync(mode);
    return 0;
}

var runs = await Task.WhenAll(CallAsync("question"), CallAsync("preserve"), CallAsync("without"));
var (question, preserve, without) = (runs[0], runs[1], runs[2]);

var unitTest = new Order { Id = 7, Customer = new Customer { Name = "Ann" } }.Adapt<OrderDto>();

var controls = without is { Order: 200, Ended: false };
var loaded = question.Log.Contains("order loaded");
var overflow = question.Errors.Contains("Stack overflow.");
var inMapping = question.Errors.Contains("lambda_method") && !question.Errors.Contains("System.Text.Json");
var matching = new Dictionary<string, bool>
{
    ["a"] = preserve.Ended || (overflow && !inMapping),
    ["b"] = !loaded,
    ["c"] = question is { Ended: true, Order: 0 } && overflow && inMapping && !question.Log.Contains("logged"),
    ["d"] = unitTest is not { Id: 7, Customer.Name: "Ann" },
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"a customer without orders is mapped: {unitTest.Customer.Name}; GET /orders/7: loaded: {loaded}, {(question.Ended ? "the process ends" : question.Order)}, stack overflow: {overflow}, in the mapping: {inMapping}, "
    + $"exception logged: {question.Log.Contains("logged")}; with PreserveReference: {preserve.Order}, "
    + $"{preserve.Log.Split('\n').FirstOrDefault(line => line.StartsWith("logged"))}, process ended: {preserve.Ended}; without CustomerDto.Orders: {without.Order}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL object-mapping-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS object-mapping-004: {observed}; only option {marked} matches");
return 0;

static async Task ServeAsync(string mode)
{
    var config = TypeAdapterConfig.GlobalSettings;
    if (mode == "preserve") config.Default.PreserveReference(true);
    if (mode == "without") config.NewConfig<Customer, CustomerDto>().Ignore(customer => customer.Orders);

    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.Services.AddDbContext<ShopContext>(options => options.UseInMemoryDatabase("shop"));
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var app = builder.Build();
    app.UseExceptionHandler(errors => errors.Run(context =>
    {
        Console.WriteLine($"logged {context.Features.Get<IExceptionHandlerFeature>()!.Error.GetType().Name}");
        return Task.CompletedTask;
    }));
    app.MapGet("/", () => "up");
    app.MapGet("/orders/7", async (ShopContext db) =>
    {
        var order = await db.Orders.Include(o => o.Customer.Orders).SingleAsync(o => o.Id == 7);
        Console.WriteLine("order loaded");
        return order.Adapt<OrderDto>();
    });
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
        db.Add(new Customer { Id = 1, Name = "Ann", Orders = [new Order { Id = 7 }, new Order { Id = 8 }] });
        await db.SaveChangesAsync();
    }

    await app.StartAsync();
    Console.WriteLine(app.Urls.Single());
    await Console.In.ReadLineAsync();
}

static async Task<(int Order, bool Ended, string Log, string Errors)> CallAsync(string mode)
{
    using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [mode])
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    })!;
    var errors = process.StandardError.ReadToEndAsync();
    using var http = new HttpClient { BaseAddress = new Uri((await process.StandardOutput.ReadLineAsync())!) };
    var log = process.StandardOutput.ReadToEndAsync();
    var order = 0;
    var ended = false;
    try
    {
        order = (int)(await http.GetAsync("/orders/7")).StatusCode;
        // The process still answers, and it ends only when it's told to.
        ended = (await http.GetAsync("/")).StatusCode != System.Net.HttpStatusCode.OK;
        await process.StandardInput.WriteLineAsync();
    }
    catch (HttpRequestException)
    {
        ended = true;
    }

    await process.WaitForExitAsync();
    return (order, ended && process.ExitCode != 0, await log, await errors);
}

sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

// --- snippet types ---
public class Order
{
    public int Id { get; set; }
    public Customer Customer { get; set; } = null!;
}

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Order> Orders { get; set; } = [];
}

public class OrderDto
{
    public int Id { get; set; }
    public CustomerDto Customer { get; set; } = null!;
}

public class CustomerDto
{
    public string Name { get; set; } = "";
    public List<OrderDto> Orders { get; set; } = [];
}
