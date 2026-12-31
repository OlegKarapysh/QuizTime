#:package NUnit@5.1.0
#:property PublishAot=false

// Check for nunit-004 (marked answer: c).
// Runs the question's class with NUnit's own runner. The run must be green without a case of Has_a_price, although
// LoadProducts ran and the other test found the products. Option a needs LoadProducts not to run for a class that has only
// tests with a source. Option b needs a public source to give cases. Option c needs NUnit to have called the source, and to
// have fixed the list of tests, before the first LoadProducts. Option d needs the source method to give no products after
// LoadProducts either. As a control, a source that loads the products itself must give one case for each of them.

using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

const string marked = "c";

var question = Run(nameof(ProductTests));
var productsAfterRun = ((IEnumerable<Product>)typeof(ProductTests).GetMethod("Products", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!).Count();
var onlySource = Run(nameof(OnlySourceTests));
var publicSource = Run(nameof(PublicSourceTests));
var loadingSource = Run(nameof(LoadingSourceTests));

var controls = question.Passed.SequenceEqual([nameof(ProductTests.Catalog_has_products)]) && question is { State: "Passed", LoadsInRun: 1 }
    && loadingSource is { CasesAtDiscovery: 2, State: "Passed", Passed.Count: 2 } && onlySource is { State: "Passed", Passed.Count: 1 };
var matching = new Dictionary<string, bool>
{
    ["a"] = onlySource.LoadsInRun == 0,
    ["b"] = publicSource.CasesAtDiscovery > 0,
    ["c"] = question is { CasesAtDiscovery: 0, LoadsAtDiscovery: 0 } && publicSource.Events is ["source", "load"],
    ["d"] = productsAfterRun == 0,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's class: {question.CasesAtDiscovery} cases of Has_a_price at discovery, {question.LoadsInRun} load in the run, passed [{string.Join(", ", question.Passed)}]; "
    + $"its source after the run: {productsAfterRun} products; a class with only a source: {onlySource.LoadsInRun} load; "
    + $"a public source: {publicSource.CasesAtDiscovery} cases, order [{string.Join(", ", publicSource.Events)}]; a source that loads: {loadingSource.CasesAtDiscovery} cases";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL nunit-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS nunit-004: {observed}; only option {marked} matches");
return 0;

static TestRun Run(string testClass)
{
    // NUnit reads the sources of all classes at discovery; the filter only chooses what runs.
    Catalog.Events.Clear();
    var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
    var assembly = runner.Load(Assembly.GetExecutingAssembly(), new Dictionary<string, object>());
    var fixture = assembly.Tests.Single(t => t.Name == testClass);
    var cases = fixture.Tests.Single(t => t.Name == "Has_a_price").TestCaseCount;
    var loadsAtDiscovery = Catalog.Events.Count(e => e == "load");
    var result = runner.Run(TestListener.NULL, TestFilter.FromXml($"<filter><class>{testClass}</class></filter>"));
    var passed = Leaves(result).Where(r => r.ResultState.Status == TestStatus.Passed).Select(r => r.Name).ToList();
    return new TestRun(cases, loadsAtDiscovery, Catalog.Events.Count(e => e == "load") - loadsAtDiscovery, result.ResultState.Status.ToString(), passed, [.. Catalog.Events]);
}

static IEnumerable<ITestResult> Leaves(ITestResult result) =>
    result.Test.IsSuite ? result.Children.SelectMany(Leaves) : [result];

sealed record TestRun(int CasesAtDiscovery, int LoadsAtDiscovery, int LoadsInRun, string State, List<string> Passed, List<string> Events);

public sealed record Product(string Name, decimal Price);

public static class Catalog
{
    public static List<string> Events { get; } = [];

    public static List<Product> Load(string path)
    {
        Events.Add("load");
        return Read();
    }

    public static List<Product> Read() => [new("tea", 4.50m), new("milk", 1.20m)];
}

public class OnlySourceTests
{
    private static readonly List<Product> s_source = [new("bread", 2.10m)];
    private static List<Product> s_products = [];

    [OneTimeSetUp]
    public void LoadProducts() =>
        s_products = Catalog.Load("products.json");

    private static IEnumerable<Product> Products() => s_source;

    [TestCaseSource(nameof(Products))]
    public void Has_a_price(Product product) =>
        Assert.That(s_products, Is.Not.Empty);
}

public class PublicSourceTests
{
    private static List<Product> s_products = [];

    [OneTimeSetUp]
    public void LoadProducts() =>
        s_products = Catalog.Load("products.json");

    public static IEnumerable<Product> Products()
    {
        Catalog.Events.Add("source");
        return s_products;
    }

    [TestCaseSource(nameof(Products))]
    public void Has_a_price(Product product) =>
        Assert.That(product.Price, Is.GreaterThan(0));

    [Test]
    public void Catalog_has_products() =>
        Assert.That(s_products, Is.Not.Empty);
}

public class LoadingSourceTests
{
    // Reads the products without a "load" event, because those events tell when LoadProducts ran.
    private static IEnumerable<Product> Products() => Catalog.Read();

    [TestCaseSource(nameof(Products))]
    public void Has_a_price(Product product) =>
        Assert.That(product.Price, Is.GreaterThan(0));
}

// --- snippet types ---
public class ProductTests
{
    private static List<Product> s_products = [];

    [OneTimeSetUp]
    public void LoadProducts() =>
        s_products = Catalog.Load("products.json");

    private static IEnumerable<Product> Products() => s_products;

    [TestCaseSource(nameof(Products))]
    public void Has_a_price(Product product) =>
        Assert.That(product.Price, Is.GreaterThan(0));

    [Test]
    public void Catalog_has_products() =>
        Assert.That(s_products, Is.Not.Empty);
}
