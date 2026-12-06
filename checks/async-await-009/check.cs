#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for async-await-009 (marked answer: b).
// Calls the question's RatesClient unchanged 20,000 times through a stub IHttpClientFactory, with
// ApplicationStopping from one long-lived token source, and measures how much memory that source keeps
// alive (the heap shrinks once it is disposed, as at a restart). Each request token is cancelled
// afterwards, which ends its linked source's 5-second timer at once, the state the timer reaches when
// it fires, so the check needn't wait. Then it tests each option's claim on its own with weak references:
// a: a source whose CancelAfter timer has fired, never disposed, is still alive after a full GC.
// b: a linked source on a long-lived parent survives GC when cancelled but not disposed, is collected
//    once disposed, and the snippet's sources are what the long-lived source keeps alive.
// c: an object registered during GetFromJsonAsync's request is still reachable after the call succeeds.
// d: cancelling a linked source runs the callbacks registered on its parent.
// It passes only if exactly one claim holds and it is the marked one.

using System.Net;
using System.Runtime.CompilerServices;

const string marked = "b";
const int calls = 20_000;

// The snippet, end to end: what does the long-lived ApplicationStopping source keep alive?
var stopping = new CancellationTokenSource();
var client = new RatesClient(new StubFactory(), new StubLifetime(stopping.Token));
var requests = new List<CancellationTokenSource>();
for (var i = 0; i < calls; i++)
{
    var request = new CancellationTokenSource();
    requests.Add(request);
    await client.GetAsync(request.Token);
}

foreach (var request in requests)
{
    request.Cancel();
    request.Dispose();
}

requests.Clear();
var beforeRestart = HeapAfterFullCollection();
stopping.Dispose();
var afterRestart = HeapAfterFullCollection();
var bytesPerCall = (beforeRestart - afterRestart) / (double)calls;

// a: does a fired CancelAfter timer keep its undisposed source alive?
var firedTimerSource = await SourceWhoseTimerFired();
// b: does a long-lived parent keep an undisposed linked source alive, cancelled or not, until Dispose?
var parent = new CancellationTokenSource();
var linkedIdle = Linked(parent.Token, cancel: false, dispose: false);
var linkedCancelled = Linked(parent.Token, cancel: true, dispose: false);
var linkedDisposed = Linked(parent.Token, cancel: false, dispose: true);
// c: does GetFromJsonAsync leave anything registered on the caller's token after it succeeds?
var caller = new CancellationTokenSource();
var registeredDuringCall = await RegisteredDuringCall(caller.Token);
HeapAfterFullCollection();

// d: does cancelling a linked source run its parent's callbacks?
var parentCallbackRan = false;
using var parentWithCallback = new CancellationTokenSource();
parentWithCallback.Token.Register(() => parentCallbackRan = true);
using (var child = CancellationTokenSource.CreateLinkedTokenSource(parentWithCallback.Token))
    child.Cancel();

var claims = new Dictionary<string, bool>
{
    ["a"] = firedTimerSource.IsAlive,
    ["b"] = linkedIdle.IsAlive && linkedCancelled.IsAlive && !linkedDisposed.IsAlive && bytesPerCall >= 100,
    ["c"] = registeredDuringCall.IsAlive,
    ["d"] = parentCallbackRan,
};
var observed = $"{bytesPerCall:F0} bytes per call held by ApplicationStopping's source; " +
               $"fired-timer source alive {firedTimerSource.IsAlive}; linked source alive {linkedIdle.IsAlive}, " +
               $"after Cancel {linkedCancelled.IsAlive}, after Dispose {linkedDisposed.IsAlive}; " +
               $"registration left by GetFromJsonAsync {registeredDuringCall.IsAlive}; parent callback ran {parentCallbackRan}";
var matching = claims.Where(c => c.Value).Select(c => c.Key).ToArray();

GC.KeepAlive(parent);
GC.KeepAlive(caller);

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL async-await-009: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS async-await-009: {observed}; only option {marked} matches");
return 0;

static long HeapAfterFullCollection()
{
    for (var i = 0; i < 3; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    return GC.GetTotalMemory(forceFullCollection: true);
}

// The helpers create their objects in frames of their own, so no local keeps them alive.
[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference Linked(CancellationToken parent, bool cancel, bool dispose)
{
    var request = new CancellationTokenSource();
    var linked = CancellationTokenSource.CreateLinkedTokenSource(request.Token, parent);
    if (cancel) linked.Cancel();
    if (dispose) linked.Dispose();
    return new WeakReference(linked);
}

static async Task<WeakReference> SourceWhoseTimerFired()
{
    var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var source = StartTimer(fired);
    await fired.Task;
    return source;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference StartTimer(TaskCompletionSource fired)
    {
        var source = new CancellationTokenSource();
        source.Token.Register(() => fired.TrySetResult());
        source.CancelAfter(TimeSpan.FromMilliseconds(20));
        return new WeakReference(source);
    }
}

static async Task<WeakReference> RegisteredDuringCall(CancellationToken token)
{
    var handler = new RegisteringHandler();
    using var http = new HttpClient(handler) { BaseAddress = new Uri("http://rates.example.com") };
    await http.GetFromJsonAsync<Rates>("/rates", token);
    return handler.Registered!;
}

static class StubRates
{
    public static HttpResponseMessage Response() =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(new Rates(0.92m, 1.08m)) };
}

sealed class StubHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(StubRates.Response());
}

// Registers an object on the token it is given, without unregistering: it stays reachable only as long as
// that token's registration chain back to the caller's token does.
sealed class RegisteringHandler : HttpMessageHandler
{
    public WeakReference? Registered { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Register(cancellationToken);
        return Task.FromResult(StubRates.Response());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Register(CancellationToken cancellationToken)
    {
        var state = new object();
        cancellationToken.Register(_ => { }, state);
        Registered = new WeakReference(state);
    }
}

sealed class StubFactory : IHttpClientFactory
{
    private readonly StubHandler _handler = new();

    public HttpClient CreateClient(string name) =>
        new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://rates.example.com") };
}

sealed class StubLifetime(CancellationToken stopping) : IHostApplicationLifetime
{
    public CancellationToken ApplicationStarted => CancellationToken.None;
    public CancellationToken ApplicationStopping => stopping;
    public CancellationToken ApplicationStopped => CancellationToken.None;
    public void StopApplication() { }
}

// --- snippet types ---
// Registered with AddSingleton<RatesClient>(); called on every request.
public sealed class RatesClient(
    IHttpClientFactory factory, IHostApplicationLifetime lifetime)
{
    public async Task<Rates> GetAsync(CancellationToken requestAborted)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(
            requestAborted, lifetime.ApplicationStopping);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        var http = factory.CreateClient("rates");
        var rates = await http.GetFromJsonAsync<Rates>("/rates", cts.Token);
        return rates ?? throw new InvalidOperationException("No rates");
    }
}

public sealed record Rates(decimal Eur, decimal Usd);
