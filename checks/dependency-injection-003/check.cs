#:package Microsoft.Extensions.DependencyInjection@10.0.16
#:property PublishAot=false

// Check for dependency-injection-003 (marked answer: c).
// Applies each option's line after the question's AddShopPayments and records which provider Checkout charges.
// Control: a class that takes a single IPaymentProvider does get the fake with option a, as the explanation says.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

const string marked = "c";

var none = Charge(_ => { });
var a = Charge(services => services.AddSingleton<IPaymentProvider>(_ => new FakeProvider(supportsAll: true)));
var b = Charge(services => services.Replace(ServiceDescriptor.Singleton<IPaymentProvider, FakeProvider>()));
var c = Charge(services => services.RemoveAll<IPaymentProvider>().AddSingleton<IPaymentProvider, FakeProvider>());
var d = Charge(services => services.TryAddEnumerable(ServiceDescriptor.Singleton<IPaymentProvider, FakeProvider>()));
var single = new ServiceCollection().AddShopPayments().AddSingleton<IPaymentProvider, FakeProvider>()
    .BuildServiceProvider().GetRequiredService<IPaymentProvider>().Charge(1);

var observed = $"charged by: no fake {none}, a {a}, b {b}, c {c}, d {d}; single resolve after a {single}";
var controls = none == "card" && single == "fake";
var options = new Dictionary<string, bool>
{
    ["a"] = controls && a == "fake",
    ["b"] = controls && b == "fake",
    ["c"] = controls && c == "fake",
    ["d"] = controls && d == "fake",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL dependency-injection-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS dependency-injection-003: {observed}; only option {marked} matches");
return 0;

static string Charge(Action<IServiceCollection> swap)
{
    var services = new ServiceCollection();
    services.AddShopPayments();
    swap(services);
    using var provider = services.BuildServiceProvider();
    return provider.GetRequiredService<Checkout>().Pay("EUR", 20m);
}

public interface IPaymentProvider
{
    bool Supports(string currency);
    string Charge(decimal amount);
}

public class CardProvider : IPaymentProvider
{
    public bool Supports(string currency) => true;
    public string Charge(decimal amount) => "card";
}

public class WalletProvider : IPaymentProvider
{
    public bool Supports(string currency) => true;
    public string Charge(decimal amount) => "wallet";
}

public class FakeProvider(bool supportsAll = true) : IPaymentProvider
{
    public bool Supports(string currency) => supportsAll;
    public string Charge(decimal amount) => "fake";
}

// --- snippet types ---
public static class ShopPayments
{
    public static IServiceCollection AddShopPayments(this IServiceCollection services)
    {
        services.AddSingleton<IPaymentProvider, CardProvider>();
        services.AddSingleton<IPaymentProvider, WalletProvider>();
        return services.AddSingleton<Checkout>();
    }
}

public class Checkout(IEnumerable<IPaymentProvider> providers)
{
    public string Pay(string currency, decimal amount) =>
        providers.First(provider => provider.Supports(currency)).Charge(amount);
}
