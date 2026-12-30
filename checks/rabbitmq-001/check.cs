#:package Microsoft.Extensions.Diagnostics.Testing@10.11.1
#:package RabbitMQ.Client@7.3.1
#:package Testcontainers.RabbitMq@4.17.0
#:property PublishAot=false

// Check for rabbitmq-001 (marked answer: c). Needs Docker.
// Runs the question's code against RabbitMQ 4.2, with the queue `billing` bound with the key `order-created`. It must
// log its line, and the queue must stay empty. Option a needs the message to arrive once a consumer connects, option b
// needs a confirmation while the broker is paused, and option d needs a message that isn't persistent to be lost with
// the right key too. Option c needs the same message to arrive with the right key. As a control, a publish with
// `mandatory: true` must throw.

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Testcontainers.RabbitMq;

const string marked = "c";

await using var broker = new RabbitMqBuilder("rabbitmq:4.2-alpine").Build();
await broker.StartAsync();
await using var connection = await new ConnectionFactory { Uri = new Uri(broker.GetConnectionString()) }.CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));

var logger = new FakeLogger();
var order = new Order(17);
var body = "{}"u8.ToArray();

// --- snippet statements ---
await channel.ExchangeDeclareAsync("orders", ExchangeType.Direct, durable: true);
await channel.BasicPublishAsync("orders", "order.created", body);
logger.LogInformation("Published order {OrderId}", order.Id);
// --- end snippet statements ---

// Declares the queue only now, and then runs the same publish again with the binding in place.
await channel.QueueDeclareAsync("billing", durable: true, exclusive: false, autoDelete: false);
await channel.QueueBindAsync("billing", "orders", "order-created");
await channel.BasicPublishAsync("orders", "order.created", body);
var waiting = await channel.MessageCountAsync("billing");

var received = 0;
var consumer = new AsyncEventingBasicConsumer(channel);
consumer.ReceivedAsync += (_, _) =>
{
    Interlocked.Increment(ref received);
    return Task.CompletedTask;
};
var tag = await channel.BasicConsumeAsync("billing", autoAck: true, consumer);
await Task.Delay(1000);
var receivedWithConsumer = received;
await channel.BasicCancelAsync(tag);

await channel.BasicPublishAsync("orders", "order-created", body);
var waitingWithRightKey = await channel.MessageCountAsync("billing");

var returned = false;
try
{
    await channel.BasicPublishAsync("orders", "order.created", mandatory: true, body: body);
}
catch (PublishReturnException)
{
    returned = true;
}

await broker.PauseAsync();
var publish = channel.BasicPublishAsync("orders", "order.created", body).AsTask();
var confirmedWhilePaused = await Task.WhenAny(publish, Task.Delay(2000)) == publish;
await broker.UnpauseAsync();
await publish.WaitAsync(TimeSpan.FromSeconds(30));

var logged = logger.Collector.LatestRecord.Message;
var controls = logged == "Published order 17" && waiting == 0 && returned;
var matching = new Dictionary<string, bool>
{
    ["a"] = receivedWithConsumer > 0,
    ["b"] = confirmedWhilePaused,
    ["c"] = waiting == 0 && waitingWithRightKey == 1,
    ["d"] = waitingWithRightKey == 0,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"logged '{logged}'; messages in the queue: {waiting}, after a consumer connects: {receivedWithConsumer}, with the right key: {waitingWithRightKey}; " +
    $"confirmed while the broker is paused: {confirmedWhilePaused}; mandatory throws: {returned}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rabbitmq-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rabbitmq-001: {observed}; only option {marked} matches");
return 0;

sealed record Order(int Id);
