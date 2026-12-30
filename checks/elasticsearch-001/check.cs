#:sdk Microsoft.NET.Sdk.Web
#:package Elastic.Clients.Elasticsearch@9.6.2
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for elasticsearch-001 (marked answer: a). Needs Docker.
// Saves 20 products one by one with the question's code in Elasticsearch 9.6 and searches for each right after it's
// saved, as the list does after the redirect. Most of them must be missing, although reading them by id works. An option
// matches if all 20 are found with its change.

using DotNet.Testcontainers.Builders;
using Elastic.Clients.Elasticsearch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

const string marked = "a";
const int products = 20;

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

var question = await FoundRightAwayAsync(new AddModel(client).SaveAsync);
var results = new Dictionary<string, Result>
{
    ["a"] = await FoundRightAwayAsync(product => client.IndexAsync(product, i => i.Index("products").Id(product.Id).Refresh(Refresh.WaitFor))),
    // With one node, only an index without replicas has all of its copies.
    ["b"] = await FoundRightAwayAsync(product => client.IndexAsync(product, i => i.Index("products").Id(product.Id).WaitForActiveShards("all")), replicas: 0),
    ["c"] = await FoundRightAwayAsync(product => client.IndexAsync(product, i => i.Index("products").Id(product.Id)), replicas: 0),
    ["d"] = await FoundRightAwayAsync(async product =>
    {
        await client.IndexAsync(product, i => i.Index("products").Id(product.Id));
        await client.Indices.FlushAsync("products");
    }),
};

var controls = question is { BySearch: <= products / 2, ById: products } && results.Values.All(result => result.ById == products);
var matching = results.Where(r => controls && r.Value.BySearch == products).Select(r => r.Key).ToArray();
var observed = $"found of {products} right after saving, the question's code: {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL elasticsearch-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS elasticsearch-001: {observed}; only option {marked} matches");
return 0;

async Task<Result> FoundRightAwayAsync(Func<Product, Task> saveAsync, int replicas = 1)
{
    await client.Indices.DeleteAsync("products", d => d.IgnoreUnavailable());
    await client.Indices.CreateAsync("products", c => c.Settings(s => s.NumberOfReplicas(replicas)));
    var (bySearch, byId) = (0, 0);
    for (var id = 1; id <= products; id++)
    {
        // The index is searched all the time, so its regular refresh isn't paused.
        await SearchAsync(0);
        await saveAsync(new Product(id, $"product{id}"));
        bySearch += await SearchAsync(id);
        if ((await client.GetAsync<Product>("products", id)).Found) byId++;
    }

    return new Result(bySearch, byId);
}

async Task<int> SearchAsync(int id) =>
    (await client.SearchAsync<Product>(s => s.Indices("products").Query(q => q.Match(m => m.Field(p => p.Name).Query($"product{id}"))))).Documents.Count;

sealed record Product(int Id, string Name);

sealed record Result(int BySearch, int ById);

sealed class AddModel(ElasticsearchClient client) : PageModel
{
    public async Task<IActionResult> SaveAsync(Product product)
    {
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await client.IndexAsync(product, i => i
    .Index("products")
    .Id(product.Id));
return RedirectToPage("List");
// --- end snippet statements ---
#pragma warning restore format
    }
}
