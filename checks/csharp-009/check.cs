// Check for csharp-009 (marked answer: d).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "Paris book",
    ["b"] = "Nice pen",
    ["c"] = "Nice book",
    ["d"] = "Paris pen",
};
const string marked = "d";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var order = new Order("O-1", new Address { City = "Paris" }, ["book"]);
var copy = order with { Address = new Address { City = "Lyon" } };

copy.Lines[0] = "pen";
copy.Address.City = "Nice";

Console.WriteLine($"{order.Address.City} {order.Lines[0]}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-009: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-009: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
record Order(string Id, Address Address, string[] Lines);

class Address
{
    public required string City { get; set; }
}
