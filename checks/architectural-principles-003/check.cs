#:property PublishAot=false

// Check for architectural-principles-003 (marked answer: c).
// Runs the question's code and compares the printed line with the options. As a control, a call after the constructors
// must give the text with 2 days.

const string marked = "c";

var original = Console.Out;
string output;
using (var writer = new StringWriter())
{
    Console.SetOut(writer);
    try
    {
        Print();
        output = writer.ToString().TrimEnd();
    }
    catch (Exception e)
    {
        output = e.GetType().Name;
    }

    Console.SetOut(original);
}

var later = new ProbeShipment(2).CreateLater();
var controls = later == "express, 2 days";
var observed = $"it prints [{output}]; the same method after the constructors gives [{later}]";
var options = new Dictionary<string, string>
{
    ["a"] = "standard",
    ["b"] = "express, 2 days",
    ["c"] = "express, 0 days",
    ["d"] = nameof(NullReferenceException),
};
var matching = options.Where(o => controls && o.Value == output).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL architectural-principles-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS architectural-principles-003: {observed}; only option {marked} matches");
return 0;

static void Print()
{
#pragma warning disable format
// --- snippet statements ---
Console.WriteLine(new ExpressShipment(2).Label);
// --- end snippet statements ---
#pragma warning restore format
}

class ProbeShipment(int days) : ExpressShipment(days)
{
    public string CreateLater() => CreateLabel();
}

// --- snippet types ---
class Shipment
{
    public Shipment() => Label = CreateLabel();

    public string Label { get; }

    protected virtual string CreateLabel() => "standard";
}

class ExpressShipment : Shipment
{
    private readonly int _days;

    public ExpressShipment(int days) => _days = days;

    protected override string CreateLabel() => $"express, {_days} days";
}
