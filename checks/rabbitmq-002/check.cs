#:package RabbitMQ.Client@7.3.1
#:package Testcontainers.RabbitMq@4.17.0
#:property PublishAot=false

// Check for rabbitmq-002 (marked answer: d). Needs Docker.
// Puts 500 messages into a classic queue of RabbitMQ 4.2, starts a worker with the question's code, and then a second
// one on its own connection. The second worker must get nothing. Option d needs the queue to be empty before the first
// worker has acknowledged more than two messages, and option b needs the opposite. Options a and c need the second worker
// to get nothing with a prefetch count of 10 either. As controls, two waiting workers must share new messages, and the
// messages of a worker that disconnects must return to the queue.

using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Testcontainers.RabbitMq;

const string marked = "d";

await using var broker = new RabbitMqBuilder("rabbitmq:4.2-alpine").Build();
await broker.StartAsync();
var factory = new ConnectionFactory { Uri = new Uri(broker.GetConnectionString()) };
await using var connection = await factory.CreateConnectionAsync();
await using var admin = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
await admin.QueueDeclareAsync("invoices", durable: true, exclusive: false, autoDelete: false);

await PublishAsync(500);
var first = await StartWorkerAsync(prefetchCount: 0);
await Task.Delay(1000);
var second = await StartWorkerAsync(prefetchCount: 0);
await Task.Delay(2000);
var (waiting, firstCreated, secondCreated) = (await admin.MessageCountAsync("invoices"), first.Created, second.Created);

await second.DisposeAsync();
await first.DisposeAsync();
var returned = await WaitForMessagesAsync(400);

first = await StartWorkerAsync(prefetchCount: 10);
await Task.Delay(1000);
second = await StartWorkerAsync(prefetchCount: 10);
await Task.Delay(1000);
var (waitingWithLimit, secondCreatedWithLimit) = (await admin.MessageCountAsync("invoices"), second.Created);
await second.DisposeAsync();
await first.DisposeAsync();

await WaitForMessagesAsync(400);
await admin.QueuePurgeAsync("invoices");
first = await StartWorkerAsync(prefetchCount: 0);
second = await StartWorkerAsync(prefetchCount: 0);
await PublishAsync(2);
await Task.Delay(500);
var shared = (first.Created, second.Created) == (1, 1);
await second.DisposeAsync();
await first.DisposeAsync();

var controls = secondCreated == 0 && returned && shared;
var matching = new Dictionary<string, bool>
{
    ["a"] = secondCreatedWithLimit == 0,
    ["b"] = waiting > 0,
    ["c"] = secondCreatedWithLimit == 0,
    ["d"] = waiting == 0 && firstCreated <= 3,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"3 seconds after the start, 500 messages: {waiting} wait in the queue, the first worker has begun {firstCreated} and the second {secondCreated}; " +
    $"with a prefetch count of 10, {waitingWithLimit} wait and the second has begun {secondCreatedWithLimit}; " +
    $"messages return when a worker disconnects: {returned}; waiting workers share new messages: {shared}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rabbitmq-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rabbitmq-002: {observed}; only option {marked} matches");
return 0;

async Task PublishAsync(int messages)
{
    for (var number = 0; number < messages; number++) await admin.BasicPublishAsync("", "invoices", "{}"u8.ToArray());
}

async Task<bool> WaitForMessagesAsync(int messages)
{
    for (var attempt = 0; attempt < 100; attempt++)
    {
        if (await admin.MessageCountAsync("invoices") >= messages) return true;
        await Task.Delay(100);
    }

    return false;
}

async Task<Worker> StartWorkerAsync(ushort prefetchCount)
{
    var worker = new Worker(await factory.CreateConnectionAsync());
    var channel = await worker.Connection.CreateChannelAsync();
    if (prefetchCount > 0) await channel.BasicQosAsync(prefetchSize: 0, prefetchCount, global: false);
    await QuestionAsync(channel, worker.CreateInvoiceAsync);
    return worker;
}

static async Task QuestionAsync(IChannel channel, Func<ReadOnlyMemory<byte>, Task> CreateInvoiceAsync)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var consumer = new AsyncEventingBasicConsumer(channel);
consumer.ReceivedAsync += async (_, delivery) =>
{
    await CreateInvoiceAsync(delivery.Body);
    await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
};
await channel.BasicConsumeAsync("invoices", autoAck: false, consumer);
// --- end snippet statements ---
#pragma warning restore format
}

// Creating an invoice takes 2 seconds. A worker that stops leaves its messages unacknowledged.
sealed class Worker(IConnection connection) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private int _created;

    public IConnection Connection => connection;

    public int Created => _created;

    public async Task CreateInvoiceAsync(ReadOnlyMemory<byte> body)
    {
        _stop.Token.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _created);
        await Task.Delay(2000, _stop.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await connection.DisposeAsync();
    }
}
