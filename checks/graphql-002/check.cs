#:sdk Microsoft.NET.Sdk.Web
#:package HotChocolate.AspNetCore@16.8.3
#:property PublishAot=false

// Check for graphql-002 (marked answer: d).
// Sends the question's query to a schema made from the question's types and compares data with what each option says.
// Each wrong option is what the same query gives after one field becomes nullable or non-null, as the explanation says:
// a with a nullable price, b with nullable lines in the list, c with a non-null order.

using System.Text.Json;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using HotChocolate.Types;

const string marked = "d";
const string query = "{ shop order(id: 7) { id lines { product price } } }";

var options = new Dictionary<string, string>
{
    ["a"] = """{"shop":"Corner Shop","order":{"id":7,"lines":[{"product":"Pen","price":2.50},{"product":"Ink","price":null}]}}""",
    ["b"] = """{"shop":"Corner Shop","order":{"id":7,"lines":[{"product":"Pen","price":2.50},null]}}""",
    ["c"] = "null",
    ["d"] = """{"shop":"Corner Shop","order":null}""",
};

var (data, errorPaths) = await AskAsync(schema => schema.AddQueryType<Query>());
var variants = new Dictionary<string, string>
{
    ["a"] = (await AskAsync(schema => schema.AddQueryType<Query>().AddType(
        new ObjectType<OrderLine>(line => line.Field(l => l.GetPrice()).Type<DecimalType>())))).Data,
    ["b"] = (await AskAsync(schema => schema.AddQueryType<Query>().AddType(
        new ObjectType<Order>(order => order.Field(o => o.Lines).Type<NonNullType<ListType<ObjectType<OrderLine>>>>())))).Data,
    ["c"] = (await AskAsync(schema => schema.AddQueryType(
        new ObjectType<Query>(root => root.Field(q => q.GetOrder(0)).Type<NonNullType<ObjectType<Order>>>())))).Data,
};

var controls = errorPaths is ["""["order","lines",1,"price"]"""] && variants.All(variant => variant.Value == options[variant.Key]);
var matching = options.Where(option => controls && option.Value == data).Select(option => option.Key).ToArray();
var observed = $"data is {data}, errors at {string.Join(" ", errorPaths)}; with a nullable price: {variants["a"]}; " +
    $"with nullable lines: {variants["b"]}; with a non-null order: {variants["c"]}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL graphql-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS graphql-002: {observed}; only option {marked} matches");
return 0;

static async Task<(string Data, string[] ErrorPaths)> AskAsync(Action<IRequestExecutorBuilder> addTypes)
{
    var schema = new ServiceCollection().AddGraphQLServer();
    addTypes(schema);
    var result = await schema.ExecuteRequestAsync(query);
    using var json = JsonDocument.Parse(result.ToJson(withIndentations: false));
    return (json.RootElement.GetProperty("data").GetRawText(),
        [.. json.RootElement.GetProperty("errors").EnumerateArray().Select(error => error.GetProperty("path").GetRawText())]);
}

// --- snippet types ---
public class Query
{
    public string GetShop() => "Corner Shop";

    public Order? GetOrder(int id) => new(id, [new("Pen"), new("Ink")]);
}

public record Order(int Id, List<OrderLine> Lines);

public record OrderLine(string Product)
{
    public decimal GetPrice() => Product == "Pen"
        ? 2.50m
        : throw new InvalidOperationException("No price yet");
}
