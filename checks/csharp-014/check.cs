// Check for csharp-014 (marked answer: c).
// Runs Add("mug"), Add("pen"), Undo() on the question's CartEditor unchanged and asserts the reported bug: both items
// are still there. Then does the same on four copies of it, each with one option's change applied, and passes only if
// exactly the marked option's copy ends with only "mug".

const string marked = "c";

var editor = new CartEditor();
var original = Run(editor.Add, editor.Undo, () => editor.Current.Items);

var a = new EditorA();
var b = new EditorB();
var c = new EditorC();
var d = new EditorD();
var results = new Dictionary<string, string>
{
    ["a"] = Run(a.Add, a.Undo, () => a.Current.Items),
    ["b"] = Run(b.Add, b.Undo, () => b.Current.Items),
    ["c"] = Run(c.Add, c.Undo, () => c.Current.Items),
    ["d"] = Run(d.Add, d.Undo, () => d.Current.Items),
};
var fixing = results.Where(r => r.Value == "mug").Select(r => r.Key).ToArray();
var observed = $"as shown [{original}]; {string.Join("; ", results.Select(r => $"{r.Key} [{r.Value}]"))}";

if (original != "mug, pen" || fixing is not [marked])
{
    Console.Error.WriteLine($"FAIL csharp-014: items after undo: {observed}; fixed by [{string.Join(", ", fixing)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS csharp-014: items after undo: {observed}; only option {marked} fixes it");
return 0;

static string Run(Action<string> add, Action undo, Func<List<string>> items)
{
    add("mug");
    add("pen");
    undo();
    return string.Join(", ", items());
}

// Each editor below is CartEditor with one option's change.
sealed class EditorA
{
    private readonly Stack<Cart> _history = new();

    public Cart Current { get; private set; } = new("Ada", []);

    public void Add(string sku)
    {
        _history.Push(Current);
        Current.Items.Add(sku);
    }

    public void Undo() => Current = _history.Pop();
}

sealed class EditorB
{
    private readonly Stack<CartStruct> _history = new();

    public CartStruct Current { get; private set; } = new("Ada", []);

    public void Add(string sku)
    {
        _history.Push(Current with { });
        Current.Items.Add(sku);
    }

    public void Undo() => Current = _history.Pop();
}

readonly record struct CartStruct(string Customer, List<string> Items);

sealed class EditorC
{
    private readonly Stack<Cart> _history = new();

    public Cart Current { get; private set; } = new("Ada", []);

    public void Add(string sku)
    {
        _history.Push(Current with { });
        Current = Current with { Items = [.. Current.Items, sku] };
    }

    public void Undo() => Current = _history.Pop();
}

sealed class EditorD
{
    private readonly Stack<Cart> _history = new();

    public Cart Current { get; private set; } = new("Ada", []);

    public void Add(string sku)
    {
        _history.Push(Current with { Items = Current.Items });
        Current.Items.Add(sku);
    }

    public void Undo() => Current = _history.Pop();
}

// --- snippet types ---
public sealed class CartEditor
{
    private readonly Stack<Cart> _history = new();

    public Cart Current { get; private set; } = new("Ada", []);

    public void Add(string sku)
    {
        _history.Push(Current with { });
        Current.Items.Add(sku);
    }

    public void Undo() => Current = _history.Pop();
}

public record Cart(string Customer, List<string> Items);
