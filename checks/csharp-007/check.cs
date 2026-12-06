// Check for csharp-007 (marked answer: b).
// Runs the question's snippet unchanged, captures what it prints, and passes only if
// exactly one option matches the real output and that option is the marked answer.
// Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "coupon | voucher | coupon line",
    ["b"] = "coupon | discount | plain line",
    ["c"] = "coupon | voucher | plain line",
    ["d"] = "base | discount | plain line",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
Discount discount = new CouponDiscount();

Console.WriteLine($"{discount.Kind()} | {discount.Label()} | {Receipt.Line(discount)}");
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = captured.ToString().Trim();
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-007: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-007: printed \"{printed}\", only option {marked} matches");
return 0;

// --- snippet types ---
class Discount
{
    public virtual string Kind() => "base";

    public string Label() => "discount";
}

class CouponDiscount : Discount
{
    public override string Kind() => "coupon";

    public new string Label() => "voucher";
}

static class Receipt
{
    public static string Line(Discount discount) => "plain line";

    public static string Line(CouponDiscount discount) => "coupon line";
}
