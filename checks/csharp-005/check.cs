// Check for csharp-005 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "0 1 2 0 1 2",
    ["b"] = "3 3 3 0 1 2",
    ["c"] = "3 3 3 2 2 2",
    ["d"] = "2 2 2 0 1 2",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var jobs = new List<Action>();

for (var i = 0; i < 3; i++)
{
    jobs.Add(() => Console.Write($"{i} "));
}

foreach (var id in new[] { 0, 1, 2 })
{
    jobs.Add(() => Console.Write($"{id} "));
}

foreach (var job in jobs)
{
    job();
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-005: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-005: printed \"{printed}\", only option {marked} matches");
return 0;
