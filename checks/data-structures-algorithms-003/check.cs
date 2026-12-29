// Check for data-structures-algorithms-003 (marked answer: b).
// Runs the question's code unchanged and compares the set's names, in order, with each option. As controls, OrderBy and
// a set with the explanation's comparer must keep all three products, and adding Cocoa must return false.

const string marked = "b";

// --- snippet statements ---
var byPrice = new SortedSet<Product>(
    Comparer<Product>.Create((x, y) => x.Price.CompareTo(y.Price)));

byPrice.Add(new Product("Tea", 5m));
byPrice.Add(new Product("Coffee", 8m));
byPrice.Add(new Product("Cocoa", 5m));
// --- end snippet statements ---

Product[] products = [new("Tea", 5m), new("Coffee", 8m), new("Cocoa", 5m)];
var unique = new SortedSet<Product>(products, Comparer<Product>.Create((x, y) =>
    x.Price != y.Price ? x.Price.CompareTo(y.Price) : string.CompareOrdinal(x.Name, y.Name)));
var bySortedKey = new SortedDictionary<decimal, string> { [5m] = "Tea" };
var addThrows = false;
try
{
    bySortedKey.Add(5m, "Cocoa");
}
catch (ArgumentException)
{
    addThrows = true;
}

var controls = Names(products.OrderBy(p => p.Price)) == "Tea, Cocoa, Coffee"
    && Names(unique) == "Cocoa, Tea, Coffee"
    && !byPrice.Add(new Product("Cocoa", 5m))
    && addThrows;

var held = Names(byPrice);
var options = new Dictionary<string, string>
{
    ["a"] = "Tea, Cocoa, Coffee",
    ["b"] = "Tea, Coffee",
    ["c"] = "Cocoa, Coffee",
    ["d"] = "Cocoa, Tea, Coffee",
};
var matching = options.Where(o => controls && o.Value == held).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL data-structures-algorithms-003: holds \"{held}\", controls {(controls ? "hold" : "fail")}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS data-structures-algorithms-003: holds \"{held}\"; only option {marked} matches");
return 0;

static string Names(IEnumerable<Product> products) => string.Join(", ", products.Select(p => p.Name));

record Product(string Name, decimal Price);
