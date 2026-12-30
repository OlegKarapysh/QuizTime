#:package Microsoft.Extensions.TimeProvider.Testing@10.0.0
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for unit-testing-001 (marked answer: a).
// Runs the question's test once: it must be green exactly when the computer's clock is past 16:00 UTC. Then it runs a
// version of each option's test for every hour of a day, with the right rule and with code that has lost the rule.
// For a that is a Shipping that gets a TimeProvider. The marked option must be green with the first and red with the
// second at all 24 hours. For b the time is the server's clock, whatever its time zone, which leaves the morning red.

using Microsoft.Extensions.Time.Testing;
using Xunit;
using Xunit.Sdk;

const string marked = "a";

// The question's test uses the real clock, so it must be green exactly when the rule says "the next day".
var hour = DateTime.UtcNow.Hour;
var green = IsGreen(new ShippingTests().Ships_on_the_next_day_after_16);
var sameHour = hour == DateTime.UtcNow.Hour;

// Each option's test at every hour of a day, as if it ran then. It checks the rule for 17:00 if it is green with the
// right code and red with code that has lost the rule, at every hour.
var tests = new Dictionary<string, Action<DateTime, bool>>
{
    ["a"] = (_, broken) =>
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 17, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 2), new TimedShipping(time, broken).GetShipDate());
    },
    ["d"] = (now, broken) =>
        Assert.Equal(DateOnly.FromDateTime(now).AddDays(now.Hour < 16 ? 0 : 1), GetShipDate(now, broken)),
    ["b"] = (now, broken) =>
        Assert.Equal(DateOnly.FromDateTime(now).AddDays(1), GetShipDate(now, broken)),
    ["c"] = (now, broken) =>
    {
        if (now.Hour < 16) return;
        Assert.Equal(DateOnly.FromDateTime(now).AddDays(1), GetShipDate(now, broken));
    },
};
var hours = Enumerable.Range(0, 24).Select(h => new DateTime(2026, 12, 1, h, 30, 0, DateTimeKind.Utc)).ToArray();
var results = tests.ToDictionary(
    t => t.Key,
    t => (Green: hours.Count(h => IsGreen(() => t.Value(h, false))), Red: hours.Count(h => !IsGreen(() => t.Value(h, true)))));

var controls = !sameHour || green == hour >= 16;
var observed = $"the question's test agrees with the clock; hours of the day at which each test is green with the right code and red without the rule: "
    + string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value.Green} and {r.Value.Red}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == (24, 24));
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL unit-testing-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS unit-testing-001: {observed}; only option {marked} matches");
return 0;

static bool IsGreen(Action test)
{
    try
    {
        test();
        return true;
    }
    catch (XunitException)
    {
        return false;
    }
}

// The rule of the question's class with the time as a parameter; the broken version always ships on the same day.
static DateOnly GetShipDate(DateTime now, bool broken) =>
    DateOnly.FromDateTime(now).AddDays(now.Hour < 16 || broken ? 0 : 1);

// The question's class with option a's change; the broken version has lost the rule.
class TimedShipping(TimeProvider time, bool broken)
{
    public DateOnly GetShipDate()
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return now.Hour < 16 || broken ? today : today.AddDays(1);
    }
}

// Only a marker here: the check calls the test itself instead of the xUnit runner.
class FactAttribute : Attribute;

// --- snippet types ---
class Shipping
{
    // Orders from 16:00 UTC on leave the warehouse on the next day.
    public DateOnly GetShipDate()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return DateTime.UtcNow.Hour < 16 ? today : today.AddDays(1);
    }
}

class ShippingTests
{
    [Fact]
    public void Ships_on_the_next_day_after_16()
    {
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        Assert.Equal(tomorrow, new Shipping().GetShipDate());
    }
}
