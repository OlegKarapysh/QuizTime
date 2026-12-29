#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property PublishAot=false

// Check for architectural-principles-004 (marked answer: b).
// Fills a cart of the question's class and of each option's class with 20 items and then tries every way to add one
// more: the class's own methods, a variable of the type List<string>, and one of the type IList<string>. An option
// matches if the 21st item gets in on none of them, while 20 items do. Option a is compiled from the question's code
// in this file, because it must be shown that the compiler rejects it. As a control, the details' Collection<string>
// with its own InsertItem must hold too.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CSharp.RuntimeBinder;

const string marked = "b";

var question = WaysAround(() => new Cart());
var hidden = WaysAround(() => new HidingCart());
var isSealed = WaysAround(() => new SealedCart());
var composed = WaysAround(() => new ComposedCart());
var collection = WaysAround(() => new CollectionCart());
var unchanged = Compile(ReadSnippet());
var withOverride = Compile(ReadSnippet().Replace("public new void Add", "public override void Add"));

var controls = unchanged == "compiles" && question is ["AddRange", "Insert", "InsertRange", "List<string>", "IList<string>"] && collection is [];
var observed = $"ways around the limit: {Show(question)}; a: {withOverride}; b: {Show(composed)}; c: {Show(hidden)}; d: {Show(isSealed)}; "
    + $"a Collection<string> with InsertItem: {Show(collection)}";
var options = new Dictionary<string, bool>
{
    ["a"] = withOverride == "compiles",
    ["b"] = composed is [],
    ["c"] = hidden is [],
    ["d"] = isSealed is [],
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL architectural-principles-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS architectural-principles-004: {observed}; only option {marked} matches");
return 0;

static string Show(string[] ways) => ways is [] ? "none" : string.Join(", ", ways);

// The names of the ways by which a full cart gets another item.
static string[] WaysAround(Func<object> create)
{
    var ways = new (string Name, Action<dynamic> TryToAdd)[]
    {
        ("Add", cart => cart.Add("TEA-7")),
        ("AddRange", cart => cart.AddRange(new[] { "TEA-7" })),
        ("Insert", cart => cart.Insert(0, "TEA-7")),
        ("InsertRange", cart => cart.InsertRange(0, new[] { "TEA-7" })),
        ("List<string>", cart => { if (cart is List<string> list) list.Add("TEA-7"); }),
        ("IList<string>", cart => { if (cart is IList<string> list) list.Add("TEA-7"); }),
        ("Items", cart => { if (cart is ComposedCart { Items: IList<string> list }) list.Add("TEA-7"); }),
    };
    return [.. ways.Where(way => GetsIn(way.TryToAdd)).Select(way => way.Name)];

    bool GetsIn(Action<dynamic> tryToAdd)
    {
        dynamic cart = create();
        for (var i = 0; i < 20; i++) cart.Add("CUP-2");
        if (cart.Count != 20) throw new InvalidOperationException("The cart doesn't take 20 items.");
        try
        {
            tryToAdd(cart);
        }
        catch (Exception e) when (e is InvalidOperationException or RuntimeBinderException or NotSupportedException)
        {
            // The cart is full, has no such method, or is read-only.
        }

        return cart.Count > 20;
    }
}

static string Compile(string code)
{
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Select(path => MetadataReference.CreateFromFile(path));
    var tree = CSharpSyntaxTree.ParseText("using System; using System.Collections.Generic;\n" + code, new CSharpParseOptions(LanguageVersion.CSharp14));
    var errors = CSharpCompilation.Create("question", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
        .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).Distinct().ToArray();
    return errors.Length == 0 ? "compiles" : string.Join("+", errors);
}

// The question's class as it stands in this file.
static string ReadSnippet([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    return string.Join('\n', lines[(Array.IndexOf(lines, "// --- snippet types ---") + 1)..]);
}

class ComposedCart
{
    private readonly List<string> _items = [];

    public int Count => _items.Count;
    public IReadOnlyList<string> Items => _items.AsReadOnly();

    public void Add(string sku)
    {
        if (Count >= 20) throw new InvalidOperationException("The cart is full.");
        _items.Add(sku);
    }
}

class HidingCart : List<string>
{
    public new void Add(string sku)
    {
        ThrowIfFull(1);
        base.Add(sku);
    }

    public new void AddRange(IEnumerable<string> skus)
    {
        var added = skus.ToArray();
        ThrowIfFull(added.Length);
        base.AddRange(added);
    }

    public new void Insert(int index, string sku)
    {
        ThrowIfFull(1);
        base.Insert(index, sku);
    }

    private void ThrowIfFull(int added)
    {
        if (Count + added > 20) throw new InvalidOperationException("The cart is full.");
    }
}

sealed class SealedCart : List<string>
{
    public new void Add(string sku)
    {
        if (Count >= 20) throw new InvalidOperationException("The cart is full.");
        base.Add(sku);
    }
}

class CollectionCart : Collection<string>
{
    protected override void InsertItem(int index, string item)
    {
        if (Count >= 20) throw new InvalidOperationException("The cart is full.");
        base.InsertItem(index, item);
    }
}

// --- snippet types ---
class Cart : List<string>
{
    public new void Add(string sku)
    {
        if (Count >= 20) throw new InvalidOperationException("The cart is full.");
        base.Add(sku);
    }
}
