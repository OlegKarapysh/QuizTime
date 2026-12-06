// Check for csharp-012 (marked answer: c).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Option d ("It doesn't compile") can't match: this file compiles the snippet as shown
// with the .NET 10 SDK's default language version, C# 14.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "calls=3, total=15",
    ["b"] = "calls=2, total=15",
    ["c"] = "calls=1, total=15",
    ["d"] = "It doesn't compile",
};
const string marked = "c";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
int calls = 0;
decimal Fee() { calls++; return 10m; }

Order? draft = null;
Order? placed = new() { Total = 5m };

draft?.Total = Fee();
placed?.Total += Fee();
draft?.Total += Fee();

Console.WriteLine($"calls={calls}, total={placed?.Total}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-012: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-012: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
class Order
{
    public decimal Total { get; set; }
}
