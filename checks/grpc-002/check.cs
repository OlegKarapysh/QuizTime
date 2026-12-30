#:sdk Microsoft.NET.Sdk.Web
#:package Grpc.AspNetCore.Server@2.76.0
#:package Grpc.Net.Client@2.76.0
#:property PublishAot=false

// Check for grpc-002 (marked answer: c).
// Calls the question's service on Kestrel for a product that doesn't exist; the client must get the quoted status and
// text. Then it does the same with each option's change. An option matches if the client gets the status NotFound.
// With detailed errors the text must name the exception, although the status stays the same.

using System.Net;
using System.Text;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Server.Kestrel.Core;

const string marked = "c";

var today = await CallAsync<StockService>();
var results = new Dictionary<string, Status>
{
    ["a"] = await CallAsync<StockService>(exceptionHandler: true),
    ["b"] = await CallAsync<StockService>(detailedErrors: true),
    ["c"] = await CallAsync<RpcExceptionService>(),
    ["d"] = await CallAsync<HttpExceptionService>(),
};

var controls = today is { StatusCode: StatusCode.Unknown, Detail: "Exception was thrown by handler." }
    && results["b"].Detail.Contains(nameof(KeyNotFoundException));
var observed = $"today {today.StatusCode}; " + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value.StatusCode}"))
    + $"; with detailed errors the text is [{results["b"].Detail}]";
var options = results.ToDictionary(r => r.Key, r => r.Value.StatusCode == StatusCode.NotFound);
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL grpc-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS grpc-002: {observed}; only option {marked} matches");
return 0;

async Task<Status> CallAsync<TService>(bool detailedErrors = false, bool exceptionHandler = false)
    where TService : Stock.StockBase
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
    builder.Services.AddGrpc(o => o.EnableDetailedErrors = detailedErrors);
    builder.Services.AddSingleton<ShopContext>();
    await using var app = builder.Build();
    if (exceptionHandler)
    {
        app.UseExceptionHandler(handler => handler.Run(context =>
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            context.Response.StatusCode = exception is KeyNotFoundException ? 404 : 500;
            return Task.CompletedTask;
        }));
    }

    app.MapGrpcService<TService>();
    await app.StartAsync();

    using var channel = GrpcChannel.ForAddress(app.Urls.First());
    try
    {
        await new Stock.StockClient(channel).GetStockAsync(new StockRequest { ProductId = 7 });
        return Status.DefaultSuccess;
    }
    catch (RpcException exception)
    {
        return exception.Status;
    }
}

// Stands in for the database: there is no product 7.
class ShopContext
{
    public StockTable Stock { get; } = new();
}

class StockTable
{
    public ValueTask<StockRow?> FindAsync(int productId) => ValueTask.FromResult<StockRow?>(null);
}

record StockRow(int Count);

class RpcExceptionService : Stock.StockBase
{
    public override Task<StockReply> GetStock(StockRequest request, ServerCallContext context) =>
        throw new RpcException(new Status(StatusCode.NotFound, "No such product"));
}

class HttpExceptionService : Stock.StockBase
{
    public override Task<StockReply> GetStock(StockRequest request, ServerCallContext context) =>
        throw new HttpRequestException("No such product", null, HttpStatusCode.NotFound);
}

record StockRequest
{
    public int ProductId { get; init; }
}

record StockReply
{
    public int Count { get; init; }
}

// What the gRPC tools generate from a .proto file, reduced to one method and with plain text as the message format.
static class Stock
{
    private static readonly Method<StockRequest, StockReply> GetStockMethod = new(
        MethodType.Unary, "shop.Stock", "GetStock",
        Marshallers.Create(r => Write(r.ProductId), bytes => new StockRequest { ProductId = Read(bytes) }),
        Marshallers.Create(r => Write(r.Count), bytes => new StockReply { Count = Read(bytes) }));

    public static void BindService(ServiceBinderBase binder, StockBase? service) =>
        binder.AddMethod(GetStockMethod, service is null ? null : new UnaryServerMethod<StockRequest, StockReply>(service.GetStock));

    private static byte[] Write(int value) => Encoding.UTF8.GetBytes($"{value}");

    private static int Read(byte[] bytes) => int.Parse(Encoding.UTF8.GetString(bytes));

    [BindServiceMethod(typeof(Stock), nameof(BindService))]
    public abstract class StockBase
    {
        public virtual Task<StockReply> GetStock(StockRequest request, ServerCallContext context) =>
            throw new RpcException(new Status(StatusCode.Unimplemented, ""));
    }

    public class StockClient(ChannelBase channel) : ClientBase(channel)
    {
        public AsyncUnaryCall<StockReply> GetStockAsync(
            StockRequest request, Metadata? headers = null, DateTime? deadline = null, CancellationToken cancellationToken = default) =>
            CallInvoker.AsyncUnaryCall(GetStockMethod, null, new CallOptions(headers, deadline, cancellationToken), request);
    }
}

// --- snippet types ---
class StockService(ShopContext db) : Stock.StockBase
{
    public override async Task<StockReply> GetStock(
        StockRequest request, ServerCallContext context)
    {
        var stock = await db.Stock.FindAsync(request.ProductId)
            ?? throw new KeyNotFoundException($"No product {request.ProductId}");

        return new StockReply { Count = stock.Count };
    }
}
