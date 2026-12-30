#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for design-patterns-003 (marked answer: a).
// Starts the question's API on Kestrel and pays one order by card and one by invoice; both must be handled by
// InvoicePayment. Then it does the same with each option's change. An option matches if each order is handled by the
// class that was chosen.

using Microsoft.Extensions.DependencyInjection.Extensions;

const string marked = "a";

var today = await PayTodayAsync();
var results = new Dictionary<string, string>
{
    ["a"] = await PayAsync(builder =>
    {
        builder.Services.AddKeyedScoped<IPayment, CardPayment>("card");
        builder.Services.AddKeyedScoped<IPayment, InvoicePayment>("invoice");
    }, app => app.MapPost("/orders/{id:int}/pay", (int id, string method, IServiceProvider services) =>
        services.GetKeyedService<IPayment>(method) is { } payment ? Results.Ok(payment.Pay(id)) : Results.BadRequest())),
    ["d"] = await PayAsync(builder =>
    {
        builder.Services.AddScoped<IPayment, CardPayment>();
        builder.Services.AddScoped<IPayment, InvoicePayment>();
    }, app => app.MapPost("/orders/{id:int}/pay", (int id, string method, IPayment cardPayment, IPayment invoicePayment) =>
        method == "card" ? cardPayment.Pay(id) : invoicePayment.Pay(id))),
    ["b"] = await PayAsync(builder =>
    {
        builder.Services.TryAddScoped<IPayment, CardPayment>();
        builder.Services.TryAddScoped<IPayment, InvoicePayment>();
    }, Today),
    ["c"] = await PayAsync(builder =>
    {
        builder.Services.AddTransient<IPayment, CardPayment>();
        builder.Services.AddTransient<IPayment, InvoicePayment>();
    }, Today),
};

var controls = today == "card -> InvoicePayment, invoice -> InvoicePayment";
var observed = $"today: {today}; " + string.Join("; ", results.OrderBy(r => r.Key).Select(r => $"{r.Key}: {r.Value}"));
var options = results.ToDictionary(r => r.Key, r => r.Value == "card -> CardPayment, invoice -> InvoicePayment");
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL design-patterns-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS design-patterns-003: {observed}; only option {marked} matches");
return 0;

void Today(WebApplication app) =>
    app.MapPost("/orders/{id:int}/pay", (int id, string method, IPayment payment) => payment.Pay(id));

#pragma warning disable format
Task<string> PayTodayAsync()
{
    var builder = NewBuilder();
// --- snippet statements ---
builder.Services.AddScoped<IPayment, CardPayment>();
builder.Services.AddScoped<IPayment, InvoicePayment>();

var app = builder.Build();

app.MapPost("/orders/{id:int}/pay", (int id, string method, IPayment payment) =>
    payment.Pay(id));
// --- end snippet statements ---

    return SendAsync(app);
}
#pragma warning restore format

Task<string> PayAsync(Action<WebApplicationBuilder> register, Action<WebApplication> map)
{
    var builder = NewBuilder();
    register(builder);
    var app = builder.Build();
    map(app);
    return SendAsync(app);
}

WebApplicationBuilder NewBuilder()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    return builder;
}

// Pays one order by card and one by invoice, and says which class handled each.
async Task<string> SendAsync(WebApplication app)
{
    await using var _ = app;
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    var answers = new List<string>();
    foreach (var method in new[] { "card", "invoice" })
    {
        using var response = await http.PostAsync($"/orders/7/pay?method={method}", null);
        answers.Add($"{method} -> {(await response.Content.ReadAsStringAsync()).Trim('"')}");
    }

    return string.Join(", ", answers);
}

interface IPayment
{
    string Pay(int orderId);
}

class CardPayment : IPayment
{
    public string Pay(int orderId) => nameof(CardPayment);
}

class InvoicePayment : IPayment
{
    public string Pay(int orderId) => nameof(InvoicePayment);
}
