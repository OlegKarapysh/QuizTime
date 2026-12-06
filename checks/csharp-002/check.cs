#:property Nullable=enable

// Check for csharp-002 (marked answer: a).
// Runs the question's snippet unchanged with nullable reference types enabled and captures what it prints.
// Options a and b are printed outputs; c and d are exceptions. An exception escaping the snippet is reported
// as FAIL by the unhandled-exception handler (exit code is then non-zero). Otherwise the check passes only if
// exactly one option matches the observed outcome and it is the marked one. Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "printed True, none",
    ["b"] = "printed False, none",
    ["c"] = "threw NullReferenceException",
    ["d"] = "threw ArgumentNullException",
};
const string marked = "a";

var captured = new StringWriter();
var stdout = Console.Out;
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    var observed = $"threw {e.ExceptionObject.GetType().Name}";
    var hits = options.Where(o => o.Value == observed).Select(o => o.Key);
    Console.Error.WriteLine($"FAIL csharp-002: {observed}; matching options [{string.Join(", ", hits)}]; marked {marked}");
};
Console.SetOut(captured);

// --- snippet statements ---
string? coupon = FindCoupon("SPRING");
string code = coupon!;

var property = typeof(Order).GetProperty(nameof(Order.Coupon))!;
Console.WriteLine(property.PropertyType == typeof(string));
Console.WriteLine(Normalize(code));

static string? FindCoupon(string key) => null;

static string Normalize(string value) => value is null ? "none" : value.Trim();
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = "printed " + string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-002: {printed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-002: {printed}, no exception; only option {marked} matches");
return 0;

// --- snippet types ---
class Order
{
    public string? Coupon { get; set; }
}
