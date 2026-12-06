#:property PublishAot=false

using System.Collections.Concurrent;
using System.Net.Http.Json;

// Check for async-await-005 (marked answer: a).
// Runs the question's FxRates unchanged against a fake FX provider (an HttpMessageHandler) that fails the first EUR
// request with HttpRequestException, as during the outage, and answers every later request. It then asks for EUR,
// USD, and EUR twice more, and records how many EUR requests reached the provider and whether the later EUR calls
// throw the very same exception object as the first. Each option predicts something different: (a) the cached faulted
// task replays its stored exception, so the provider sees one EUR request and the same object is thrown each time;
// (b) and (c) need new EUR requests to reach the provider; (d) a replayed response would raise a new exception each
// time. It passes only if exactly one option matches and it is the marked one. Exit code 0 = pass.

var provider = new FakeProvider();
var rates = new FxRates(new HttpClient(provider) { BaseAddress = new Uri("http://fx.example.com/") });

var first = await Capture(() => rates.GetAsync("EUR"));
var usd = await Capture(() => rates.GetAsync("USD"));
var later = new[] { await Capture(() => rates.GetAsync("EUR")), await Capture(() => rates.GetAsync("EUR")) };

var laterFail = later.All(r => r.Error is HttpRequestException);
var sameObject = later.All(r => ReferenceEquals(r.Error, first.Error));
var eurCalls = provider.Calls("EUR");

var options = new Dictionary<string, bool>
{
    ["a"] = eurCalls == 1 && laterFail && sameObject,
    ["b"] = eurCalls > 1,
    ["c"] = eurCalls > 1 && laterFail,
    ["d"] = eurCalls == 1 && laterFail && !sameObject,
};
const string marked = "a";

var observed = $"first EUR {Describe(first)}, USD {Describe(usd)}, later EUR {string.Join(" and ", later.Select(Describe))}; "
    + $"EUR requests at the provider: {eurCalls}; later errors are the first exception object: {sameObject}";
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();
if (first.Error is not HttpRequestException || usd.Error is not null || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL async-await-005: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS async-await-005: {observed}; only option {marked} matches");
return 0;

static async Task<(decimal? Rate, Exception? Error)> Capture(Func<Task<decimal>> call)
{
    try
    {
        return (await call(), null);
    }
    catch (Exception e)
    {
        return (null, e);
    }
}

static string Describe((decimal? Rate, Exception? Error) result) =>
    result.Error is { } e ? e.GetType().Name : result.Rate!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

class FakeProvider : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, int> _calls = new();

    public int Calls(string currency) => _calls.GetValueOrDefault(currency);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(10, cancellationToken);
        var currency = request.RequestUri!.Segments[^1];
        if (_calls.AddOrUpdate(currency, 1, (_, n) => n + 1) == 1 && currency == "EUR")
            throw new HttpRequestException("FX provider unavailable");

        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = JsonContent.Create(new Rate(1.08m)) };
    }
}

// --- snippet types ---
class FxRates(HttpClient http)
{
    private readonly ConcurrentDictionary<string, Task<decimal>> _rates = new();

    public Task<decimal> GetAsync(string currency) =>
        _rates.GetOrAdd(currency, c => FetchAsync(c));

    private async Task<decimal> FetchAsync(string currency)
    {
        var rate = await http.GetFromJsonAsync<Rate>($"rates/{currency}");
        return rate!.Value;
    }
}

record Rate(decimal Value);
