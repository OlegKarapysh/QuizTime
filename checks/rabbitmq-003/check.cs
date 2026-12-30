#:package Microsoft.Extensions.Diagnostics.Testing@10.11.1
#:package RabbitMQ.Client@7.3.1
#:package Testcontainers.RabbitMq@4.17.0
#:property PublishAot=false

// Check for rabbitmq-003 (marked answer: b). Needs Docker.
// Sends one message with broken JSON to a worker with the question's code, and to one worker per option, each with a
// classic queue of its own in RabbitMQ 4.2. After a second, it counts the failures and looks for the message in the
// queue and in the dead-letter queue. The question's worker must fail more than 100 times. An option matches if its
// worker fails once and the message is still there. As a control, the message must be gone with `requeue: false` alone.

using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Testcontainers.RabbitMq;

const string marked = "b";

await using var broker = new RabbitMqBuilder("rabbitmq:4.2-alpine").Build();
await broker.StartAsync();
await using var connection = await new ConnectionFactory { Uri = new Uri(broker.GetConnectionString()) }.CreateConnectionAsync();
await using var admin = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));

var question = await FailAsync("question", Question);
var withoutExchange = await FailAsync("without-exchange", (c, k, l) => OnError(c, k, l, d => c.BasicNackAsync(d.DeliveryTag, multiple: false, requeue: false)));
var results = new Dictionary<string, (int Failures, uint Kept)>
{
    ["a"] = await FailAsync("a", Question, prefetchCount: 1),
    ["b"] = await FailAsync("b", (c, k, l) => OnError(c, k, l, d => c.BasicNackAsync(d.DeliveryTag, multiple: false, requeue: false)), deadLetter: true),
    ["c"] = await FailAsync("c", (c, k, l) => OnError(c, k, l, d => c.BasicRejectAsync(d.DeliveryTag, requeue: true))),
    ["d"] = await FailAsync("d", (c, k, l) => OnError(c, k, l, d => c.BasicAckAsync(d.DeliveryTag, multiple: false))),
};

var controls = question.Failures > 100 && withoutExchange == (1, 0u);
var observed = $"the question's code: {Describe(question)}; requeue: false alone: {Describe(withoutExchange)}; " + string.Join("; ", results.Select(r => $"{r.Key}: {Describe(r.Value)}"));
var matching = results.Where(r => controls && r.Value == (1, 1u)).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rabbitmq-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rabbitmq-003: {observed}; only option {marked} matches");
return 0;

static string Describe((int Failures, uint Kept) result) =>
    $"{(result.Failures > 100 ? "more than 100 failures" : $"{result.Failures} failure")}, {(result.Kept == 1 ? "kept" : "gone")}";

async Task<(int Failures, uint Kept)> FailAsync(
    string queue, Action<IChannel, AsyncEventingBasicConsumer, ILogger> handle, ushort prefetchCount = 0, bool deadLetter = false)
{
    var arguments = new Dictionary<string, object?>();
    if (deadLetter)
    {
        await admin.ExchangeDeclareAsync("failed", ExchangeType.Fanout, durable: true);
        await admin.QueueDeclareAsync("failed-messages", durable: true, exclusive: false, autoDelete: false);
        await admin.QueueBindAsync("failed-messages", "failed", "");
        arguments["x-dead-letter-exchange"] = "failed";
    }

    await admin.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments);
    await admin.BasicPublishAsync("", queue, "{ \"orderId\": "u8.ToArray());

    var logger = new FakeLogger();
    await using (var channel = await connection.CreateChannelAsync())
    {
        if (prefetchCount > 0) await channel.BasicQosAsync(prefetchSize: 0, prefetchCount, global: false);
        var consumer = new AsyncEventingBasicConsumer(channel);
        handle(channel, consumer, logger);
        await channel.BasicConsumeAsync(queue, autoAck: false, consumer);
        await Task.Delay(1000);
    }

    await Task.Delay(500);
    var kept = await admin.MessageCountAsync(queue) + (deadLetter ? await admin.MessageCountAsync("failed-messages") : 0);
    return (logger.Collector.GetSnapshot().Count(record => record.Message == "Message failed"), kept);
}

static Task HandleAsync(OrderPaid message) => Task.CompletedTask;

static void OnError(IChannel channel, AsyncEventingBasicConsumer consumer, ILogger logger, Func<BasicDeliverEventArgs, ValueTask> settle) =>
    consumer.ReceivedAsync += async (_, delivery) =>
    {
        try
        {
            await HandleAsync(JsonSerializer.Deserialize<OrderPaid>(delivery.Body.Span)!);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Message failed");
            await settle(delivery);
        }
    };

static void Question(IChannel channel, AsyncEventingBasicConsumer consumer, ILogger logger)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
consumer.ReceivedAsync += async (_, delivery) =>
{
    try
    {
        await HandleAsync(JsonSerializer.Deserialize<OrderPaid>(delivery.Body.Span)!);
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
    }
    catch (Exception exception)
    {
        logger.LogError(exception, "Message failed");
        await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true);
    }
};
// --- end snippet statements ---
#pragma warning restore format
}

sealed record OrderPaid(int OrderId);
