#:property PublishAot=false

// Check for architectural-principles-002 (marked answer: d).
// Calls the question's method with what each option describes. An option matches if the method then throws a
// NotSupportedException. An ordinary list must work.

using System.Collections.ObjectModel;

const string marked = "d";

#pragma warning disable format
// --- snippet statements ---
static void AddFreeGift(IList<string> skus) => skus.Add("GIFT-1");
// --- end snippet statements ---
#pragma warning restore format

var normal = Call(new List<string> { "TEA-7", "CUP-2" });

var beingRead = new List<string> { "TEA-7", "CUP-2" };
using var reader = beingRead.GetEnumerator();
reader.MoveNext();

var full = new List<string>(2) { "TEA-7", "CUP-2" };
var results = new Dictionary<string, string>
{
    ["a"] = Call(beingRead),
    ["b"] = Call(new Collection<string>(new List<string> { "TEA-7", "CUP-2" })),
    ["c"] = full.Count == full.Capacity ? Call(full) : "the list isn't full",
    ["d"] = Call(new[] { "TEA-7", "CUP-2" }),
};

var controls = normal == "adds the gift";
var observed = $"a list: {normal}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == nameof(NotSupportedException)).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL architectural-principles-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS architectural-principles-002: {observed}; only option {marked} matches");
return 0;

static string Call(IList<string> skus)
{
    try
    {
        AddFreeGift(skus);
        return skus[^1] == "GIFT-1" ? "adds the gift" : "adds nothing";
    }
    catch (Exception e)
    {
        return e.GetType().Name;
    }
}
