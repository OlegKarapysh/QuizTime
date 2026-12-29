#:sdk Microsoft.NET.Sdk.Web

// Check for mitm-002 (marked answer: b).
// Runs the question's callback unchanged against Kestrel HTTPS servers. The client calls https://localhost, which stands
// in for billing.shop.test. Reports has a certificate for another name from the Shop's root; a foreign server has one for
// the right name from another root. The call to Reports must succeed only for option b, and option d also needs the
// foreign server to be accepted. As a control, SslOptions.CertificateChainPolicy with the same root must accept Billing
// and refuse Reports.

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

const string marked = "b";

using var shopRoot = Root("Shop root");
using var foreignRoot = Root("Foreign root");
await using var billing = await StartAsync(Issue(shopRoot, "localhost"));
await using var reports = await StartAsync(Issue(shopRoot, "reports.shop.test"));
await using var foreign = await StartAsync(Issue(foreignRoot, "localhost"));

using var handler = new HttpClientHandler();

// --- snippet statements ---
handler.ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
{
    using var chain = new X509Chain();
    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
    chain.ChainPolicy.CustomTrustStore.Add(shopRoot);
    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

    return certificate is not null && chain.Build(certificate);
};
// --- end snippet statements ---

var policy = new X509ChainPolicy
{
    TrustMode = X509ChainTrustMode.CustomRootTrust,
    RevocationMode = X509RevocationMode.NoCheck,
    CustomTrustStore = { shopRoot },
};
using var withPolicy = new SocketsHttpHandler { SslOptions = { CertificateChainPolicy = policy } };

var toBilling = await CallAsync(handler, billing);
var toReports = await CallAsync(handler, reports);
var toForeign = await CallAsync(handler, foreign);
var policyControl = await CallAsync(withPolicy, billing) && !await CallAsync(withPolicy, reports) && !await CallAsync(withPolicy, foreign);

var observed = $"accepted: Billing {toBilling}, Reports {toReports}, foreign root {toForeign}; chain policy control {(policyControl ? "holds" : "fails")}";
var options = new Dictionary<string, bool>
{
    ["a, c"] = !toReports,
    ["b"] = toReports && !toForeign,
    ["d"] = toReports && toForeign,
};
var matching = options.Where(o => toBilling && policyControl && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL mitm-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS mitm-002: {observed}; only option {marked} matches");
return 0;

static async Task<bool> CallAsync(HttpMessageHandler handler, WebApplication server)
{
    using var client = new HttpClient(handler, disposeHandler: false);
    try
    {
        using var response = await client.GetAsync($"https://localhost:{new Uri(server.Urls.First()).Port}/");
        return response.IsSuccessStatusCode;
    }
    catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError)
    {
        return false;
    }
}

static async Task<WebApplication> StartAsync(X509Certificate2 certificate)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
    var app = builder.Build();
    app.MapGet("/", () => "ok");
    await app.StartAsync();
    return app;
}

static X509Certificate2 Root(string name)
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
    return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
}

static X509Certificate2 Issue(X509Certificate2 root, string host)
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddDnsName(host);
    request.CertificateExtensions.Add(names.Build());
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
    using var certificate = request.Create(root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), RandomNumberGenerator.GetBytes(8));
    using var withKey = certificate.CopyWithPrivateKey(key);
    return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx), null);
}
