#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for unit-testing-003 (marked answer: d).
// Runs the question's test the way a runner does, against a Checkout that accepts every cart: it must be green. Three
// other tests of the same rule must then be red for d: one that awaits an async method, one that calls a synchronous
// helper (green would be b) and a void one that asserts itself (green would be c). a needs the awaited one to be
// green.

using System.Reflection;
using Xunit;
using Xunit.Sdk;

const string marked = "d";

// What a runner does with a test: it's red if the method throws or the task it returns fails, green otherwise.
static async Task<string> RunAsync(object tests, string name)
{
    try
    {
        var result = tests.GetType().GetMethod(name)!.Invoke(tests, null);
        if (result is Task task) await task;
        return "green";
    }
    catch (TargetInvocationException exception) when (exception.InnerException is XunitException)
    {
        return "red";
    }
    catch (XunitException)
    {
        return "red";
    }
}

var question = await RunAsync(new CheckoutTests(), "Refuses_an_empty_cart");
var calls = Checkout.Calls;
var awaited = await RunAsync(new OtherTests(), "Awaits_the_helper");
var syncHelper = await RunAsync(new OtherTests(), "Calls_a_sync_helper");
var syncTest = await RunAsync(new OtherTests(), "Asserts_itself");

var controls = question == "green" && calls == 1;
var observed = $"the question's test is {question} and calls CheckoutAsync {calls} time; with an awaited helper {awaited}, "
    + $"with a sync helper {syncHelper}, a void test that asserts itself {syncTest}";
var options = new Dictionary<string, bool>
{
    ["a"] = awaited == "green",
    ["b"] = syncHelper == "green",
    ["c"] = syncTest == "green",
    ["d"] = awaited == "red" && syncHelper == "red" && syncTest == "red",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL unit-testing-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS unit-testing-003: {observed}; only option {marked} matches");
return 0;

record Cart;

record CheckoutResult(bool Accepted);

// The check for an empty cart is gone, so it accepts any cart.
class Checkout
{
    public static int Calls { get; private set; }

    public async Task<CheckoutResult> CheckoutAsync(Cart cart)
    {
        Calls++;
        await Task.Yield();
        return new CheckoutResult(true);
    }
}

class OtherTests
{
    public async Task Awaits_the_helper() => Assert.False((await new Checkout().CheckoutAsync(new Cart())).Accepted);

    public void Calls_a_sync_helper() => AssertRefused(new CheckoutResult(true));

    public void Asserts_itself() => Assert.False(new CheckoutResult(true).Accepted);

    private static void AssertRefused(CheckoutResult result) => Assert.False(result.Accepted);
}

class FactAttribute : Attribute;

// --- snippet types ---
class CheckoutTests
{
    [Fact]
    public void Refuses_an_empty_cart()
    {
        AssertRefusedAsync(new Cart());
    }

    private static async Task AssertRefusedAsync(Cart cart)
    {
        var result = await new Checkout().CheckoutAsync(cart);
        Assert.False(result.Accepted);
    }
}
