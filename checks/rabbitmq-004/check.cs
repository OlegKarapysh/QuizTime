#:package RabbitMQ.Client@7.3.1
#:package Testcontainers.RabbitMq@4.17.0
#:property PublishAot=false

// Check for rabbitmq-004 (marked answer: a). Needs Docker.
// Publishes with the question's code, and with the change of each option to a durable classic queue of its own. Then it
// restarts the RabbitMQ 4.2 server and counts the messages. The question's queue must hold its message before the
// restart, and exist without it afterwards. An option matches if its message is still there. As a control, a quorum
// queue must keep a message that isn't persistent.

using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Testcontainers.RabbitMq;

const string marked = "a";

await using var broker = new RabbitMqBuilder("rabbitmq:4.2-alpine").Build();
await broker.StartAsync();
var body = "{}"u8.ToArray();
var before = new Dictionary<string, uint>();

await using (var connection = await new ConnectionFactory { Uri = new Uri(broker.GetConnectionString()) }.CreateConnectionAsync())
await using (var channel = await connection.CreateChannelAsync())
await using (var confirming = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true)))
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this block.
// --- snippet statements ---
await channel.QueueDeclareAsync("billing", durable: true, exclusive: false, autoDelete: false);
await channel.BasicPublishAsync(exchange: "", routingKey: "billing", body: body);
// --- end snippet statements ---
#pragma warning restore format

    foreach (var option in new[] { "a", "b", "c", "d" }) await channel.QueueDeclareAsync(option, durable: true, exclusive: false, autoDelete: false);
    await channel.BasicPublishAsync(exchange: "", routingKey: "a", mandatory: false, basicProperties: new BasicProperties { Persistent = true }, body: body);
    await channel.BasicPublishAsync(exchange: "", routingKey: "b", mandatory: true, body: body);
    await channel.ExchangeDeclareAsync("payments", ExchangeType.Direct, durable: true);
    await channel.QueueBindAsync("c", "payments", "c");
    await channel.BasicPublishAsync(exchange: "payments", routingKey: "c", body: body);
    await confirming.BasicPublishAsync(exchange: "", routingKey: "d", body: body);

    await channel.QueueDeclareAsync("quorum", durable: true, exclusive: false, autoDelete: false, new Dictionary<string, object?> { ["x-queue-type"] = "quorum" });
    await confirming.BasicPublishAsync(exchange: "", routingKey: "quorum", body: body);

    await Task.Delay(1000);
    foreach (var queue in new[] { "billing", "a", "b", "c", "d", "quorum" }) before[queue] = await channel.MessageCountAsync(queue);
}

await broker.StopAsync();
await broker.StartAsync();

var after = new Dictionary<string, uint>();
await using (var connection = await ConnectAsync())
await using (var channel = await connection.CreateChannelAsync())
{
    // Throws if a queue is gone.
    foreach (var queue in before.Keys) after[queue] = await channel.MessageCountAsync(queue);
}

var controls = before.Values.All(messages => messages == 1) && after["billing"] == 0 && after["quorum"] == 1;
var observed = "messages before and after the restart: " + string.Join("; ", before.Keys.Select(queue => $"{queue}: {before[queue]}, {after[queue]}"));
var matching = after.Where(queue => controls && queue.Key.Length == 1 && queue.Value == 1).Select(queue => queue.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rabbitmq-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rabbitmq-004: {observed}; only option {marked} matches");
return 0;

async Task<IConnection> ConnectAsync()
{
    // The mapped port changes with the restart, and the server needs a few seconds.
    var factory = new ConnectionFactory { Uri = new Uri(broker.GetConnectionString()) };
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            return await factory.CreateConnectionAsync();
        }
        catch (BrokerUnreachableException) when (attempt < 60)
        {
            await Task.Delay(1000);
        }
    }
}
