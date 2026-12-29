#:property PublishAot=false

// Check for ddd-002 (marked answer: a).
// Runs the question's code, which must end with -5 and no exception, and counts how often the constructor runs. Options
// b and d need it to run during the with expression, and option c needs a new object with a negative amount to be
// accepted. As a control, a check in the init accessor must stop the same with expression.

const string marked = "a";
const decimal discount = 25;

#pragma warning disable format
// --- snippet statements ---
var price = new Money(20, "EUR");
var reduced = price with { Amount = price.Amount - discount };
// --- end snippet statements ---
#pragma warning restore format

string constructorCall;
try
{
    constructorCall = $"accepts {new Money(-5, "EUR").Amount}";
}
catch (ArgumentOutOfRangeException)
{
    constructorCall = "throws";
}

var counted = new CountedMoney(20);
var callsBefore = CountedMoney.Calls;
var copy = counted with { Amount = -5 };
var callsDuringWith = CountedMoney.Calls - callsBefore;

string guarded;
try
{
    guarded = $"accepts {(new GuardedMoney { Amount = 20 } with { Amount = -5 }).Amount}";
}
catch (ArgumentOutOfRangeException)
{
    guarded = "throws";
}

var controls = reduced is { Amount: -5, Currency: "EUR" } && price.Amount == 20 && guarded == "throws";
var observed = $"with gives {reduced.Amount} and leaves {price.Amount} in the original; the constructor {constructorCall} for -5 "
    + $"and runs {callsDuringWith} times during with; with a check in the init accessor, with {guarded}";
var options = new Dictionary<string, bool>
{
    ["a"] = callsDuringWith == 0 && constructorCall == "throws",
    ["b"] = callsDuringWith == 1,
    ["c"] = constructorCall != "throws",
    ["d"] = callsDuringWith == 1,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL ddd-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS ddd-002: {observed}; only option {marked} matches");
return 0;

record CountedMoney
{
    public CountedMoney(decimal amount)
    {
        Calls++;
        Amount = amount;
    }

    public static int Calls { get; private set; }
    public decimal Amount { get; init; }
}

record GuardedMoney
{
    public decimal Amount
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }
}

// --- snippet types ---
record Money
{
    public Money(decimal amount, string currency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; init; }
    public string Currency { get; init; }
}
