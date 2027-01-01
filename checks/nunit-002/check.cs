#:package NUnit@5.1.0
#:property PublishAot=false

// Check for nunit-002 (marked answer: d).
// Runs the question's test with NUnit's own runner; it must fail and name both exception types. Option a needs an
// assertion without a message to fail, option b needs NUnit to pass on another exception than the one thrown, and option
// c needs a type without an empty constructor to be refused. Naming the exact type must disprove all three. Option d needs
// that test to pass, and the same assertion to fail only for the base type. As controls, a catch block for the base type
// must handle the exception, and the two assertions that take derived types must pass.

using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

const string marked = "d";

var question = Run(nameof(ShopTests), nameof(ShopTests.Refuses_an_order_without_stock));
var exact = Run(nameof(OtherTests), nameof(OtherTests.Names_the_exact_type));
var baseThrown = Run(nameof(OtherTests), nameof(OtherTests.Base_type_is_thrown_itself));
var typeOf = Run(nameof(OtherTests), nameof(OtherTests.Throws_type_of_the_base_type));
var catchBase = Run(nameof(OtherTests), nameof(OtherTests.Catch_takes_derived_types));
var instanceOf = Run(nameof(OtherTests), nameof(OtherTests.Throws_instance_of_takes_derived_types));

var handled = false;
try
{
    new Shop(stock: 0).Order("tea");
}
catch (OrderException)
{
    handled = true;
}

var namesBothTypes = question.Message.Contains("Expected: <OrderException>") && question.Message.Contains("But was:  <OutOfStockException:");
var hasEmptyConstructor = typeof(OutOfStockException).GetConstructor(Type.EmptyTypes) is not null || typeof(OrderException).GetConstructor(Type.EmptyTypes) is not null;
var controls = !question.Passed && namesBothTypes && handled && catchBase.Passed && instanceOf.Passed && !hasEmptyConstructor;
var matching = new Dictionary<string, bool>
{
    ["a"] = !exact.Passed || !baseThrown.Passed,
    ["b"] = !OtherTests.CaughtTheThrownObject,
    ["c"] = !exact.Passed || !baseThrown.Passed,
    ["d"] = exact.Passed && baseThrown.Passed && !typeOf.Passed,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's test passed: {question.Passed}; with the exact type: {exact.Passed}, same exception object: {OtherTests.CaughtTheThrownObject}; "
    + $"with the base type thrown itself: {baseThrown.Passed}; Throws.TypeOf the base type: {typeOf.Passed}; Assert.Catch: {catchBase.Passed}; Throws.InstanceOf: {instanceOf.Passed}; "
    + $"a catch block for the base type handled it: {handled}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL nunit-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS nunit-002: {observed}; only option {marked} matches");
return 0;

static (bool Passed, string Message) Run(string testClass, string test)
{
    var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
    runner.Load(Assembly.GetExecutingAssembly(), new Dictionary<string, object>());
    var result = runner.Run(TestListener.NULL, TestFilter.FromXml($"<filter><test>{testClass}.{test}</test></filter>"));
    while (result.HasChildren) result = result.Children.Single();
    return (result.ResultState.Status == TestStatus.Passed, result.Message);
}

public sealed class Shop(int stock)
{
    public static Exception? Thrown { get; private set; }

    public void Order(string product)
    {
        if (stock > 0) return;
        var exception = new OutOfStockException($"No {product} left");
        Thrown = exception;
        throw exception;
    }
}

public class OtherTests
{
    public static bool CaughtTheThrownObject { get; private set; }

    [Test]
    public void Names_the_exact_type()
    {
        var caught = Assert.Throws<OutOfStockException>(() => new Shop(stock: 0).Order("tea"));
        CaughtTheThrownObject = ReferenceEquals(caught, Shop.Thrown);
    }

    [Test]
    public void Base_type_is_thrown_itself() => Assert.Throws<OrderException>(() => throw new OrderException("Refused"));

    [Test]
    public void Throws_type_of_the_base_type() => Assert.That(() => new Shop(stock: 0).Order("tea"), Throws.TypeOf<OrderException>());

    [Test]
    public void Catch_takes_derived_types() => Assert.Catch<OrderException>(() => new Shop(stock: 0).Order("tea"));

    [Test]
    public void Throws_instance_of_takes_derived_types() => Assert.That(() => new Shop(stock: 0).Order("tea"), Throws.InstanceOf<OrderException>());
}

// --- snippet types ---
public class OrderException(string message) : Exception(message);
public class OutOfStockException(string message) : OrderException(message);

public class ShopTests
{
    [Test]
    public void Refuses_an_order_without_stock()
    {
        var shop = new Shop(stock: 0);
        Assert.Throws<OrderException>(() => shop.Order("tea"));
    }
}
