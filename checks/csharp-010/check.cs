// Check for csharp-010 (marked answer: d).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Option c ("It doesn't compile") can't match: this file compiles the snippet as shown.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "True True True",
    ["b"] = "True False False",
    ["c"] = "It doesn't compile",
    ["d"] = "True False True",
};
const string marked = "d";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
int number = 7;
string listed = "SKU-7";
string scanned = "SKU-" + number;
string promo = "SKU-7";

Console.WriteLine(listed == scanned);
Console.WriteLine(Same(listed, scanned));
Console.WriteLine(Same(listed, promo));

static bool Same<T>(T a, T b) where T : class => a == b;
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(" ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-010: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-010: printed \"{printed}\", only option {marked} matches");
return 0;
