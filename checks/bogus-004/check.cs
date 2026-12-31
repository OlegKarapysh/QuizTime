#:package Bogus@35.6.5
#:property PublishAot=false

// Check for bogus-004 (marked answer: b).
// Bogus reads the time through Date.SystemClock. The check first confirms that this is DateTime.Now by default. Then it
// sets the clock itself and runs the question's code at two moments, three days apart. Option a needs other dates when the
// global random source changes but the clock doesn't. Option b needs the dates to move by the same three days. Option c
// needs a second rule without a date to change from run to run. Option d needs Past() to convert the time that it gets: a
// UTC time would come back as another time or, on a computer that uses UTC, at least with another DateTimeKind.

#pragma warning disable CS0618 // Bogus advises against the global clock, but it lets the check run the question's code unchanged.

using Bogus;
using Date = Bogus.DataSets.Date;

const string marked = "b";

var before = DateTime.Now;
var defaultClock = Date.SystemClock();
var after = DateTime.Now;

var monday = new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Local);
var onMonday = RunAt(monday);
var onMondayAgain = RunAt(monday);
var onThursday = RunAt(monday.AddDays(3));
var withUtcClock = RunAt(DateTime.SpecifyKind(monday, DateTimeKind.Utc));

var referenceOnMonday = WithReferenceAt(monday);
var referenceOnThursday = WithReferenceAt(monday.AddDays(3));
var numbers = SecondRuleWithoutDate();
var numbersAgain = SecondRuleWithoutDate();

var controls = before <= defaultClock && defaultClock <= after
    && onMonday.Customers.SequenceEqual(onThursday.Customers) && !onMonday.Dates.SequenceEqual(onThursday.Dates)
    && referenceOnMonday.SequenceEqual(referenceOnThursday);
var matching = new Dictionary<string, bool>
{
    ["a"] = !onMonday.Dates.SequenceEqual(onMondayAgain.Dates),
    ["b"] = onMonday.Dates.Select(date => date.AddDays(3)).SequenceEqual(onThursday.Dates),
    ["c"] = !numbers.SequenceEqual(numbersAgain),
    ["d"] = !onMonday.Dates.SequenceEqual(withUtcClock.Dates) || withUtcClock.Dates.Any(date => date.Kind != DateTimeKind.Utc),
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the clock is DateTime.Now by default; first order on Monday: {onMonday.Dates[0]:s}, again: {onMondayAgain.Dates[0]:s}, "
    + $"on Thursday: {onThursday.Dates[0]:s}, {(monday - onMonday.Dates[0]).Days} days back; same customers: {onMonday.Customers.SequenceEqual(onThursday.Customers)}; "
    + $"with a reference date: {referenceOnMonday[0]:s} and {referenceOnThursday[0]:s}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL bogus-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS bogus-004: {observed}; only option {marked} matches");
return 0;

static (string[] Customers, DateTime[] Dates) RunAt(DateTime now)
{
    // A new process would start with another global random source and another time.
    Randomizer.Seed = new Random();
    Date.SystemClock = () => now;
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var orders = new Faker<Order>()
    .UseSeed(1234)
    .RuleFor(o => o.Customer, f => f.Name.FullName())
    .RuleFor(o => o.PlacedAt, f => f.Date.Past())
    .Generate(3);
// --- end snippet statements ---
#pragma warning restore format
    return ([.. orders.Select(o => o.Customer)], [.. orders.Select(o => o.PlacedAt)]);
}

static DateTime[] WithReferenceAt(DateTime now)
{
    Date.SystemClock = () => now;
    var reference = new DateTime(2026, 1, 1);
    var fromFaker = new Faker<Order>().UseSeed(1234).UseDateTimeReference(reference).RuleFor(o => o.PlacedAt, f => f.Date.Past());
    var fromMethod = new Faker<Order>().UseSeed(1234).RuleFor(o => o.PlacedAt, f => f.Date.Past(1, reference));
    var between = new Faker<Order>().UseSeed(1234).RuleFor(o => o.PlacedAt, f => f.Date.Between(reference, reference.AddYears(1)));
    return [fromFaker.Generate().PlacedAt, fromMethod.Generate().PlacedAt, between.Generate().PlacedAt];
}

static int[] SecondRuleWithoutDate()
{
    Randomizer.Seed = new Random();
    return [.. new Faker<Order>()
        .UseSeed(1234)
        .RuleFor(o => o.Customer, f => f.Name.FullName())
        .RuleFor(o => o.Quantity, f => f.Random.Int())
        .Generate(3)
        .Select(o => o.Quantity)];
}

public class Order
{
    public string Customer { get; set; } = "";
    public DateTime PlacedAt { get; set; }
    public int Quantity { get; set; }
}
