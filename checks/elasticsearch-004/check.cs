#:package Elastic.Clients.Elasticsearch@9.6.2
#:package Microsoft.Extensions.Logging.Console@10.0.16
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for elasticsearch-004 (marked answer: d). Needs Docker.
// Sends 3,000 products, 12 of them with the price `on request`, to an index in Elasticsearch 9.6 with a price of type
// double. The question's code must finish without an exception and leave 2,988 products in the index. An option matches
// if it notices the 12: a needs the call to throw a TransportException, b needs any exception with ThrowExceptions(), c
// needs Items to have fewer entries than products, and d needs Errors to be true and ItemsWithErrors to name the 12. As
// a control, ThrowExceptions() must throw when a request fails as a whole.

using DotNet.Testcontainers.Builders;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Mapping;
using Elastic.Transport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

const string marked = "d";

await using var container = new ContainerBuilder("elasticsearch:9.6.0")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("xpack.security.enabled", "false")
    .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
    .WithPortBinding(9200, true)
    .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9200).ForPath("/_cluster/health")))
    .Build();
await container.StartAsync();
var address = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(9200)}");
var products = Enumerable.Range(1, 3_000).Select(id => new Product(id, id % 250 == 0 ? "on request" : "12.50")).ToList();
var refused = products.Where(product => product.Price == "on request").Select(product => product.Id.ToString()).ToHashSet();

var (question, questionError, inIndex) = await ImportAsync(new ElasticsearchClientSettings(address));
var (_, throwingError, _) = await ImportAsync(new ElasticsearchClientSettings(address).ThrowExceptions());
var wholeRequestThrows = await ErrorAsync(() => new ElasticsearchClient(new ElasticsearchClientSettings(address).ThrowExceptions()).GetAsync<Product>("missing", 1)) is not null;

var controls = question is not null && questionError is null && inIndex == 2_988 && refused.Count == 12 && wholeRequestThrows;
var matching = new Dictionary<string, bool>
{
    ["a"] = questionError is TransportException,
    ["b"] = throwingError is not null,
    ["c"] = question?.Items.Count != products.Count,
    ["d"] = question is { Errors: true } && refused.SetEquals(question.ItemsWithErrors.Select(item => item.Id!)),
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"products in the index: {inIndex}; status {question?.ApiCallDetails.HttpStatusCode}, IsValidResponse {question?.IsValidResponse}, Errors {question?.Errors}, " +
    $"Items {question?.Items.Count}, ItemsWithErrors {question?.ItemsWithErrors.Count()}; exception: {questionError?.GetType().Name ?? "none"}, with ThrowExceptions(): " +
    $"{throwingError?.GetType().Name ?? "none"}, but one for a missing index: {wholeRequestThrows}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL elasticsearch-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS elasticsearch-004: {observed}; only option {marked} matches");
return 0;

async Task<(BulkResponse? Response, Exception? Error, long InIndex)> ImportAsync(ElasticsearchClientSettings settings)
{
    var setup = new ElasticsearchClient(address);
    await setup.Indices.DeleteAsync("products", d => d.IgnoreUnavailable());
    await setup.Indices.CreateAsync("products", c => c.Mappings(m => m.Properties(new Properties { ["price"] = new DoubleNumberProperty() })));
    BulkResponse? response = null;
    var error = await ErrorAsync(async () => response = await QuestionAsync(new ElasticsearchClient(settings), products, NullLogger.Instance));
    await setup.Indices.RefreshAsync("products");
    return (response, error, (await setup.CountAsync(c => c.Indices("products"))).Count);
}

static async Task<Exception?> ErrorAsync(Func<Task> action)
{
    try
    {
        await action();
        return null;
    }
    catch (Exception exception)
    {
        return exception;
    }
}

static async Task<BulkResponse> QuestionAsync(ElasticsearchClient client, List<Product> products, ILogger logger)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await client.BulkAsync(b => b
    .Index("products")
    .IndexMany(products));
logger.LogInformation("Imported {Count} products", products.Count);
// --- end snippet statements ---
#pragma warning restore format
    return response;
}

sealed record Product(int Id, string Price);
