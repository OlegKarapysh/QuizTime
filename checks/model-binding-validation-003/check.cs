#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// Check for model-binding-validation-003 (marked answers: b, d, e).
// Runs an [ApiController] on Kestrel with one action for the question's type and one per option. Each gets a body
// without a discount and one with a discount of 0. An option is right if the first gets a 400 and the second a 200.
// The question's own type must accept both and turn the missing discount into 0.

using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

string[] marked = ["b", "d", "e"];

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllers().AddApplicationPart(typeof(LinesController).Assembly);
await using var app = builder.Build();
app.MapControllers();
await app.StartAsync();
using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

var question = await PostAsync("question");
var results = new Dictionary<string, (string Missing, string Zero)>();
foreach (var id in new[] { "a", "b", "c", "d", "e" }) results[id] = await PostAsync(id);
await app.StopAsync();

const string accepted = "200 {\"sku\":\"A-1\",\"discount\":0}";
var observed = $"missing/zero: question {question.Missing[..3]}/{question.Zero[..3]}, "
    + string.Join(", ", results.Select(r => $"{r.Key} {r.Value.Missing[..3]}/{r.Value.Zero[..3]}"));
var matching = results
    .Where(r => question == (accepted, accepted) && r.Value.Missing.StartsWith("400") && r.Value.Zero == accepted)
    .Select(r => r.Key).ToArray();

if (!matching.SequenceEqual(marked))
{
    Console.Error.WriteLine($"FAIL model-binding-validation-003: {observed}; true options [{string.Join(", ", matching)}]; marked [{string.Join(", ", marked)}]");
    return 1;
}

Console.WriteLine($"PASS model-binding-validation-003: {observed}; exactly the marked options [{string.Join(", ", marked)}] are true");
return 0;

async Task<(string Missing, string Zero)> PostAsync(string action) =>
    (await SendAsync(action, "{\"sku\":\"A-1\"}"), await SendAsync(action, "{\"sku\":\"A-1\",\"discount\":0}"));

async Task<string> SendAsync(string action, string json)
{
    using var body = new StringContent(json, Encoding.UTF8, "application/json");
    using var response = await http.PostAsync($"/lines/{action}", body);
    return $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";
}

[ApiController]
[Route("lines")]
public class LinesController : ControllerBase
{
    [HttpPost("question")] public IActionResult Question(OrderLineRequest line) => Ok(line);
    [HttpPost("a")] public IActionResult A(LineA line) => Ok(line);
    [HttpPost("b")] public IActionResult B(LineB line) => Ok(line);
    [HttpPost("c")] public IActionResult C(LineC line) => Ok(line);
    [HttpPost("d")] public IActionResult D(LineD line) => Ok(line);
    [HttpPost("e")] public IActionResult E(LineE line) => Ok(line);
}

public class LineA
{
    public string Sku { get; set; } = "";
    [Required] public decimal Discount { get; set; }
}

public class LineB
{
    public string Sku { get; set; } = "";
    [Required] public decimal? Discount { get; set; }
}

public class LineC
{
    public string Sku { get; set; } = "";
    [BindRequired] public decimal Discount { get; set; }
}

public class LineD
{
    public string Sku { get; set; } = "";
    [JsonRequired] public decimal Discount { get; set; }
}

public class LineE
{
    public string Sku { get; set; } = "";
    public required decimal Discount { get; set; }
}

// --- snippet types ---
public class OrderLineRequest
{
    public string Sku { get; set; } = "";
    public decimal Discount { get; set; }
}
