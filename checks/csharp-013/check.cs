// Check for csharp-013 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "True, True, True",
    ["b"] = "True, False, True",
    ["c"] = "True, False, False",
    ["d"] = "False, False, True",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
int n = 7;
string listed = "SKU-7";
string scanned = "SKU-" + n;

(int Qty, string Sku) line = (2, listed);
(int Qty, object Sku) boxed = (2, scanned);

Console.WriteLine(line == (2, scanned));
Console.WriteLine(line == boxed);
Console.WriteLine(boxed.Equals((2, (object)listed)));
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-013: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-013: printed \"{printed}\", only option {marked} matches");
return 0;
