#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for mitm-003 (marked answer: c).
// Runs an API with UseHttpsRedirection on Kestrel (Production, an HTTP and an HTTPS loopback port). The client's http://
// address leads to a relay that records what the client sends and passes it on to the HTTP port, like somebody on the
// path. The call must succeed over HTTPS, and the recording then decides which option matches.

using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

const string marked = "c";

using var certificate = SelfSigned("localhost");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Listen(IPAddress.Loopback, 0);
    kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate));
});
await using var app = builder.Build();
app.UseHttpsRedirection();
app.MapPost("/orders", (Order order, HttpRequest request) => $"{request.Scheme} {request.Headers["X-Api-Key"]} {order.Product}");
await app.StartAsync();

var recording = new StringBuilder();
using var relay = new TcpListener(IPAddress.Loopback, 0);
relay.Start();
_ = RelayAsync(new Uri(app.Urls.First(url => url.StartsWith("http:"))).Port);

using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert?.Thumbprint == certificate.Thumbprint };
using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{((IPEndPoint)relay.LocalEndpoint).Port}") };
client.DefaultRequestHeaders.Add("X-Api-Key", "key-1");
using var response = await client.PostAsJsonAsync("/orders", new Order("Tea"));
var result = $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";

// The redirect may overtake the end of the body, so wait for the last chunk of the plain request.
for (var i = 0; i < 100 && !Recorded().EndsWith("0\r\n\r\n"); i++) await Task.Delay(50);
var plain = Recorded();
await app.StopAsync();

var (address, key, order) = (plain.StartsWith("POST /orders "), plain.Contains("X-Api-Key: key-1"), plain.Contains("Tea"));
var succeeded = result == "200 https key-1 Tea";
var observed = $"call [{result}], recorded in plain text: address {address}, key {key}, order {order}";
var options = new Dictionary<string, bool>
{
    ["a"] = !key && !order && !address,
    ["b"] = address && !key && !order,
    ["c"] = key && order,
    ["d"] = key && !order,
};
var matching = options.Where(o => succeeded && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mitm-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mitm-003: {observed}; only option {marked} matches");
return 0;

string Recorded()
{
    lock (recording) return recording.ToString();
}

async Task RelayAsync(int port)
{
    while (true)
    {
        var from = (await relay.AcceptTcpClientAsync()).GetStream();
        var upstream = new TcpClient();
        await upstream.ConnectAsync(IPAddress.Loopback, port);
        var to = upstream.GetStream();
        _ = to.CopyToAsync(from);
        _ = Task.Run(async () =>
        {
            var buffer = new byte[4096];
            while (await from.ReadAsync(buffer) is > 0 and var count)
            {
                lock (recording) recording.Append(Encoding.UTF8.GetString(buffer, 0, count));
                await to.WriteAsync(buffer.AsMemory(0, count));
            }
        });
    }
}

static X509Certificate2 SelfSigned(string host)
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
}

record Order(string Product);
