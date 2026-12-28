// Check for memory-management-003 (marked answer: c).
// One feed, 100 views that are opened and disposed. After forced garbage collections the views that are still alive
// are counted: for the question's view and for one view class per option, which differs only in the body of Dispose.

using System.Runtime.CompilerServices;

const string marked = "c";

var question = Alive(feed => new PriceView(feed));
var a = Alive(feed => new ViewA(feed));
var b = Alive(feed => new ViewB(feed));
var c = Alive(feed => new ViewC(feed));
var d = Alive(feed => new ViewD(feed));

var observed = $"views alive of 100: question {question}, a {a}, b {b}, c {c}, d {d}";
var options = new Dictionary<string, bool>
{
    ["a"] = question == 100 && a == 0,
    ["b"] = question == 100 && b == 0,
    ["c"] = question == 100 && c == 0,
    ["d"] = question == 100 && d == 0,
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL memory-management-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS memory-management-003: {observed}; only option {marked} matches");
return 0;

static int Alive(Func<PriceFeed, IDisposable> open)
{
    var feed = new PriceFeed();
    var views = OpenAndDispose(feed, open);
    for (var i = 0; i < 3; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    var alive = views.Count(view => view.IsAlive);
    feed.Publish(1);
    return alive;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static List<WeakReference> OpenAndDispose(PriceFeed feed, Func<PriceFeed, IDisposable> open)
{
    var views = new List<WeakReference>();
    for (var i = 0; i < 100; i++)
    {
        var view = open(feed);
        views.Add(new WeakReference(view));
        view.Dispose();
    }

    return views;
}

abstract class View : IDisposable
{
    protected PriceFeed _feed;

    protected View(PriceFeed feed)
    {
        _feed = feed;
        _feed.Changed += OnPriceChanged;
    }

    protected void OnPriceChanged(decimal price)
    {
    }

    public abstract void Dispose();
}

sealed class ViewA(PriceFeed feed) : View(feed)
{
    public override void Dispose() { _feed = null!; GC.SuppressFinalize(this); }
}

sealed class ViewB(PriceFeed feed) : View(feed)
{
    public override void Dispose() { _feed.Changed -= p => OnPriceChanged(p); }
}

sealed class ViewC(PriceFeed feed) : View(feed)
{
    public override void Dispose() { _feed.Changed -= OnPriceChanged; }
}

sealed class ViewD(PriceFeed feed) : View(feed)
{
    public override void Dispose() { GC.SuppressFinalize(this); GC.Collect(); }
}

// --- snippet types ---
sealed class PriceFeed
{
    public event Action<decimal>? Changed;

    public void Publish(decimal price) => Changed?.Invoke(price);
}

sealed class PriceView : IDisposable
{
    private PriceFeed _feed;

    public PriceView(PriceFeed feed)
    {
        _feed = feed;
        _feed.Changed += OnPriceChanged;
    }

    private void OnPriceChanged(decimal price) { /* repaint */ }

    public void Dispose() { /* ? */ }
}
