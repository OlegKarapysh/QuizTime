#:package Microsoft.Extensions.Caching.Memory@10.0.16
#:property PublishAot=false

// Check for caching-001 (marked answer: b).
// A rates API that fails on its first call only. Runs the question's service and one variant of it per option, each
// with the question's own lambda changed only as the option says and an empty cache, calls it three times and records
// which calls succeed. "Loads again" means: the first call fails, the others work.

using Microsoft.Extensions.Caching.Memory;

const string marked = "b";

var question = await RunAsync((cache, rates) => new RateService(cache, rates).GetRateAsync("EUR"));
var a = await RunAsync((cache, rates) => new ServiceA(cache, rates).GetRateAsync("EUR"));
var b = await RunAsync((cache, rates) => new ServiceB(cache, rates).GetRateAsync("EUR"));
var c = await RunAsync((cache, rates) => new ServiceC(cache, rates).GetRateAsync("EUR"));
var d = await RunAsync((cache, rates) => new ServiceD(cache, rates).GetRateAsync("EUR"));

var observed = $"three calls: question {question}, a {a}, b {b}, c {c}, d {d}";
const string fixedRun = "fail/ok/ok";
var bug = question == "fail/fail/fail";
var options = new Dictionary<string, bool>
{
    ["a"] = bug && a == fixedRun,
    ["b"] = bug && b == fixedRun,
    ["c"] = bug && c == fixedRun,
    ["d"] = bug && (d == fixedRun || d == "ok/ok/ok"),
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL caching-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS caching-001: {observed}; only option {marked} matches");
return 0;

static async Task<string> RunAsync(Func<IMemoryCache, RatesApi, Task<decimal>> call)
{
    using var cache = new MemoryCache(new MemoryCacheOptions());
    var rates = new RatesApi();
    var results = new List<string>();
    for (var i = 0; i < 3; i++)
    {
        try
        {
            results.Add(await call(cache, rates) == 1.08m ? "ok" : "wrong rate");
        }
        catch (HttpRequestException)
        {
            results.Add("fail");
        }
    }

    return string.Join("/", results);
}

public class RatesApi
{
    private int _calls;

    public async Task<decimal> LoadAsync(string currency)
    {
        await Task.Delay(20);
        return ++_calls == 1 ? throw new HttpRequestException($"{currency}: 503") : 1.08m;
    }
}

public class ServiceA(IMemoryCache cache, RatesApi rates)
{
    public Task<decimal> GetRateAsync(string currency) =>
        cache.GetOrCreate(currency, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return await rates.LoadAsync(currency);
        })!;
}

public class ServiceB(IMemoryCache cache, RatesApi rates)
{
    public Task<decimal> GetRateAsync(string currency) =>
        cache.GetOrCreateAsync(currency, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return rates.LoadAsync(currency);
        })!;
}

public class ServiceC(IMemoryCache cache, RatesApi rates)
{
    public async Task<decimal> GetRateAsync(string currency) =>
        await cache.GetOrCreate(currency, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return rates.LoadAsync(currency);
        })!;
}

public class ServiceD(IMemoryCache cache, RatesApi rates)
{
    public async Task<decimal> GetRateAsync(string currency)
    {
        try
        {
            return await Cached(currency);
        }
        catch (HttpRequestException)
        {
            return await Cached(currency);
        }
    }

    private Task<decimal> Cached(string currency) =>
        cache.GetOrCreate(currency, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return rates.LoadAsync(currency);
        })!;
}

// --- snippet types ---
public class RateService(IMemoryCache cache, RatesApi rates)
{
    public Task<decimal> GetRateAsync(string currency) =>
        cache.GetOrCreate(currency, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return rates.LoadAsync(currency);
        })!;
}
