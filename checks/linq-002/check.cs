// Check for linq-002 (marked answer: a).
// Runs the question's program unchanged and compares what it prints with every option. Control: adding to the list
// inside such a loop throws InvalidOperationException, as the explanation's last sentence says.

const string marked = "a";
var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
List<Order> orders = [new(1, "new"), new(2, "new"), new(3, "paid")];

var unpaid = orders.Where(o => o.Status == "new");
var batch = unpaid.ToList();
var before = unpaid.Count();

foreach (var order in unpaid)
{
    order.Status = "paid";
}

Console.WriteLine($"{before} {unpaid.Count()} {batch.Count}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var threw = false;
try
{
    foreach (var order in orders.Where(o => o.Status == "paid")) orders.Add(new(4, "new"));
}
catch (InvalidOperationException)
{
    threw = true;
}

var observed = $"printed \"{printed}\"; adding inside the loop throws {threw}";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "2 0 2" && threw,
    ["b"] = printed == "2 2 2",
    ["c"] = printed == "2 0 0",
    ["d"] = printed == "2 1 2",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL linq-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS linq-002: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
class Order(int id, string status)
{
    public int Id { get; } = id;
    public string Status { get; set; } = status;
}
