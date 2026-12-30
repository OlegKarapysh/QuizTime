#:package Microsoft.Extensions.DependencyInjection@10.0.16
#:property PublishAot=false

// Check for design-patterns-001 (marked answer: a).
// Uses the question's class with a client whose first call fails and whose later calls work. GetRate is called three
// times. a needs one call of Load and the same exception object three times. c and d need Load to run each time. b needs
// the container to fail when it creates RateTable. As a control, the mode PublicationOnly must recover at the second
// access.

using Microsoft.Extensions.DependencyInjection;

const string marked = "a";

using var provider = new ServiceCollection().AddSingleton<RateClient>().AddSingleton<RateTable>().BuildServiceProvider();
var client = provider.GetRequiredService<RateClient>();
var creationFails = false;
try
{
    provider.GetRequiredService<RateTable>();
}
catch (Exception)
{
    creationFails = true;
}

var table = provider.GetRequiredService<RateTable>();
var callsToCreate = client.Calls;
var failures = new List<Exception>();
for (var i = 0; i < 3; i++) failures.Add(Fail(() => table.GetRate("EUR")));
var calls = client.Calls;

var retryClient = new RateClient();
var retrying = new Lazy<Dictionary<string, decimal>>(() => retryClient.Load(), LazyThreadSafetyMode.PublicationOnly);
var first = Fail(() => _ = retrying.Value);
var rate = retrying.Value["EUR"];

var controls = first is HttpRequestException && rate == 1 && client.Load()["EUR"] == 1;
var observed = $"creating RateTable calls Load {callsToCreate} times and fails {creationFails}; three calls of GetRate give {string.Join(", ", failures.Select(f => f.GetType().Name))}, "
    + $"the same object {failures.All(f => ReferenceEquals(f, failures[0]))}, and Load ran {calls} time; "
    + $"with PublicationOnly the second access gives {rate} and Load ran {retryClient.Calls} times";
var options = new Dictionary<string, bool>
{
    ["a"] = calls == 1 && failures.All(f => f is HttpRequestException && ReferenceEquals(f, failures[0])),
    ["b"] = creationFails,
    ["c"] = calls == 3,
    ["d"] = calls == 3,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL design-patterns-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS design-patterns-001: {observed}; only option {marked} matches");
return 0;

static Exception Fail(Action action)
{
    try
    {
        action();
    }
    catch (Exception exception)
    {
        return exception;
    }

    throw new InvalidOperationException("The call was expected to fail.");
}

// Fails once, like the rate service this morning, and works after that.
class RateClient
{
    public int Calls { get; private set; }

    public Dictionary<string, decimal> Load() =>
        ++Calls == 1 ? throw new HttpRequestException("The rate service is down.") : new() { ["EUR"] = 1 };
}

// --- snippet types ---
class RateTable(RateClient client)
{
    private readonly Lazy<Dictionary<string, decimal>> _rates = new(() => client.Load());

    public decimal GetRate(string currency) => _rates.Value[currency];
}
