// Check for memory-management-001 (marked answer: c).
// Runs the question's program unchanged and compares the printed line with every option.

const string marked = "c";
var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var cart = new Cart();
cart.Total.Add(20);
cart.Fee.Add(5);

var fee = cart.Fee;
fee.Add(1);

Console.WriteLine($"{cart.Total.Amount} {cart.Fee.Amount}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var observed = $"printed \"{printed}\"";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "20 6",
    ["b"] = printed == "20 5",
    ["c"] = printed == "0 5",
    ["d"] = printed == "0 6",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL memory-management-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS memory-management-001: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
class Cart
{
    public Money Total { get; } = new();
    public Money Fee = new();
}

struct Money
{
    public int Amount { get; private set; }

    public void Add(int value) => Amount += value;
}
