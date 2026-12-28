// Check for memory-management-002 (marked answer: d).
// Runs the question's program unchanged and compares the printed line with every option. Control: the same reader
// without readonly prints 7 8 -1, as the explanation says.

const string marked = "d";
var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var reader = new OrderReader([7, 8]);

Console.WriteLine($"{reader.Next()} {reader.Next()} {reader.Next()}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var mutable = new MutableReader([7, 8]);
var control = $"{mutable.Next()} {mutable.Next()} {mutable.Next()}";
var observed = $"printed \"{printed}\"; without readonly \"{control}\"";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "7 8 -1",
    ["b"] = printed == "7 7 7",
    ["c"] = printed == "0 7 8",
    ["d"] = printed == "0 0 0" && control == "7 8 -1",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL memory-management-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS memory-management-002: {observed}; only option {marked} matches");
return 0;

sealed class MutableReader(List<int> ids)
{
    private List<int>.Enumerator _ids = ids.GetEnumerator();

    public int Next() => _ids.MoveNext() ? _ids.Current : -1;
}

// --- snippet types ---
sealed class OrderReader(List<int> ids)
{
    private readonly List<int>.Enumerator _ids = ids.GetEnumerator();

    public int Next() => _ids.MoveNext() ? _ids.Current : -1;
}
