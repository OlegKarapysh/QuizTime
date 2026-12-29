#:sdk Microsoft.NET.Sdk.Web

// Check for mitm-001 (marked answer: d).
// The attacker is a Kestrel HTTPS server with a self-signed certificate of its own. It stores what it receives and
// passes a changed request on to Billing, a second server. The question's configuration, unchanged, builds the client.
// Option d matches if the call succeeds, the attacker saw the request as sent, and Billing got the changed one. As a
// control, a client with the default handler must refuse the attacker's certificate.

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

const string marked = "d";
const string sent = "invoice for Ann, 100 EUR";

var received = new List<string>();
await using var billing = Server(null, body =>
{
    received.Add(body);
    return Task.FromResult("booked");
});
await billing.StartAsync();

var intercepted = new List<string>();
using var onward = new HttpClient();
await using var attacker = Server(SelfSigned("attacker.test"), async body =>
{
    intercepted.Add(body);
    using var response = await onward.PostAsync(billing.Urls.First(), new StringContent(body.Replace("Ann", "Eve")));
    return await response.Content.ReadAsStringAsync();
});
await attacker.StartAsync();

var services = new ServiceCollection();

// --- snippet statements ---
services.AddHttpClient<BillingClient>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback =
            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
    });
// --- end snippet statements ---

await using var provider = services.BuildServiceProvider();
var result = await SendAsync(provider.GetRequiredService<BillingClient>());
var seen = string.Join("|", intercepted);
var booked = string.Join("|", received);

using var strict = new HttpClient();
var control = await SendAsync(new BillingClient(strict));
await attacker.StopAsync();
await billing.StopAsync();

var refused = control.StartsWith("refused") && intercepted.Count == 1;
var observed = $"call [{result}], attacker saw [{seen}], Billing got [{booked}], default handler [{control}]";
var options = new Dictionary<string, bool>
{
    ["a"] = result == "booked" && !seen.Contains(sent),
    ["b"] = result == "booked" && seen == sent && booked == sent,
    ["c"] = result.StartsWith("refused"),
    ["d"] = result == "booked" && seen == sent && booked == sent.Replace("Ann", "Eve"),
};
var matching = options.Where(o => refused && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mitm-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mitm-001: {observed}; only option {marked} matches");
return 0;

async Task<string> SendAsync(BillingClient client)
{
    try
    {
        return await client.SendAsync(attacker.Urls.First(), sent);
    }
    catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError)
    {
        return "refused: the TLS connection failed";
    }
}

static WebApplication Server(X509Certificate2? certificate, Func<string, Task<string>> answer)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen =>
    {
        if (certificate is not null) listen.UseHttps(certificate);
    }));
    var app = builder.Build();
    app.MapPost("/", async (HttpRequest request) => await answer(await new StreamReader(request.Body).ReadToEndAsync()));
    return app;
}

static X509Certificate2 SelfSigned(string host)
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
}

class BillingClient(HttpClient http)
{
    public async Task<string> SendAsync(string address, string invoice)
    {
        using var response = await http.PostAsync(address, new StringContent(invoice));
        return await response.Content.ReadAsStringAsync();
    }
}
