#:sdk Microsoft.NET.Sdk.Web
#:package AutoMapper@17.0.0
#:property PublishAot=false

// Check for automapper-004 (marked answer: d).
// Runs the question's endpoint on Kestrel with an order whose lines are null; the response must have "lines":[].
// Option a needs JSON to turn a null list into [], option b needs a new DTO to have a list, option c needs a null in
// the source to leave the DTO's own value alone, and option d needs the list to be empty right after Map. Controls:
// with null collections allowed, for the whole configuration or for this property, the response must have null.

using AutoMapper;

const string marked = "d";

var question = await GetAsync("/orders/1", Configure);
var allowed = await GetAsync("/orders/1", cfg =>
{
    Configure(cfg);
    cfg.AllowNullCollections = true;
});
var allowedForMember = await GetAsync("/orders/1", cfg =>
{
    cfg.CreateMap<Order, OrderDto>().ForMember(dto => dto.Lines, member => member.AllowNull());
    cfg.CreateMap<OrderLine, OrderLineDto>();
});
var unmapped = await GetAsync("/unmapped", Configure);

using var loggerFactory = LoggerFactory.Create(logging => logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace));
var mapper = new MapperConfiguration(cfg =>
{
    Configure(cfg);
    cfg.CreateMap<Order, PresetOrderDto>();
}, loggerFactory).CreateMapper();
var mapped = mapper.Map<OrderDto>(new OrderStore().Find(1));
var preset = mapper.Map<PresetOrderDto>(new OrderStore().Find(1));

const string empty = """{"id":1,"lines":[]}""";
const string none = """{"id":1,"lines":null}""";
var controls = question == empty && allowed == none && allowedForMember == none && new OrderStore().Find(1).Lines is null;
var options = new Dictionary<string, bool>
{
    ["a"] = unmapped != none,
    ["b"] = new OrderDto().Lines is not null,
    ["c"] = preset.Lines is { Count: 1 } || preset.Note is not null,
    ["d"] = mapped.Lines is { Count: 0 },
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();
var observed = $"the response: {question}; a DTO with null lines, not mapped: {unmapped}; with AllowNullCollections: {allowed}; with AllowNull for the property: {allowedForMember}; "
    + $"lines after Map: {mapped.Lines?.Count.ToString() ?? "null"}; a DTO that starts with one line and a note, after Map: {preset.Lines?.Count.ToString() ?? "null"} lines, note [{preset.Note ?? "null"}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL automapper-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS automapper-004: {observed}; only option {marked} matches");
return 0;

static void Configure(IMapperConfigurationExpression cfg)
{
    cfg.CreateMap<Order, OrderDto>();
    cfg.CreateMap<OrderLine, OrderLineDto>();
}

static async Task<string> GetAsync(string path, Action<IMapperConfigurationExpression> configure)
{
    var builder = WebApplication.CreateBuilder();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.ClearProviders().AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace).SetMinimumLevel(LogLevel.Warning);
    builder.Services.AddSingleton<OrderStore>();
    builder.Services.AddAutoMapper(configure);
    await using var app = builder.Build();
    app.MapGet("/unmapped", () => new OrderDto { Id = 1 });
#pragma warning disable format
// --- snippet statements ---
// The profile: CreateMap<Order, OrderDto>(); CreateMap<OrderLine, OrderLineDto>();
app.MapGet("/orders/{id}", (int id, OrderStore store, IMapper mapper) =>
{
    var order = store.Find(id);
    return mapper.Map<OrderDto>(order);
});
// --- end snippet statements ---
#pragma warning restore format
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    return await http.GetStringAsync(path);
}

public class OrderStore
{
    public Order Find(int id) => new() { Id = id };
}

public class Order
{
    public int Id { get; set; }
    public string? Note { get; set; }
    public List<OrderLine>? Lines { get; set; }
}

public class OrderLine
{
    public string Product { get; set; } = "";
}

public class OrderLineDto
{
    public string Product { get; set; } = "";
}

public class PresetOrderDto
{
    public string? Note { get; set; } = "set by the DTO";
    public List<OrderLineDto>? Lines { get; set; } = [new()];
}

// --- snippet types ---
public class OrderDto
{
    public int Id { get; set; }
    public List<OrderLineDto>? Lines { get; set; }
}
