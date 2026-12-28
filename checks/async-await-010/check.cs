// Check for async-await-010 (marked answer: b).
// Runs the question's method unchanged on an empty unbounded channel and writes order 17 one second later. Observes
// what it prints, or the exception, or that it doesn't finish within 30 seconds. Passes only if exactly one option
// matches. Two controls: an order that is already buffered prints (the explanation's "passes a quick test"), and the
// fixed version, which keeps the Task, prints the order in the question's scenario.

using System.Threading.Channels;

const string marked = "b";

var slow = await ObserveAsync(ProcessNextAsync, buffered: false);
var buffered = await ObserveAsync(ProcessNextAsync, buffered: true);
var fixedCode = await ObserveAsync(FixedAsync, buffered: false);
var observed = $"empty channel: {slow}; already buffered: {buffered}; keeping the Task: {fixedCode}";
if (buffered != "Order 17" || fixedCode != "Order 17")
{
    Console.Error.WriteLine($"FAIL async-await-010: {observed}; expected both controls to print Order 17");
    return 1;
}

var options = new Dictionary<string, bool>
{
    ["a"] = slow == "Order 17",
    ["b"] = slow.StartsWith("InvalidOperationException") && slow.Contains("already consumed"),
    ["c"] = slow == "never completed",
    ["d"] = slow == "Idle",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL async-await-010: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS async-await-010: {observed}; only option {marked} matches");
return 0;

static async Task<string> ObserveAsync(Func<Channel<Order>, Task> process, bool buffered)
{
    var stdout = Console.Out;
    var output = new StringWriter();
    Console.SetOut(output);
    try
    {
        var queue = Channel.CreateUnbounded<Order>();
        if (buffered) queue.Writer.TryWrite(new Order(17));
        var run = process(queue);
        await Task.Delay(TimeSpan.FromSeconds(1));
        if (!buffered) queue.Writer.TryWrite(new Order(17));
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) != run) return "never completed";
        await run;
        return output.ToString().Trim();
    }
    catch (Exception e)
    {
        return $"{e.GetType().Name}: {e.Message}";
    }
    finally
    {
        Console.SetOut(stdout);
    }
}

static async Task FixedAsync(Channel<Order> queue)
{
    var next = queue.Reader.ReadAsync().AsTask();
    if (await Task.WhenAny(next, Task.Delay(TimeSpan.FromSeconds(5))) != next) return;
    Console.WriteLine($"Order {(await next).Id}");
}

// --- snippet statements ---
async Task ProcessNextAsync(Channel<Order> queue)
{
    ValueTask<Order> next = queue.Reader.ReadAsync();
    Task timeout = Task.Delay(TimeSpan.FromSeconds(5));

    if (await Task.WhenAny(next.AsTask(), timeout) == timeout)
    {
        Console.WriteLine("Idle");
        return;
    }

    Order order = await next;
    Console.WriteLine($"Order {order.Id}");
}
// --- end snippet statements ---

record Order(int Id);
