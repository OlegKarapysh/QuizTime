// Check for csharp-016 (marked answer: c).
// Runs the question's program unchanged and compares the two printed lines with every option. Control: with both
// overloads declared in one class, the exact match int wins, as the explanation says.

const string marked = "c";
var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var audit = new AuditLog();
Log log = audit;

audit.Write(17);
log.Write(17);
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var sameClass = new OneClass().Write(17);
var observed = $"printed \"{printed}\"; both overloads in one class: {sameClass}";
var options = new Dictionary<string, bool>
{
    ["a"] = printed == "audit int, audit int",
    ["b"] = printed == "audit int, base int",
    ["c"] = printed == "audit object, audit int" && sameClass == "int",
    ["d"] = printed == "audit object, base int",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-016: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-016: {observed}; only option {marked} matches");
return 0;

class OneClass
{
    public string Write(int orderId) => "int";
    public string Write(object entry) => "object";
}

// --- snippet types ---
class Log
{
    public virtual void Write(int orderId) => Console.WriteLine("base int");
}

class AuditLog : Log
{
    public override void Write(int orderId) => Console.WriteLine("audit int");

    public void Write(object entry) => Console.WriteLine("audit object");
}
