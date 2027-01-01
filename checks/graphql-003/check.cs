#:sdk Microsoft.NET.Sdk.Web
#:package HotChocolate.AspNetCore@16.8.3
#:property PublishAot=false

// Check for graphql-003 (marked answer: c).
// Runs the Shop's API on Kestrel with a resolver that throws, and the question's code against it. Option a needs status
// 500 and no exception for it, b needs an answer that has started before the resolver runs, c needs status 200 and the
// failure in the body, and d needs a body without it. Controls: EnsureSuccessStatusCode throws for a 500, the status is
// 200 for both GraphQL media types and for a non-null field, and with the rules of September 2026 the answer has status
// 294, which the question's code accepts as well.

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using HotChocolate.AspNetCore;
using HotChocolate.AspNetCore.Formatters;

const string marked = "c";

await using var api = await StartShopAsync(new HttpResponseFormatterOptions());
var question = await CancelAsync(api);
var startedBeforeResolver = Mutation.AnswerHadStarted;
await using var newerApi = await StartShopAsync(new HttpResponseFormatterOptions { HttpTransportVersion = HttpTransportVersion.September2026 });
var newer = await CancelAsync(newerApi);

var throwsFor500 = false;
try
{
    new HttpResponseMessage(HttpStatusCode.InternalServerError).EnsureSuccessStatusCode();
}
catch (HttpRequestException)
{
    throwsFor500 = true;
}

var otherStatuses = new List<int>();
foreach (var mediaType in new[] { "application/json", "application/graphql-response+json" })
    foreach (var field in new[] { "cancelOrder", "cancelOrderNonNull" })
        otherStatuses.Add(await StatusAsync(api, $"mutation {{ {field}(id: 7) {{ status }} }}", mediaType));

const string cancelled = "Order 7 is cancelled";
var failureInBody = question.Body.TryGetProperty("errors", out var errors) && errors.GetArrayLength() == 1;
var controls = question.Logged is [cancelled] && newer.Logged is [cancelled] && newer.Status == 294 && throwsFor500 && otherStatuses.All(status => status == 200);
var matching = new Dictionary<string, bool>
{
    ["a"] = question.Status == 500 && !throwsFor500,
    ["b"] = question.Status == 200 && startedBeforeResolver,
    ["c"] = question.Status == 200 && failureInBody,
    ["d"] = question.Status == 200 && !failureInBody,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"logged \"{string.Join(", ", question.Logged)}\" after status {question.Status} with {question.Body.GetRawText()}; " +
    $"the answer had started before the resolver ran: {startedBeforeResolver}; a 500 makes EnsureSuccessStatusCode throw: {throwsFor500}; " +
    $"other media types and a non-null field: {string.Join(", ", otherStatuses)}; with the rules of September 2026: {newer.Status}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL graphql-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS graphql-003: {observed}; only option {marked} matches");
return 0;

static async Task<WebApplication> StartShopAsync(HttpResponseFormatterOptions transport)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddGraphQLServer().AddQueryType<Query>().AddMutationType<Mutation>().AddHttpResponseFormatter(transport);
    var app = builder.Build();
    app.MapGraphQL();
    await app.StartAsync();
    return app;
}

static async Task<int> StatusAsync(WebApplication api, string query, string mediaType)
{
    using var shop = new HttpClient { BaseAddress = new Uri(api.Urls.First()) };
    shop.DefaultRequestHeaders.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(mediaType));
    using var response = await shop.PostAsJsonAsync("/graphql", new { query });
    return (int)response.StatusCode;
}

static async Task<(int Status, JsonElement Body, List<string> Logged)> CancelAsync(WebApplication api)
{
    using var shop = new HttpClient { BaseAddress = new Uri(api.Urls.First()) };
    var logger = new ListLogger();
    var id = 7;
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var response = await shop.PostAsJsonAsync("/graphql", new
{
    query = "mutation ($id: Int!) { cancelOrder(id: $id) { status } }",
    variables = new { id },
});
response.EnsureSuccessStatusCode();
logger.LogInformation("Order {Id} is cancelled", id);
// --- end snippet statements ---
#pragma warning restore format
    return ((int)response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(), logger.Lines);
}

public record Order(int Id, string Status);

public class Query
{
    public string GetShop() => "Corner Shop";
}

public class Mutation
{
    public static bool AnswerHadStarted { get; private set; }

    public Order? CancelOrder(int id, IHttpContextAccessor http)
    {
        AnswerHadStarted = http.HttpContext!.Response.HasStarted;
        throw new InvalidOperationException("The database is down");
    }

    public Order CancelOrderNonNull(int id) => throw new InvalidOperationException("The database is down");
}

sealed class ListLogger : ILogger
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception));
}
