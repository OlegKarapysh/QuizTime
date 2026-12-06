// Check for linq-001 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "0 1 3 C-3",
    ["b"] = "0 3 3 C-3",
    ["c"] = "1 1 3 C-3",
    ["d"] = "0 1 2 C-3",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
int runs = 0;

IEnumerable<string> Codes()
{
    runs++;
    yield return "C-1";
    yield return "C-2";
    yield return "C-3";
}

var codes = Codes();
var before = runs;

var any = codes.Any();
var count = codes.Count();
var last = codes.Last();

Console.WriteLine($"{before} {runs} {count} {last}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL linq-001: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS linq-001: printed \"{printed}\", only option {marked} matches");
return 0;
