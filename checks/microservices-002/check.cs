#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Extensions.Http.Resilience@10.11.1
#:property PublishAot=false

// Check for microservices-002 (marked answer: d).
// The payment service books each payment that it gets. The question's client calls it once, and the service answers
// 500 after booking. Option d needs two bookings then, and only one if the handler doesn't retry a POST. Option a
// needs a second request while the client still waits for the first, so the slow answer comes before the time limit for
// one attempt, which is 10 seconds. Option b needs an open circuit breaker to send the request
// later, and option c needs a plain HttpClient to repeat a POST that was answered with 500.

using Microsoft.Extensions.Http.Resilience;
using Polly.CircuitBreaker;

const string marked = "d";

var service = new PaymentService();
await service.StartAsync();

// The question's client. Shorter waits between the retries don't change what is retried.
service.Behavior = "fail once";
await ChargeAsync(QuestionClient(), new Payment("2026-0042", 20));
var question = service.TakeBookings();

service.Behavior = "fail once";
await ChargeAsync(Client(o => o.Retry.DisableForUnsafeHttpMethods()), new Payment("2026-0042", 20));
var withoutRetry = service.TakeBookings();

service.Behavior = "slow";
await ChargeAsync(QuestionClient(), new Payment("2026-0042", 20));
var slow = service.TakeBookings();

var breaker = Client(o =>
{
    o.Retry.DisableForUnsafeHttpMethods();
    o.CircuitBreaker.MinimumThroughput = 2;
    o.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(1);
});
service.Behavior = "fail";
await ChargeAsync(breaker, new Payment("1", 1));
await ChargeAsync(breaker, new Payment("2", 1));
service.TakeBookings();
service.Behavior = "work";
var openBreaker = await ChargeAsync(breaker, new Payment("3", 1));
await Task.Delay(1500);
var sentLater = service.TakeBookings();

service.Behavior = "fail once";
using var plain = new HttpClient { BaseAddress = service.Address };
var plainError = await ChargeAsync(new PaymentClient(plain), new Payment("2026-0042", 20));
var plainBookings = service.TakeBookings();
await service.StopAsync();

var controls = question == 2 && openBreaker == nameof(BrokenCircuitException) && plainError == nameof(HttpRequestException);
var observed = $"one call books {question} times, without retries for POST {withoutRetry} time(s); a slow answer: {slow} booking(s); "
    + $"with an open circuit breaker {openBreaker}, sent later: {sentLater}; a plain client {plainBookings} booking(s)";
var options = new Dictionary<string, bool>
{
    ["a"] = slow > 1,
    ["b"] = sentLater > 0,
    ["c"] = plainBookings > 1,
    ["d"] = question == 2 && withoutRetry == 1,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL microservices-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS microservices-002: {observed}; only option {marked} matches");
return 0;

PaymentClient QuestionClient()
{
    var builder = WebApplication.CreateBuilder();
#pragma warning disable format
// --- snippet statements ---
builder.Services
    .AddHttpClient<PaymentClient>(http => http.BaseAddress = new Uri("https://payments.example"))
    .AddStandardResilienceHandler();
// --- end snippet statements ---
#pragma warning restore format
    builder.Services.ConfigureAll<HttpStandardResilienceOptions>(o => o.Retry.Delay = TimeSpan.FromMilliseconds(50));
    return Create(builder);
}

PaymentClient Client(Action<HttpStandardResilienceOptions> configure)
{
    var builder = WebApplication.CreateBuilder();
    builder.Services.AddHttpClient<PaymentClient>().AddStandardResilienceHandler(configure);
    return Create(builder);
}

// Points the client to the service of this check.
PaymentClient Create(WebApplicationBuilder builder)
{
    builder.Logging.ClearProviders();
    builder.Services.AddHttpClient<PaymentClient>(http => http.BaseAddress = service.Address);
    return builder.Build().Services.GetRequiredService<PaymentClient>();
}

static async Task<string> ChargeAsync(PaymentClient client, Payment payment)
{
    try
    {
        await client.ChargeAsync(payment);
        return "charged";
    }
    catch (Exception e)
    {
        return e.GetType().Name;
    }
}

record Payment(string OrderNumber, decimal Amount);

class PaymentService
{
    private WebApplication? _app;
    private int _bookings;

    public string Behavior { get; set; } = "work";
    public Uri Address => new(_app!.Urls.First());

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapPost("/payments", async (Payment payment) =>
        {
            var number = Interlocked.Increment(ref _bookings);
            if (Behavior == "slow") await Task.Delay(3000);
            return Behavior == "fail" || Behavior == "fail once" && number == 1 ? Results.StatusCode(500) : Results.Ok();
        });
        await _app.StartAsync();
    }

    public int TakeBookings() => Interlocked.Exchange(ref _bookings, 0);

    public Task StopAsync() => _app!.StopAsync();
}

// --- snippet types ---
class PaymentClient(HttpClient http)
{
    public async Task ChargeAsync(Payment payment)
    {
        using var response = await http.PostAsJsonAsync("/payments", payment);
        response.EnsureSuccessStatusCode();
    }
}
