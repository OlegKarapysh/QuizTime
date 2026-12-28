// Check for csharp-015 (marked answer: b).
// Runs the question's program unchanged and compares what it prints with every option. Control: with a copy of the
// variable, as the explanation suggests, the lambda keeps the first rate.

const string marked = "b";
var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var rate = 10;
Func<int, int> discount = price => price * rate / 100;

var first = discount(200);
rate = 20;
var second = discount(200);
AddVipBonus();

Console.WriteLine($"{first} {second} {discount(200)} {rate}");

void AddVipBonus()
{
    rate += 5;
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var current = 10;
var copy = current;
Func<int, int> frozen = price => price * copy / 100;
current = 20;
var observed = $"printed \"{printed}\"; with a copy {frozen(200)} after the rate went to {current}";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "20 20 20 25",
    ["b"] = printed == "20 40 50 25" && frozen(200) == 20,
    ["c"] = printed == "20 40 40 25",
    ["d"] = printed == "20 40 40 20",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-015: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-015: {observed}; only option {marked} matches");
return 0;
