#:package Microsoft.Extensions.DependencyInjection@10.0.16
#:property PublishAot=false

// Check for dependency-injection-002 (marked answer: a, c).
// Runs the question's registrations and compares what the provider returns with every statement.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

string[] marked = ["a", "c"];
var services = new ServiceCollection();

// --- snippet statements ---
services.AddSingleton<IDiscount, NoDiscount>();
services.AddSingleton<IDiscount, VipDiscount>();
services.TryAddSingleton<IDiscount, SaleDiscount>();
// --- end snippet statements ---

using var provider = services.BuildServiceProvider();
var single = provider.GetRequiredService<IDiscount>().GetType().Name;
var all = string.Join(", ", provider.GetServices<IDiscount>().Select(discount => discount.GetType().Name));

var observed = $"single {single}; all {all}";
var options = new Dictionary<string, bool>
{
    ["a"] = single == "VipDiscount",
    ["b"] = single == "SaleDiscount",
    ["c"] = all == "NoDiscount, VipDiscount",
    ["d"] = all == "VipDiscount",
    ["e"] = all == "NoDiscount, VipDiscount, SaleDiscount",
};
var matching = options.Where(o => o.Value).Select(o => o.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL dependency-injection-002: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS dependency-injection-002: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

interface IDiscount;

class NoDiscount : IDiscount;

class VipDiscount : IDiscount;

class SaleDiscount : IDiscount;
