#:sdk Microsoft.NET.Sdk.Web
#:package Grpc.AspNetCore.Server@2.76.0
#:package Grpc.Net.Client@2.76.0
#:property PublishAot=false

// Check for grpc-001 (marked answer: d).
// Calls a gRPC service on Kestrel that accepts the call and hangs, with the question's code and with each option's
// change, and watches each call for 6 seconds. The question's call must still wait then. An option matches if its
// call fails after two seconds. The client and the service base are written by hand in place of the generated ones.

using System.Diagnostics;
using System.Net;
using System.Text;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Configuration;
using Microsoft.AspNetCore.Server.Kestrel.Core;

const string marked = "d";

const int id = 7;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
builder.Services.AddGrpc();
var app = builder.Build();
app.MapGrpcService<StockService>();
await app.StartAsync();

var request = new StockRequest { ProductId = id };
var retry = new ServiceConfig
{
    MethodConfigs =
    {
        new MethodConfig
        {
            Names = { MethodName.Default },
            RetryPolicy = new RetryPolicy
            {
                MaxAttempts = 2,
                InitialBackoff = TimeSpan.FromSeconds(1),
                MaxBackoff = TimeSpan.FromSeconds(1),
                BackoffMultiplier = 1,
                RetryableStatusCodes = { StatusCode.Unavailable },
            },
        },
    },
};
var pings = new SocketsHttpHandler { KeepAlivePingDelay = TimeSpan.FromSeconds(1), KeepAlivePingTimeout = TimeSpan.FromSeconds(2) };

// All calls hang at the same time, and each one is watched for 6 seconds.
var today = WatchAsync(new GrpcChannelOptions(), GetStockAsync);
var calls = new Dictionary<string, Task<string>>
{
    ["a"] = WatchAsync(new GrpcChannelOptions { ServiceConfig = retry }, GetStockAsync),
    ["b"] = WatchAsync(new GrpcChannelOptions { HttpHandler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(2) } }, GetStockAsync),
    ["c"] = WatchAsync(new GrpcChannelOptions { HttpHandler = pings }, GetStockAsync),
    ["d"] = WatchAsync(new GrpcChannelOptions(), client => client.GetStockAsync(request, deadline: DateTime.UtcNow.AddSeconds(2)).ResponseAsync),
};
await Task.WhenAll([today, .. calls.Values]);

var controls = today.Result == "still waiting" && StockService.Started == 5;
var observed = $"after 6 seconds the call is {today.Result} today; "
    + string.Join(", ", calls.OrderBy(c => c.Key).Select(c => $"{c.Key} {c.Value.Result}"));
var options = calls.ToDictionary(c => c.Key, c => c.Value.Result == "DeadlineExceeded after 2 seconds");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL grpc-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS grpc-001: {observed}; only option {marked} matches");
return 0;

async Task<string> WatchAsync(GrpcChannelOptions options, Func<Stock.StockClient, Task<StockReply>> call)
{
    var client = new Stock.StockClient(GrpcChannel.ForAddress(app.Urls.First(), options));
    var watch = Stopwatch.StartNew();
    var reply = call(client);
    if (await Task.WhenAny(reply, Task.Delay(TimeSpan.FromSeconds(6))) != reply) return "still waiting";
    try
    {
        await reply;
        return "answered";
    }
    catch (RpcException exception)
    {
        return $"{exception.StatusCode} after {watch.Elapsed.TotalSeconds:0} seconds";
    }
}

async Task<StockReply> GetStockAsync(Stock.StockClient client)
{
#pragma warning disable format
// --- snippet statements ---
var reply = await client.GetStockAsync(new StockRequest { ProductId = id });
// --- end snippet statements ---
#pragma warning restore format

    return reply;
}

// Accepts the call and hangs.
class StockService : Stock.StockBase
{
    private static int _started;

    public static int Started => _started;

    public override async Task<StockReply> GetStock(StockRequest request, ServerCallContext context)
    {
        Interlocked.Increment(ref _started);
        await Task.Delay(Timeout.Infinite, context.CancellationToken);
        return new StockReply();
    }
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
