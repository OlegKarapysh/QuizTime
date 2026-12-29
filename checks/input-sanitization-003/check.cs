// Check for input-sanitization-003 (marked answer: b).
// Calls the question's function unchanged with the value of each option. An option matches if its value is allowed;
// option d matches if none is. The function must also allow the two intended values. As controls, the explanation's
// other value gets through too, the grouped pattern refuses all of them, and only \z refuses a trailing line break.

using System.Text.RegularExpressions;

const string marked = "b";

// --- snippet statements ---
static bool IsAllowed(string sort) => Regex.IsMatch(sort, "^name|price$");
// --- end snippet statements ---

var a = IsAllowed("price; DROP TABLE orders");
var b = IsAllowed("name; DROP TABLE orders");
var c = IsAllowed("NAME; DROP TABLE orders");
var options = new Dictionary<string, bool> { ["a"] = a, ["b"] = b, ["c"] = c, ["d"] = !a && !b && !c };

const string commented = "id; DROP TABLE orders; -- price";
string[] bad = ["price; DROP TABLE orders", "name; DROP TABLE orders", "NAME; DROP TABLE orders", commented];
var controls = IsAllowed("name") && IsAllowed("price") && IsAllowed(commented)
    && !bad.Any(value => Regex.IsMatch(value, "^(name|price)$"))
    && Regex.IsMatch("price\n", "^(name|price)$") && !Regex.IsMatch("price\n", @"\A(name|price)\z")
    && Regex.IsMatch("price", @"\A(name|price)\z") && !bad.Any(value => Regex.IsMatch(value, @"\A(name|price)\z"));

var observed = $"allowed: a {a}, b {b}, c {c}; controls {(controls ? "hold" : "fail")}";
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL input-sanitization-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS input-sanitization-003: {observed}; only option {marked} matches");
return 0;
