#:package Serilog@4.4.2
#:package Serilog.Formatting.Compact@3.0.0
#:property PublishAot=false

// Check for serilog-003 (marked answer: d).
// Logs the question's line and one line for each option, and writes the events as JSON, as a log server would store
// them. The question's event must hold the name of the class as a string. An option matches if the JSON has a number
// at Order.Total.

using System.Text.Json;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Shop.Orders;

const string marked = "d";

var server = new JsonSink();
Log.Logger = new LoggerConfiguration().WriteTo.Sink(server).CreateLogger();
var order = new Order(17, 250);

// --- snippet statements ---
Log.Information("Created {Order}", order);
// --- end snippet statements ---

Log.Information("Created {$Order}", order);
Log.Information("Created {Order:j}", order);
Log.Information("Created {Order}", new OrderWithJson(17, 250));
Log.Information("Created {@Order}", order);

var orders = server.Events.Select(e => JsonDocument.Parse(e).RootElement.GetProperty("Order")).ToList();
var results = new Dictionary<string, JsonElement> { ["a"] = orders[1], ["b"] = orders[2], ["c"] = orders[3], ["d"] = orders[4] };

var controls = orders[0].ValueKind == JsonValueKind.String && orders[0].GetString() == "Shop.Orders.Order";
var observed = $"stored as Order: the question {orders[0].GetRawText()}, " + string.Join(", ", results.Select(r => $"{r.Key} {r.Value.GetRawText()}"));
var matching = results
    .Where(r => controls && r.Value.ValueKind == JsonValueKind.Object && r.Value.GetProperty("Total").GetDecimal() == 250)
    .Select(r => r.Key)
    .ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL serilog-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS serilog-003: {observed}; only option {marked} matches");
return 0;

class JsonSink : ILogEventSink
{
    private readonly CompactJsonFormatter _formatter = new();

    public List<string> Events { get; } = [];

    public void Emit(LogEvent logEvent)
    {
        var text = new StringWriter();
        _formatter.Format(logEvent, text);
        Events.Add(text.ToString());
    }
}

// Option c's class.
class OrderWithJson(int id, decimal total)
{
    public int Id => id;
    public decimal Total => total;
    public override string ToString() => JsonSerializer.Serialize(new { Id, Total });
}

namespace Shop.Orders
{
    class Order(int id, decimal total)
    {
        public int Id => id;
        public decimal Total => total;
    }
}
