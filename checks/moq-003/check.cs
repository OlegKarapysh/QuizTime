#:package Moq@4.21.0
#:package Microsoft.Extensions.Diagnostics.Testing@10.11.1
#:property PublishAot=false

// Check for moq-003 (marked answer: d).
// Runs the question's test, which must throw the quoted exception, and then the test with each option's change. An
// option matches if its test is green when the payment fails and is logged, and red with a Checkout that logs nothing.

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

const string marked = "d";
const string expected = "Payment of order 17 failed";

var question = "green";
try
{
    await QuestionAsync();
}
catch (NotSupportedException exception)
{
    question = exception.Message.ReplaceLineEndings(" ");
}

var tests = new Dictionary<string, Func<bool, Task<bool>>>
{
    ["a"] = async silent =>
    {
        var logger = new Mock<ILogger<Checkout>> { CallBase = true };
        await PayAsync(logger.Object, silent);
        logger.Verify(l => l.LogError("Payment of order {OrderId} failed", 17), Times.Once);
        return true;
    },
    ["b"] = async silent =>
    {
        var logger = new Mock<Logger<Checkout>>(Mock.Of<ILoggerFactory>(f => f.CreateLogger(It.IsAny<string>()) == Mock.Of<ILogger>()));
        await PayAsync(logger.Object, silent);
        logger.Verify(l => l.LogError("Payment of order {OrderId} failed", 17), Times.Once);
        return true;
    },
    ["c"] = async silent =>
    {
        var logger = new Mock<ILogger<Checkout>>();
        logger.Setup(l => l.LogError("Payment of order {OrderId} failed", 17));
        await PayAsync(logger.Object, silent);
        logger.Verify(l => l.LogError("Payment of order {OrderId} failed", 17), Times.Once);
        return true;
    },
    ["d"] = async silent =>
    {
        var logger = new FakeLogger<Checkout>();
        await PayAsync(logger, silent);
        return logger.Collector.Count == 1 && logger.LatestRecord is { Level: LogLevel.Error, Message: expected };
    },
};
var results = new Dictionary<string, (string Logged, string Silent)>();
foreach (var (option, test) in tests) results[option] = (await ColourAsync(test, false), await ColourAsync(test, true));

var controls = question.Contains("Unsupported expression: l => l.LogError(") && question.Contains("Extension methods");
var observed = $"the question's test: {question}; tests with the entry logged and not logged: "
    + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value.Logged}, {r.Value.Silent}"));
var matching = results.Where(r => controls && r.Value == ("green", "red")).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL moq-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS moq-003: {observed}; only option {marked} matches");
return 0;

static async Task<string> ColourAsync(Func<bool, Task<bool>> test, bool silent)
{
    try
    {
        return await test(silent) ? "green" : "red";
    }
    catch (Exception exception) when (exception is NotSupportedException or MockException)
    {
        return exception.GetType().Name;
    }
}

static Task PayAsync(ILogger<Checkout> logger, bool silent) =>
    silent ? Task.CompletedTask : new Checkout(new BrokenGateway(), logger).PayAsync(orderId: 17);

static async Task QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var logger = new Mock<ILogger<Checkout>>();
var checkout = new Checkout(new BrokenGateway(), logger.Object);

await checkout.PayAsync(orderId: 17);

logger.Verify(l => l.LogError("Payment of order {OrderId} failed", 17), Times.Once);
// --- end snippet statements ---
#pragma warning restore format
}

public class Checkout(IGateway gateway, ILogger<Checkout> logger)
{
    public async Task PayAsync(int orderId)
    {
        try
        {
            await gateway.ChargeAsync(orderId);
        }
        catch (InvalidOperationException)
        {
            logger.LogError("Payment of order {OrderId} failed", orderId);
        }
    }
}

public interface IGateway
{
    Task ChargeAsync(int orderId);
}

public class BrokenGateway : IGateway
{
    public Task ChargeAsync(int orderId) => Task.FromException(new InvalidOperationException("No connection"));
}
