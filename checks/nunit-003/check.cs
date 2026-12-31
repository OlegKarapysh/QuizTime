#:package NUnit@5.1.0
#:property PublishAot=false

// Check for nunit-003 (marked answer: a).
// Runs the question's class and one version of it for each option with NUnit's own runner. The cart of this check forces
// the same overlap in every run: the second cart is created only after the first test has added its product, and no test
// reads its cart before both have added theirs. An option matches if both tests pass and really ran at the same time. The
// question's class must fail. As a control, it must pass when its tests run one after the other.

using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

const string marked = "a";

var question = Run(nameof(CartTests));
var sequential = Run(nameof(SequentialTests), overlap: false);
var results = new Dictionary<string, TestRun>
{
    ["a"] = Run(nameof(OwnObjectTests)),
    ["b"] = Run(nameof(ConstructorTests)),
    ["c"] = Run(nameof(LockTests)),
    ["d"] = Run(nameof(ChildrenTests)),
};

var controls = question is { Overlapped: true, Passed: 1, Failed: 1 } && sequential is { Overlapped: false, Passed: 2, Failed: 0 }
    && results.Values.All(r => r.Overlapped && r.Passed + r.Failed == 2);
var matching = results.Where(r => controls && r.Value is { Overlapped: true, Passed: 2, Failed: 0 }).Select(r => r.Key).ToArray();
var observed = $"the question's class: {question}; one test after the other: {sequential}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL nunit-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS nunit-003: {observed}; only option {marked} matches");
return 0;

static TestRun Run(string testClass, bool overlap = true)
{
    Cart.Overlap = overlap ? new Overlap() : null;
    var run = new TestRun();
    var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
    // NUnit starts at least two workers, one per processor. A fixed number makes every machine the same.
    runner.Load(Assembly.GetExecutingAssembly(), new Dictionary<string, object> { ["NumberOfTestWorkers"] = 4 });
    runner.Run(run, TestFilter.FromXml($"<filter><class>{testClass}</class></filter>"));
    return run;
}

/// <summary>Counts the results of one run, and notes whether two tests ran at the same time.</summary>
sealed class TestRun : ITestListener
{
    private readonly Lock _lock = new();
    private int _running;

    public int Passed { get; private set; }
    public int Failed { get; private set; }
    public bool Overlapped { get; private set; }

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
            if (result.ResultState.Status == TestStatus.Passed) Passed++;
            else Failed++;
        }
    }

    public void TestOutput(TestOutput output) { }
    public void SendMessage(TestMessage message) { }
    public override string ToString() => $"{Passed} of {Passed + Failed} tests passed{(Overlapped ? " at the same time" : "")}";
}

/// <summary>Holds the tests of one run back until they are where the check wants them.</summary>
public sealed class Overlap
{
    // Only a run whose tests don't overlap at all gets this far; it then fails instead of hanging.
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(30);
    private readonly ManualResetEventSlim _firstProductAdded = new();
    private readonly CountdownEvent _productsToAdd = new(2);
    private int _carts;

    public void CartCreated()
    {
        if (Interlocked.Increment(ref _carts) == 2 && !_firstProductAdded.Wait(s_limit)) throw new TimeoutException("No product was added.");
    }

    public void ProductAdded()
    {
        _firstProductAdded.Set();
        _productsToAdd.Signal();
        if (!_productsToAdd.Wait(s_limit)) throw new TimeoutException("The other test added no product.");
    }
}

public sealed class Cart
{
    private readonly List<string> _products = [];

    public Cart() => Overlap?.CartCreated();

    public static Overlap? Overlap { get; set; }

    public string[] Products
    {
        get { lock (_products) return [.. _products]; }
    }

    public void Add(string product)
    {
        lock (_products) _products.Add(product);
        Overlap?.ProductAdded();
    }
}

public class SequentialTests
{
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart() => _cart = new Cart();

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}

[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class OwnObjectTests
{
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart() => _cart = new Cart();

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}

[Parallelizable(ParallelScope.All)]
public class ConstructorTests
{
    private Cart _cart;

    public ConstructorTests() => _cart = new Cart();

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}

[Parallelizable(ParallelScope.All)]
public class LockTests
{
    private static readonly object s_lock = new();
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart()
    {
        lock (s_lock) _cart = new Cart();
    }

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}

[Parallelizable(ParallelScope.Children)]
public class ChildrenTests
{
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart() => _cart = new Cart();

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}

// --- snippet types ---
[Parallelizable(ParallelScope.All)]
public class CartTests
{
    private Cart _cart = null!;

    [SetUp]
    public void CreateCart() => _cart = new Cart();

    [Test]
    public void Keeps_the_tea()
    {
        _cart.Add("tea");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "tea" }));
    }

    [Test]
    public void Keeps_the_milk()
    {
        _cart.Add("milk");
        Assert.That(_cart.Products, Is.EqualTo(new[] { "milk" }));
    }
}
