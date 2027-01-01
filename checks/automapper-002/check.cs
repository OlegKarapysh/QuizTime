#:package AutoMapper@17.0.0
#:package Microsoft.Extensions.Logging.Console@10.0.16
#:property PublishAot=false

// Check for automapper-002 (marked answer: a).
// Builds the question's configuration, in which the renamed property has no match, and tries the addition of each
// option on it. An option matches only if it throws, because only then the CI run fails. Option d's class compiles
// here, so the compiler doesn't refuse it either. Controls: the map must give the total 0 without an error, and
// before the rename and after the repair the validation must pass and the total must be right.

using AutoMapper;
using Microsoft.Extensions.Logging;

const string marked = "a";

using var loggerFactory = LoggerFactory.Create(logging => logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace));

// --- snippet statements ---
var configuration = new MapperConfiguration(
    cfg => cfg.CreateMap<Order, OrderDto>(), loggerFactory);
// --- end snippet statements ---

var order = new Order { Id = 1, GrandTotal = 5 };
var questionTotal = configuration.CreateMapper().Map<OrderDto>(order).Total;
var withRequired = new MapperConfiguration(cfg => cfg.CreateMap<Order, RequiredOrderDto>(), loggerFactory);
var requiredTotal = withRequired.CreateMapper().Map<RequiredOrderDto>(order).Total;

var before = new MapperConfiguration(cfg => cfg.CreateMap<OldOrder, OrderDto>(), loggerFactory);
var repaired = new MapperConfiguration(
    cfg => cfg.CreateMap<Order, OrderDto>().ForMember(dto => dto.Total, member => member.MapFrom(o => o.GrandTotal)), loggerFactory);
var controls = questionTotal == 0
    && ErrorOf(before.AssertConfigurationIsValid) is null && before.CreateMapper().Map<OrderDto>(new OldOrder { Id = 1, Total = 5 }).Total == 5
    && ErrorOf(repaired.AssertConfigurationIsValid) is null && repaired.CreateMapper().Map<OrderDto>(order).Total == 5;

var errors = new Dictionary<string, string?>
{
    ["a"] = ErrorOf(configuration.AssertConfigurationIsValid),
    ["b"] = ErrorOf(configuration.CompileMappings),
    ["c"] = ErrorOf(() => configuration.CreateMapper().Map<OrderDto>(order)),
    ["d"] = ErrorOf(() => withRequired.CreateMapper().Map<RequiredOrderDto>(order)),
};
var matching = errors.Where(option => controls && option.Value is not null).Select(option => option.Key).ToArray();
var observed = $"total after the rename: {questionTotal}, with required properties: {requiredTotal}; "
    + string.Join("; ", errors.Select(option => $"{option.Key}: {option.Value ?? "no error"}"));

if (matching is not [marked] || errors[marked] != "Order -> OrderDto, unmapped: Total")
{
    Console.Error.WriteLine($"FAIL automapper-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS automapper-002: {observed}; only option {marked} matches");
return 0;

static string? ErrorOf(Action action)
{
    try
    {
        action();
        return null;
    }
    catch (AutoMapperConfigurationException e) when (e.Errors is [var error])
    {
        return $"{error.TypeMap.SourceType.Name} -> {error.TypeMap.DestinationType.Name}, unmapped: {string.Join(", ", error.UnmappedPropertyNames)}";
    }
    catch (Exception e)
    {
        return $"{e.GetType().Name}: {e.Message}";
    }
}

public class OldOrder
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}

public class RequiredOrderDto
{
    public required int Id { get; set; }
    public required decimal Total { get; set; }
}

// --- snippet types ---
public class Order
{
    public int Id { get; set; }
    public decimal GrandTotal { get; set; }
}

public class OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}
