// Check for csharp-011 (marked answer: a).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// String hashes are randomized per process, but "A-1" and "A-2" colliding on all
// 32 bits is a 1 in 2^32 chance, so the result is the same on every run.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "False False True",
    ["b"] = "True True True",
    ["c"] = "True False True",
    ["d"] = "False False False",
};
const string marked = "a";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var sku = new Sku { Code = "A-1" };
var catalog = new HashSet<Sku> { sku };

sku.Code = "A-2";

Console.WriteLine(catalog.Contains(sku));
Console.WriteLine(catalog.Contains(new Sku { Code = "A-2" }));
Console.WriteLine(catalog.Any(x => x == sku));
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(" ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-011: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-011: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
record Sku
{
    public required string Code { get; set; }
}
