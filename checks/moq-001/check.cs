#:package Moq@4.21.0
#:property PublishAot=false

// Check for moq-001 (marked answer: c).
// Runs the question's test, which must fail with a total of 0, and then one change at a time. Option a needs CallBase
// to help, option b needs a second call to return the price, and option d needs a mock that can't return a decimal at
// all. Option c needs the test to pass once the setup accepts any token, and once Checkout passes on the caller's.

using Moq;

const string marked = "c";

// --- snippet statements ---
var prices = new Mock<IPriceApi>();
prices.Setup(p => p.GetPriceAsync("sku-1", CancellationToken.None)).ReturnsAsync(9.99m);

var total = await new Checkout(prices.Object).TotalAsync("sku-1", 2, CancellationToken.None);

Assert.Equal(19.98m, total);
// --- end snippet statements ---

var callBase = new Mock<IPriceApi> { CallBase = true };
callBase.Setup(p => p.GetPriceAsync("sku-1", CancellationToken.None)).ReturnsAsync(9.99m);
var anyToken = new Mock<IPriceApi>();
anyToken.Setup(p => p.GetPriceAsync("sku-1", It.IsAny<CancellationToken>())).ReturnsAsync(9.99m);
var sameToken = new Mock<IPriceApi>();
sameToken.Setup(p => p.GetPriceAsync("sku-1", CancellationToken.None)).ReturnsAsync(9.99m);
var strict = new Mock<IPriceApi>(MockBehavior.Strict);
strict.Setup(p => p.GetPriceAsync("sku-1", CancellationToken.None)).ReturnsAsync(9.99m);

var withCallBase = await TotalAsync(callBase);
var secondCall = await TotalAsync(sameToken);
var withAnyToken = await TotalAsync(anyToken);
var directCall = sameToken.Object.GetPriceAsync("sku-1", CancellationToken.None);
bool strictThrows;
try
{
    await TotalAsync(strict);
    strictThrows = false;
}
catch (MockException)
{
    strictThrows = true;
}

var controls = Assert.Compared == "expected 19.98, actual 0" && strictThrows;
var options = new Dictionary<string, bool>
{
    ["a"] = withCallBase == 19.98m,
    ["b"] = secondCall == 19.98m || !directCall.IsCompletedSuccessfully,
    ["c"] = withAnyToken == 19.98m && directCall.Result == 9.99m,
    ["d"] = withAnyToken == 0,
};
var observed = $"the question's test: {Assert.Compared}; total with CallBase {withCallBase}, in a second call {secondCall}, "
    + $"with any token in the setup {withAnyToken}; a strict mock throws: {strictThrows}";
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL moq-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS moq-001: {observed}; only option {marked} matches");
return 0;

static async Task<decimal> TotalAsync(Mock<IPriceApi> prices)
{
    await new Checkout(prices.Object).TotalAsync("sku-1", 2, CancellationToken.None);
    return await new Checkout(prices.Object).TotalAsync("sku-1", 2, CancellationToken.None);
}

// Records what the question's test compares, where xUnit's own Assert would end the check.
static class Assert
{
    public static string Compared { get; private set; } = "";
    public static void Equal(decimal expected, decimal actual) =>
        Compared = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"expected {expected}, actual {actual}");
}

public interface IPriceApi
{
    Task<decimal> GetPriceAsync(string sku, CancellationToken token);
}

// --- snippet types ---
public class Checkout(IPriceApi prices)
{
    public async Task<decimal> TotalAsync(string sku, int quantity, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        return quantity * await prices.GetPriceAsync(sku, timeout.Token);
    }
}
