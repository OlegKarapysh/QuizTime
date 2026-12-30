#:package Elastic.Clients.Elasticsearch@9.6.2
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for elasticsearch-002 (marked answer: c). Needs Docker.
// Saves a product in Elasticsearch 9.6, which creates the index and its mapping, and searches with the question's code.
// It must find nothing, although the product can be read by id. Option a needs the request that the client sent to name
// another field than `brand`, b needs the field not to be searchable at all, c needs the request to look for `Nordic` in
// `brand` while the index holds `nordic`, and d needs a term query to find nothing in the keyword field either.

using System.Text.Json;
using DotNet.Testcontainers.Builders;
using Elastic.Clients.Elasticsearch;

const string marked = "c";

await using var container = new ContainerBuilder("elasticsearch:9.6.0")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("xpack.security.enabled", "false")
    .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
    .WithPortBinding(9200, true)
    .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9200).ForPath("/_cluster/health")))
    .Build();
await container.StartAsync();
var address = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(9200)}");
// Keeps the body of each request, to read what the question's code sent.
var client = new ElasticsearchClient(new ElasticsearchClientSettings(address).DisableDirectStreaming());
await client.IndexAsync(new Product(1, "Nordic"), i => i.Index("products").Id(1).Refresh(Refresh.True));

var question = await QuestionAsync("Nordic");
var saved = (await client.GetAsync<Product>("products", 1)).Source;
var lowerCaseValue = await TermAsync("brand", "nordic");
var keyword = await TermAsync("brand.keyword", "Nordic");
var match = (await client.SearchAsync<Product>(s => s.Indices("products").Query(q => q.Match(m => m.Field(p => p.Brand).Query("Nordic"))))).Documents.Count;
var suffix = (await client.SearchAsync<Product>(s => s.Indices("products").Query(q => q.Term(t => t.Field(p => p.Brand.Suffix("keyword")).Value("Nordic"))))).Documents.Count;

var controls = question.Found == 0 && saved?.Brand == "Nordic" && suffix == 1;
var matching = new Dictionary<string, bool>
{
    ["a"] = question.Field != "brand",
    ["b"] = match == 0 && lowerCaseValue == 0,
    ["c"] = question is { Field: "brand", Value: "Nordic" } && lowerCaseValue == 1,
    ["d"] = keyword == 0,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's code: {question}; term on brand for nordic: {lowerCaseValue}; " +
    $"term on brand.keyword for Nordic: {keyword}, with Suffix: {suffix}; match on brand: {match}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL elasticsearch-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS elasticsearch-002: {observed}; only option {marked} matches");
return 0;

async Task<int> TermAsync(string field, string value) =>
    (await client.SearchAsync<Product>(s => s.Indices("products").Query(q => q.Term(t => t.Field(field!).Value(value))))).Documents.Count;

async Task<Sent> QuestionAsync(string brand)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await client.SearchAsync<Product>(s => s
    .Indices("products")
    .Query(q => q.Term(t => t.Field(p => p.Brand).Value(brand))));
// --- end snippet statements ---
#pragma warning restore format
    if (!response.IsValidResponse) throw new InvalidOperationException(response.DebugInformation);
    using var body = JsonDocument.Parse(response.ApiCallDetails.RequestBodyInBytes!);
    var term = body.RootElement.GetProperty("query").GetProperty("term").EnumerateObject().Single();
    return new Sent(term.Name, term.Value.GetProperty("value").GetString(), response.Documents.Count);
}

sealed record Product(int Id, string Brand);

sealed record Sent(string Field, string? Value, int Found);
