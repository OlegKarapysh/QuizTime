#:property PublishAot=false

// Check for linq-003 (marked answer: d).
// Runs the question's program unchanged, captures what it prints and checks that exactly one option matches. As
// controls, ThenBy must print option a, and each key on its own options b and c.

const string marked = "d";

var output = new StringWriter();
var console = Console.Out;
Console.SetOut(output);

// --- snippet statements ---
Order[] orders =
[
    new("A", Priority: 2, Total: 40m),
    new("B", Priority: 1, Total: 90m),
    new("C", Priority: 2, Total: 15m),
    new("D", Priority: 1, Total: 40m),
];

var sorted = orders
    .OrderBy(o => o.Priority)
    .OrderBy(o => o.Total);

Console.WriteLine(string.Join(" ", sorted.Select(o => o.Id)));
// --- end snippet statements ---

Console.SetOut(console);
var printed = output.ToString().Trim();
var thenBy = Ids(orders.OrderBy(o => o.Priority).ThenBy(o => o.Total));
var totalOnly = Ids(orders.OrderBy(o => o.Total));
var priorityOnly = Ids(orders.OrderBy(o => o.Priority));

var observed = $"prints {printed}; ThenBy {thenBy}, total only {totalOnly}, priority only {priorityOnly}";
var controls = (thenBy, totalOnly, priorityOnly) == ("D B C A", "C A D B", "B D A C");
var options = new Dictionary<string, bool>
{
    ["a"] = controls && printed == "D B C A",
    ["b"] = controls && printed == "C A D B",
    ["c"] = controls && printed == "B D A C",
    ["d"] = controls && printed == "C D A B",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL linq-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS linq-003: {observed}; only option {marked} matches");
return 0;

static string Ids(IEnumerable<Order> orders) => string.Join(" ", orders.Select(o => o.Id));

// --- snippet types ---
record Order(string Id, int Priority, decimal Total);
