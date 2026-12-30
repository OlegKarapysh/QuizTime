#:package Moq@4.21.0
#:property PublishAot=false

// Check for moq-002 (marked answer: a).
// Runs the question's test, whose second Buy must return true, and then the same test with each option's change. An
// option matches if the first Buy returns true and the second one false.

using Moq;

const string marked = "a";

// --- snippet statements ---
var stock = 1;
var warehouse = new Mock<IWarehouse>();
warehouse.Setup(w => w.GetStock("sku-1")).Returns(stock);
warehouse.Setup(w => w.Take("sku-1")).Callback(() => stock--);
var shop = new Shop(warehouse.Object);

Assert.True(shop.Buy("sku-1"));
Assert.False(shop.Buy("sku-1"));
// --- end snippet statements ---

var question = string.Join(", ", Assert.Values);
var stockAfterwards = stock;
var results = new Dictionary<string, string>
{
    ["a"] = Buy(MockBehavior.Loose, (mock, getStock, take) => { mock.Setup(w => w.GetStock("sku-1")).Returns(() => getStock()); take(); }),
    ["b"] = Buy(MockBehavior.Loose, (mock, getStock, take) => { mock.Setup(w => w.GetStock("sku-1")).Returns(getStock()).Verifiable(); take(); }),
    ["c"] = Buy(MockBehavior.Strict, (mock, getStock, take) => { mock.Setup(w => w.GetStock("sku-1")).Returns(getStock()); take(); }),
    ["d"] = Buy(MockBehavior.Loose, (mock, getStock, take) => { take(); mock.Setup(w => w.GetStock("sku-1")).Returns(getStock()); }),
};

// The callback did run: the variable is lower than the mock's answer.
var controls = question == "True, True" && stockAfterwards == -1;
var observed = $"the question's test: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
var matching = results.Where(r => controls && r.Value == "True, False").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL moq-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS moq-002: {observed}; only option {marked} matches");
return 0;

// The question's test, with the setups done by the caller.
static string Buy(MockBehavior behavior, Action<Mock<IWarehouse>, Func<int>, Action> setUp)
{
    var stock = 1;
    var warehouse = new Mock<IWarehouse>(behavior);
    setUp(warehouse, () => stock, () => warehouse.Setup(w => w.Take("sku-1")).Callback(() => stock--));
    var shop = new Shop(warehouse.Object);
    return $"{shop.Buy("sku-1")}, {shop.Buy("sku-1")}";
}

public interface IWarehouse
{
    int GetStock(string sku);
    void Take(string sku);
}

class Shop(IWarehouse warehouse)
{
    public bool Buy(string sku)
    {
        if (warehouse.GetStock(sku) == 0) return false;

        warehouse.Take(sku);
        return true;
    }
}

// Records what the question's test asserts, where xUnit's own Assert would end the check.
static class Assert
{
    public static List<bool> Values { get; } = [];
    public static void True(bool value) => Values.Add(value);
    public static void False(bool value) => Values.Add(value);
}
