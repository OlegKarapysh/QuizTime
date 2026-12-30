// Check for dotnet-001 (marked answer: b).
// Runs the question's method with 1,000 orders and reads the file when the method returns, a second later and after a
// garbage collection with its finalizers. The same loop with a disposed writer must give the whole file. That
// separates the options: d needs a file that grows by itself, c rows that are missing even with Dispose, and a a
// finalizer of StreamWriter, which would be declared by a type other than object.

using System.Reflection;

const string marked = "b";

var orders = Enumerable.Range(1, 1000).Select(i => new Order(i, new DateOnly(2026, 12, 1), "paid")).ToList();
var expected = string.Concat(orders.Select(o => $"{o.Id};{o.Date:yyyy-MM-dd};{o.Status}{Environment.NewLine}"));
var path = Path.Combine(AppContext.BaseDirectory, "export.csv");

// --- snippet statements ---
static void Export(string path, IEnumerable<Order> orders)
{
    var writer = new StreamWriter(path);
    foreach (var order in orders)
    {
        writer.WriteLine($"{order.Id};{order.Date:yyyy-MM-dd};{order.Status}");
    }
}
// --- end snippet statements ---

Export(path, orders);
var atReturn = Read();
await Task.Delay(1000);
var later = Read();
for (var i = 0; i < 3; i++)
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
}
var collected = Read();

using (var writer = new StreamWriter(path))
{
    foreach (var order in orders) writer.WriteLine($"{order.Id};{order.Date:yyyy-MM-dd};{order.Status}");
}
var disposed = Read();

var finalizer = typeof(StreamWriter).GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType;
var cutOff = expected.StartsWith(collected) && collected.Length < expected.Length && !collected.EndsWith('\n');
var controls = expected.StartsWith(atReturn) && atReturn.Length > 0 && cutOff;
var observed = $"of {expected.Length} characters the file has {atReturn.Length} when the method returns, {later.Length} after a second, "
    + $"{collected.Length} after a garbage collection and {disposed.Length} when the writer is disposed; Finalize is declared by {finalizer}";
var options = new Dictionary<string, bool>
{
    ["a"] = finalizer != typeof(object),
    ["b"] = disposed == expected && finalizer == typeof(object),
    ["c"] = disposed != expected,
    ["d"] = later.Length > atReturn.Length,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dotnet-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dotnet-001: {observed}; only option {marked} matches");
return 0;

string Read()
{
    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    using var reader = new StreamReader(file);
    return reader.ReadToEnd();
}

record Order(int Id, DateOnly Date, string Status);
