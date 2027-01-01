#:sdk Microsoft.NET.Sdk.Web
#:package Riok.Mapperly@4.3.1
#:property PublishAot=false

// Check for object-mapping-002 (marked answer: d).
// Puts an order into IMemoryCache and lets the two pages of the question read it one after the other: the courier's page,
// the tracking page, which hides the street, and the courier's page again. The last one must show `***`, although nothing
// runs in parallel. Option a needs parallel calls, b needs the mapper to return the same DTO twice, c needs the cache to
// give out copies, and d needs the DTO to hold the address object of the cached order. As a control, the same mapper with
// UseDeepCloning must keep the street.

using Microsoft.Extensions.Caching.Memory;
using Riok.Mapperly.Abstractions;

const string marked = "d";

using var cache = new MemoryCache(new MemoryCacheOptions());
var mapper = new OrderMapper();
var cloningMapper = new CloningOrderMapper();

var question = Replay(7, mapper.ToDto);
var cloning = Replay(8, cloningMapper.ToDto);

var cached = cache.Get<Order>(7)!;
var dto = mapper.ToDto(cached);
var controls = question is { Before: "Main St 1", After: "***" };
var matching = new Dictionary<string, bool>
{
    ["a"] = question.After == "Main St 1",
    ["b"] = ReferenceEquals(mapper.ToDto(cached), dto),
    ["c"] = !ReferenceEquals(cache.Get<Order>(7), cached),
    ["d"] = ReferenceEquals(dto.Address, cached.Address) && cloning is { Before: "Main St 1", After: "Main St 1" },
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the courier's page shows [{question.Before}], then [{question.After}]; same DTO twice: {ReferenceEquals(mapper.ToDto(cached), dto)}; "
    + $"same cached order twice: {ReferenceEquals(cache.Get<Order>(7), cached)}; DTO and order share the address: {ReferenceEquals(dto.Address, cached.Address)}; "
    + $"with UseDeepCloning: [{cloning.Before}], then [{cloning.After}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL object-mapping-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS object-mapping-002: {observed}; only option {marked} matches");
return 0;

(string Before, string After) Replay(int id, Func<Order, OrderDto> toDto)
{
    cache.Set(id, new Order { Id = id, Address = new Address { City = "Lviv", Street = "Main St 1" } });
    var before = CourierPage();
    var tracking = toDto(cache.Get<Order>(id)!);
    tracking.Address.Street = "***";
    return (before, CourierPage());

    string CourierPage() => toDto(cache.Get<Order>(id)!).Address.Street;
}

[Mapper(UseDeepCloning = true)]
public partial class CloningOrderMapper
{
    public partial OrderDto ToDto(Order order);
}

// --- snippet types ---
[Mapper]
public partial class OrderMapper
{
    public partial OrderDto ToDto(Order order);
}

public class Order
{
    public int Id { get; set; }
    public Address Address { get; set; } = new();
}

public class OrderDto
{
    public int Id { get; set; }
    public Address Address { get; set; } = new();
}

public class Address
{
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
}
