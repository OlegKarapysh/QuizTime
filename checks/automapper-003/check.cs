#:package AutoMapper@17.0.0
#:package Microsoft.Extensions.Logging.Console@10.0.16
#:property PublishAot=false

// Check for automapper-003 (marked answer: b).
// Builds the question's configuration. The validation must pass, although the map from the DTO leaves the phone null.
// Option b needs the gap to be reported as soon as this map is checked like other maps. Option a needs the gap to stay
// hidden then too, because the property can be null. Option c needs the validation to report the first map, which
// doesn't use the source's Phone, if it looks at the source, and to pass by default for a gap in the target. Option d
// needs the first use of the map to change the result. Controls: the two repairs that the explanation names work.

using AutoMapper;
using Microsoft.Extensions.Logging;

const string marked = "b";

using var loggerFactory = LoggerFactory.Create(logging => logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace));

var configuration = Configure(cfg =>
{
#pragma warning disable format
// --- snippet statements ---
cfg.CreateMap<Order, OrderDto>()
    .ReverseMap();
// --- end snippet statements ---
#pragma warning restore format
});
var beforeUse = ErrorOf(configuration);
var order = configuration.CreateMapper().Map<Order>(new OrderDto { Id = 1, Total = 5 });
var afterUse = ErrorOf(configuration);

var checkedReverse = ErrorOf(Configure(cfg => cfg.CreateMap<Order, OrderDto>().ReverseMap().ValidateMemberList(MemberList.Destination)));
var twoMaps = ErrorOf(Configure(cfg =>
{
    cfg.CreateMap<Order, OrderDto>();
    cfg.CreateMap<OrderDto, Order>();
}));
var bySource = ErrorOf(Configure(cfg => cfg.CreateMap<Order, OrderDto>(MemberList.Source).ReverseMap()));
var ignored = ErrorOf(Configure(cfg => cfg.CreateMap<Order, OrderDto>().ReverseMap()
    .ValidateMemberList(MemberList.Destination)
    .ForMember(o => o.Phone, member => member.Ignore())));
var complete = Configure(cfg => cfg.CreateMap<Order, CompleteOrderDto>().ReverseMap().ValidateMemberList(MemberList.Destination));
var completePhone = complete.CreateMapper().Map<Order>(new CompleteOrderDto { Id = 1, Total = 5, Phone = "555-0100" }).Phone;

const string gap = "OrderDto -> Order, unmapped: Phone";
var controls = beforeUse == "no error" && order is { Id: 1, Total: 5, Phone: null }
    && ignored == "no error" && ErrorOf(complete) == "no error" && completePhone == "555-0100";
var options = new Dictionary<string, bool>
{
    ["a"] = checkedReverse == "no error" && twoMaps == "no error",
    ["b"] = checkedReverse == gap && twoMaps == gap,
    ["c"] = bySource == "no error" || twoMaps == "no error",
    ["d"] = afterUse != beforeUse,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();
var observed = $"validation: {beforeUse}, and after the first use: {afterUse}; phone from the DTO: {order.Phone ?? "null"}; with the reverse map checked: {checkedReverse}; "
    + $"with two CreateMap calls: {twoMaps}; with the first map checked by its source: {bySource}; repaired: {ignored} and {completePhone}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL automapper-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS automapper-003: {observed}; only option {marked} matches");
return 0;

MapperConfiguration Configure(Action<IMapperConfigurationExpression> configure) => new(configure, loggerFactory);

static string ErrorOf(MapperConfiguration configuration)
{
    try
    {
        configuration.AssertConfigurationIsValid();
        return "no error";
    }
    catch (AutoMapperConfigurationException e)
    {
        return string.Join("; ", e.Errors.Select(error =>
            $"{error.TypeMap.SourceType.Name} -> {error.TypeMap.DestinationType.Name}, unmapped: {string.Join(", ", error.UnmappedPropertyNames)}"));
    }
}

public class CompleteOrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string? Phone { get; set; }
}

// --- snippet types ---
public class Order
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string? Phone { get; set; }
}

public class OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}
