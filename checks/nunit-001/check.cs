#:package NUnit@5.1.0
#:property PublishAot=false

// Check for nunit-001 (marked answer: b).
// Runs the question's class with NUnit's own runner: each test alone must pass, and in a run of the whole class only the
// second test must fail. Option a needs the two tests to overlap. Option b needs one cart for both tests, and both tests
// to pass as soon as each has an object of its own. Options c and d need the class to pass with the attribute or the
// interface that they name. As a control, a cart created in a [SetUp] method must make both tests pass too.

using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

const string marked = "b";

var question = Run(nameof(CartTests));
var one = Run(nameof(CartTests), nameof(CartTests.One_added_product_gives_one_line));
var two = Run(nameof(CartTests), nameof(CartTests.Two_added_products_give_two_lines));
var testFixture = Run(nameof(TestFixtureTests));
var disposable = Run(nameof(DisposableTests));
var ownObject = Run(nameof(OwnObjectTests));
var setUp = Run(nameof(SetUpTests));

var secondFails = question.Results is [{ Passed: true }, { Passed: false, Message: var message }] && message.Contains("But was:  3");
var controls = secondFails && one.Results is [{ Passed: true }] && two.Results is [{ Passed: true }]
    && setUp.AllPassed && setUp.Carts == 2 && DisposableTests.Disposed == 1;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.Overlapped,
    ["b"] = question.Carts == 1 && ownObject.AllPassed && ownObject.Carts == 2,
    ["c"] = testFixture.AllPassed,
    ["d"] = disposable.AllPassed,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's class: {question}; with [TestFixture]: {testFixture}; with IDisposable: {disposable}, disposed {DisposableTests.Disposed} time; "
    + $"with an object per test: {ownObject}; with [SetUp]: {setUp}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL nunit-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS nunit-001: {observed}; only option {marked} matches");
return 0;

static TestRun Run(string testClass, string? test = null)
{
    Cart.Created = 0;
    var run = new TestRun();
    var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
    runner.Load(Assembly.GetExecutingAssembly(), new Dictionary<string, object>());
    var filter = test is null ? $"<class>{testClass}</class>" : $"<test>{testClass}.{test}</test>";
    runner.Run(run, TestFilter.FromXml($"<filter>{filter}</filter>"));
    run.Carts = Cart.Created;
    return run;
}

/// <summary>Collects the results of one run, and whether a test started before the one before it had finished.</summary>
sealed class TestRun : ITestListener
{
    private readonly Lock _lock = new();
    private int _running;

    public List<(string Name, bool Passed, string Message)> Results { get; } = [];
    public bool Overlapped { get; private set; }
    public int Carts { get; set; }
    public bool AllPassed => Results.Count == 2 && Results.All(r => r.Passed);

    public void TestStarted(ITest test)
    {
        if (test.IsSuite) return;
        lock (_lock) Overlapped |= ++_running > 1;
    }

    public void TestFinished(ITestResult result)
    {
        if (result.Test.IsSuite) return;
        lock (_lock)
        {
            _running--;
            Results.Add((result.Name, result.ResultState.Status == TestStatus.Passed, result.Message));
        }
    }

    public void TestOutput(TestOutput output) { }
    public void SendMessage(TestMessage message) { }
    public override string ToString() => $"{Results.Count(r => r.Passed)} of {Results.Count} tests passed, {Carts} cart(s)";
}

public sealed class Cart
{
    public static int Created { get; set; }

    public Cart() => Created++;

    public List<string> Lines { get; } = [];
    public void Add(string product) => Lines.Add(product);
}

[TestFixture]
public class TestFixtureTests
{
    private readonly Cart _cart = new();

    [Test]
    public void One_added_product_gives_one_line()
    {
        _cart.Add("tea");
        Assert.That(_cart.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void Two_added_products_give_two_lines()
    {
        _cart.Add("milk");
        _cart.Add("bread");
        Assert.That(_cart.Lines, Has.Count.EqualTo(2));
    }
}

public class DisposableTests : IDisposable
{
    private readonly Cart _cart = new();

    public static int Disposed { get; private set; }

    [Test]
    public void One_added_product_gives_one_line()
    {
        _cart.Add("tea");
        Assert.That(_cart.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void Two_added_products_give_two_lines()
    {
        _cart.Add("milk");
        _cart.Add("bread");
        Assert.That(_cart.Lines, Has.Count.EqualTo(2));
    }

    public void Dispose()
    {
        Disposed++;
        _cart.Lines.Clear();
    }
}

[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class OwnObjectTests
{
    private readonly Cart _cart = new();

    [Test]
    public void One_added_product_gives_one_line()
    {
        _cart.Add("tea");
        Assert.That(_cart.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void Two_added_products_give_two_lines()
    {
        _cart.Add("milk");
        _cart.Add("bread");
        Assert.That(_cart.Lines, Has.Count.EqualTo(2));
    }
}

public class SetUpTests
{
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart() => _cart = new Cart();

    [Test]
    public void One_added_product_gives_one_line()
    {
        _cart.Add("tea");
        Assert.That(_cart.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void Two_added_products_give_two_lines()
    {
        _cart.Add("milk");
        _cart.Add("bread");
        Assert.That(_cart.Lines, Has.Count.EqualTo(2));
    }
}

// --- snippet types ---
public class CartTests
{
    private readonly Cart _cart = new();

    [Test]
    public void One_added_product_gives_one_line()
    {
        _cart.Add("tea");
        Assert.That(_cart.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void Two_added_products_give_two_lines()
    {
        _cart.Add("milk");
        _cart.Add("bread");
        Assert.That(_cart.Lines, Has.Count.EqualTo(2));
    }
}
