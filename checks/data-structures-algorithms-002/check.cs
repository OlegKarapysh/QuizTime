// Check for data-structures-algorithms-002 (marked answer: d).
// Fills dictionaries with the orders of one tenant, using the question's key unchanged and a comparer that counts calls
// of its Equals. Filling is quadratic, so the check uses 2,000 and 4,000 orders: the most comparisons that one lookup
// needs must equal the number of orders both times. As a control, the same key without the override needs only a few.

const string marked = "d";

var small = Measure(2_000, id => new OrderKey(1, id));
var large = Measure(4_000, id => new OrderKey(1, id));
var control = Measure(4_000, id => new GeneratedHashKey(1, id));

var observed = $"2,000 orders: {small}; 4,000 orders: {large}; generated hash code, 4,000 orders: {control}";
var controls = control is { Found: 4_000, Right: true, MostComparisons: < 50 };
var linear = small.MostComparisons == 2_000 && large.MostComparisons == 4_000;
var options = new Dictionary<string, bool>
{
    ["a"] = large.Found == 4_000 && !large.Right,
    ["b"] = large.Right && large.MostComparisons < 50,
    ["c"] = large.Found < 4_000,
    ["d"] = large is { Found: 4_000, Right: true } && linear,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL data-structures-algorithms-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS data-structures-algorithms-002: {observed}; only option {marked} matches");
return 0;

static Lookups Measure<TKey>(int count, Func<int, TKey> key) where TKey : struct
{
    var comparer = new CountingComparer<TKey>();
    var orders = new Dictionary<TKey, int>(comparer);
    for (var id = 1; id <= count; id++) orders[key(id)] = id;

    var (found, right, most) = (0, true, 0);
    for (var id = 1; id <= count; id++)
    {
        comparer.Calls = 0;
        if (orders.TryGetValue(key(id), out var order)) found++;
        right &= order == id;
        most = Math.Max(most, comparer.Calls);
    }

    return new Lookups(found, right, most);
}

record Lookups(int Found, bool Right, int MostComparisons);

class CountingComparer<TKey> : IEqualityComparer<TKey> where TKey : struct
{
    public int Calls { get; set; }

    public bool Equals(TKey x, TKey y)
    {
        Calls++;
        return x.Equals(y);
    }

    public int GetHashCode(TKey key) => key.GetHashCode();
}

public readonly record struct GeneratedHashKey(int TenantId, int OrderId);

// --- snippet types ---
public readonly record struct OrderKey(int TenantId, int OrderId)
{
    public override int GetHashCode() => TenantId;
}
