// Check for csharp-003 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Option d (does not compile) can't match: this check compiled the same code.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "5/2",
    ["b"] = "0/2",
    ["c"] = "0/0",
    ["d"] = "does not compile",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var cart = new Cart();
cart.Add(3);
cart.Add(2);
Console.WriteLine(cart);
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-003: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-003: compiled and printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
struct Counter
{
    public int Value;

    public void Increment(int by) => Value += by;
}

class Cart
{
    private readonly Counter _units;
    private Counter _lines;

    public void Add(int quantity)
    {
        _units.Increment(quantity);
        _lines.Increment(1);
    }

    public override string ToString() => $"{_units.Value}/{_lines.Value}";
}
