// Check for csharp-004 (marked answer: a).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "False, True, 2",
    ["b"] = "True, True, 2",
    ["c"] = "True, False, 1",
    ["d"] = "False, False, 2",
};
const string marked = "a";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var original = new Product("Mug", ["kitchen"]);
var lookalike = new Product("Mug", ["kitchen"]);
var copy = original with { };

copy.Tags.Add("sale");

Console.WriteLine(original == lookalike);
Console.WriteLine(original == copy);
Console.WriteLine(original.Tags.Count);
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-004: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-004: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
record Product(string Name, List<string> Tags);
