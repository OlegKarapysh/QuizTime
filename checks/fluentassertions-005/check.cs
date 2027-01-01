#:package FluentAssertions@8.12.1
#:property FluentAssertionsSkill=false
#:property PublishAot=false

// Check for fluentassertions-005 (marked answer: d).
// Runs the question's code and one version of it for each option on an order with two wrong values. The question's code
// must pass. An option matches if its version fails with both values in the message. A using block must do the same as
// the marked option, Discard must return both messages, and without a scope the message must have the first value only.
// The package's build copies a file for coding agents into the repo, and FluentAssertionsSkill=false turns that off.

using FluentAssertions;
using FluentAssertions.Execution;

const string marked = "d";

var shop = new Shop();
var loaded = shop.LoadOrder(17);
var discarded = 0;

var question = await FailureAsync(() => Question(shop));
var usingBlock = await FailureAsync(() =>
{
    using (new AssertionScope())
    {
        loaded.Status.Should().Be("paid");
        loaded.Total.Should().Be(25m);
    }
});
var withoutScope = await FailureAsync(() =>
{
    loaded.Status.Should().Be("paid");
    loaded.Total.Should().Be(25m);
});
var results = new Dictionary<string, string?>
{
    ["a"] = await FailureAsync(() =>
    {
        var scope = new AssertionScope("order 17");
        loaded.Status.Should().Be("paid");
        loaded.Total.Should().Be(25m);
    }),
    ["b"] = await FailureAsync(() =>
    {
        var statusScope = new AssertionScope();
        loaded.Status.Should().Be("paid");
        var totalScope = new AssertionScope();
        loaded.Total.Should().Be(25m);
    }),
    ["c"] = await FailureAsync(() =>
    {
        var scope = new AssertionScope();
        loaded.Status.Should().Be("paid");
        loaded.Total.Should().Be(25m);
        discarded = scope.Discard().Length;
    }),
    ["d"] = await FailureAsync(() =>
    {
        using var scope = new AssertionScope();
        loaded.Status.Should().Be("paid");
        loaded.Total.Should().Be(25m);
    }),
};

var controls = question is null && Reports(usingBlock) == "both values" && Reports(withoutScope) == "the status" && discarded == 2;
var observed = $"the question's code: {Reports(question)}; {string.Join(", ", results.Select(r => $"{r.Key}: {Reports(r.Value)}"))}; "
    + $"with a using block: {Reports(usingBlock)}; without a scope: {Reports(withoutScope)}; messages returned by Discard: {discarded}";
var matching = results.Where(r => controls && Reports(r.Value) == "both values").Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL fluentassertions-005: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS fluentassertions-005: {observed}; only option {marked} matches");
return 0;

static string Reports(string? failure) => (failure?.Contains("\"paid\""), failure?.Contains("25")) switch
{
    (null, _) => "passes",
    (true, true) => "both values",
    (true, false) => "the status",
    (false, true) => "the total",
    _ => "neither value",
};

// The failure's message; null when the assertions pass. The current scope flows with the async context, so each version
// runs in a task of its own. Otherwise, a scope that nobody disposes would also collect the failures of the next version.
static Task<string?> FailureAsync(Action assertions) => Task.Run(() =>
{
    try
    {
        assertions();
        return null;
    }
    catch (AssertionFailedException e)
    {
        return e.Message;
    }
});

static void Question(Shop shop)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var order = shop.LoadOrder(17);

var scope = new AssertionScope();

order.Status.Should().Be("paid");
order.Total.Should().Be(25m);
// --- end snippet statements ---
#pragma warning restore format
}

public sealed record Order(int Id, string Status, decimal Total);

public sealed class Shop
{
    public Order LoadOrder(int id) => new(id, "new", 20m);
}
