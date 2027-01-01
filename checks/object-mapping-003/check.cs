#:package Mapster@10.0.16
#:property PublishAot=false

// Check for object-mapping-003 (marked answer: a).
// Maps a shipped order with the question's code in a new process, which has never seen the enums without `Cancelled`, and
// without a database. The DTO must get the status `Cancelled`. Option a needs the DTO's status to have the number of the
// order's status, for every member, b needs the DTO's default status, c needs a mapping from before the change, and d
// needs an order with a wrong status. As controls, mapping by name must give `Shipped`, but not when it's set for the pair
// Order and OrderDto alone.

using Mapster;

const string marked = "a";

var order = new Order { Id = 7, Status = OrderStatus.Shipped };
#pragma warning disable format
// --- snippet statements ---
OrderDto dto = order.Adapt<OrderDto>();
// --- end snippet statements ---
#pragma warning restore format

var all = Enum.GetValues<OrderStatus>().Select(status => (From: status, To: new Order { Status = status }.Adapt<OrderDto>().Status)).ToArray();

var byName = new TypeAdapterConfig();
byName.Default.EnumMappingStrategy(EnumMappingStrategy.ByName);
var named = order.Adapt<OrderDto>(byName).Status;

var byNameForOrders = new TypeAdapterConfig();
byNameForOrders.NewConfig<Order, OrderDto>().EnumMappingStrategy(EnumMappingStrategy.ByName);
var namedForOrders = order.Adapt<OrderDto>(byNameForOrders).Status;

var controls = dto.Status == OrderStatusDto.Cancelled && named == OrderStatusDto.Shipped && namedForOrders == OrderStatusDto.Cancelled;
var matching = new Dictionary<string, bool>
{
    ["a"] = all.All(pair => (int)pair.From == (int)pair.To),
    ["b"] = dto.Status == default,
    ["c"] = dto.Status == OrderStatusDto.Shipped,
    ["d"] = order.Status != OrderStatus.Shipped,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the order is {order.Status}, the DTO {dto.Status}; all: {string.Join(", ", all.Select(pair => $"{pair.From} to {pair.To}"))}; "
    + $"by name: {named}; by name for Order and OrderDto alone: {namedForOrders}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL object-mapping-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS object-mapping-003: {observed}; only option {marked} matches");
return 0;

// --- snippet types ---
public enum OrderStatus { New, Paid, Shipped, Cancelled }
public enum OrderStatusDto { New, Paid, Cancelled, Shipped }

public class Order
{
    public int Id { get; set; }
    public OrderStatus Status { get; set; }
}

public class OrderDto
{
    public int Id { get; set; }
    public OrderStatusDto Status { get; set; }
}
