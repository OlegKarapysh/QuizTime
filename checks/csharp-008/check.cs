// Check for csharp-008 (marked answer: c).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Option d ("It doesn't compile") can't match: this file compiles the snippet as shown.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "shelf=1, bin=1",
    ["b"] = "shelf=0, bin=0",
    ["c"] = "shelf=1, bin=0",
    ["d"] = "It doesn't compile",
};
const string marked = "c";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var shelves = new[] { new Stock() };
var bins = new List<Stock> { new Stock() };

shelves[0].Add(1);
bins[0].Add(1);

Console.WriteLine($"shelf={shelves[0].Count}, bin={bins[0].Count}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-008: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-008: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
struct Stock
{
    public int Count;

    public void Add(int quantity) => Count += quantity;
}
