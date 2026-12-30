#:package Elastic.Clients.Elasticsearch@9.6.2
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for elasticsearch-003 (marked answer: b). Needs Docker.
// Saves the three orders in Elasticsearch 9.6, which creates the index and its mapping, and runs the question's query.
// Exactly one option must name the orders it returns. As a control, the same conditions in one nested query on an index
// with a nested mapping must return only order 2.

using DotNet.Testcontainers.Builders;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Mapping;

const string marked = "b";

await using var container = new ContainerBuilder("elasticsearch:9.6.0")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("xpack.security.enabled", "false")
    .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
    .WithPortBinding(9200, true)
    .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9200).ForPath("/_cluster/health")))
    .Build();
await container.StartAsync();
var address = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(9200)}");
var client = new ElasticsearchClient(new ElasticsearchClientSettings(address));
await client.Indices.CreateAsync("nested-orders", c => c.Mappings(m => m.Properties(new Properties
{
    ["lines"] = new NestedProperty { Properties = new Properties { ["product"] = new KeywordProperty(), ["quantity"] = new IntegerNumberProperty() } },
})));
foreach (var index in new[] { "orders", "nested-orders" })
{
    foreach (var order in new[]
    {
        new Order(1, [new Line("kettle", 1), new Line("mug", 12)]),
        new Order(2, [new Line("kettle", 15)]),
        new Order(3, [new Line("mug", 20)]),
    })
        await client.IndexAsync(order, i => i.Index(index).Id(order.Id).Refresh(Refresh.True));
}

var question = Ids(await QuestionAsync());
var nested = Ids(await client.SearchAsync<Order>(s => s.Indices("nested-orders").Query(q => q.Nested(n => n.Path("lines").Query(inner => inner.Bool(b => b.Filter(
    f => f.Term(t => t.Field("lines.product").Value("kettle")),
    f => f.Range(r => r.Number(x => x.Field("lines.quantity").Gte(10))))))))));

var matching = new Dictionary<string, string> { ["a"] = "2", ["b"] = "1, 2", ["c"] = "", ["d"] = "1, 2, 3" }
    .Where(option => nested == "2" && option.Value == question).Select(option => option.Key).ToArray();
var observed = $"the question's query returns orders [{question}]; a nested query on a nested field returns [{nested}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL elasticsearch-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS elasticsearch-003: {observed}; only option {marked} matches");
return 0;

static string Ids(SearchResponse<Order> response) => response.IsValidResponse
    ? string.Join(", ", response.Documents.Select(order => order.Id).Order())
    : throw new InvalidOperationException(response.DebugInformation);

async Task<SearchResponse<Order>> QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
// Order 1:  1 kettle and 12 mugs
// Order 2: 15 kettles
// Order 3: 20 mugs
var response = await client.SearchAsync<Order>(s => s
    .Indices("orders")
    .Query(q => q.Bool(b => b.Filter(
        f => f.Term(t => t.Field("lines.product.keyword").Value("kettle")),
        f => f.Range(r => r.Number(n => n.Field("lines.quantity").Gte(10)))))));
// --- end snippet statements ---
#pragma warning restore format
    return response;
}

sealed record Order(int Id, Line[] Lines);

sealed record Line(string Product, int Quantity);
