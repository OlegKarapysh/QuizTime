// Check for csharp-006 (marked answer: a).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "True, False, True",
    ["b"] = "True, False, False",
    ["c"] = "True, True, True",
    ["d"] = "False, False, True",
};
const string marked = "a";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var id = 42;
string stored = "order-42";
string built = $"order-{id}";

object left = stored;
object right = built;

Console.WriteLine(stored == built);
Console.WriteLine(left == right);
Console.WriteLine(left.Equals(right));
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-006: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-006: printed \"{printed}\", only option {marked} matches");
return 0;
