#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Microsoft.AspNetCore.Authentication.JwtBearer@10.0.16

// Check for cbac-003 (marked answer: c).
// Registers the question's handlers unchanged and calls /entry on Kestrel (Production, a loopback port) with the three
// tokens, once with the handlers registered in the question's order and once the other way round. Both runs must give
// the same statuses, and exactly one option must list them. Control: a copy of the second handler without the else
// line lets all three in, as the explanation says.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

const string marked = "c";
var options = new Dictionary<string, string>
{
    ["a"] = "200, 200, 200",
    ["b"] = "200, 403, 200",
    ["c"] = "403, 200, 200",
    ["d"] = "403, 403, 200",
};

var key = new SymmetricSecurityKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
var statuses = await CallEntry(new BadgeHandler(), new VisitorPassHandler());
var otherOrder = await CallEntry(new VisitorPassHandler(), new BadgeHandler());
var withoutFail = await CallEntry(new BadgeHandler(), new QuietVisitorPassHandler());

var observed = $"Ana, Ben and Cleo get {statuses}; with the handlers registered the other way round {otherOrder}; without Fail {withoutFail}";
var matching = options.Where(o => o.Value == statuses).Select(o => o.Key).ToArray();

if (otherOrder != statuses || withoutFail != "200, 200, 200" || matching is not [marked])
{
    Console.Error.WriteLine($"FAIL cbac-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS cbac-003: {observed}; only option {marked} matches");
return 0;

async Task<string> CallEntry(params IAuthorizationHandler[] handlers)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddAuthentication().AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = "https://id.example.com",
        ValidAudience = "warehouse",
        IssuerSigningKey = key,
    });
    builder.Services.AddAuthorization();
    foreach (var handler in handlers) builder.Services.AddSingleton(handler);
    var app = builder.Build();
    app.MapGet("/entry", () => "Welcome").RequireAuthorization(policy => policy.AddRequirements(new WarehouseEntry()));

    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    var result = new List<int>();
    foreach (string[] claims in new string[][] { ["badge_id"], ["visitor_pass"], ["badge_id", "visitor_pass"] })
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://id.example.com",
            Audience = "warehouse",
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = claims.ToDictionary(c => c, object (_) => "17"),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/entry");
        request.Headers.Authorization = new("Bearer", token);
        using var response = await client.SendAsync(request);
        result.Add((int)response.StatusCode);
    }
    await app.StopAsync();
    return string.Join(", ", result);
}

class QuietVisitorPassHandler : AuthorizationHandler<WarehouseEntry>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, WarehouseEntry requirement)
    {
        if (context.User.HasClaim(c => c.Type == "visitor_pass")) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

// --- snippet types ---
class WarehouseEntry : IAuthorizationRequirement;

class BadgeHandler : AuthorizationHandler<WarehouseEntry>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, WarehouseEntry requirement)
    {
        if (context.User.HasClaim(c => c.Type == "badge_id")) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

class VisitorPassHandler : AuthorizationHandler<WarehouseEntry>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, WarehouseEntry requirement)
    {
        if (context.User.HasClaim(c => c.Type == "visitor_pass")) context.Succeed(requirement);
        else context.Fail();
        return Task.CompletedTask;
    }
}
