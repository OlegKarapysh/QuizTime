#:sdk Microsoft.NET.Sdk.Web

// Check for rbac-001 (marked answer: b).
// Builds each option's policy and evaluates it with ASP.NET Core's own authorization service for every combination of
// the three roles, one role claim per role. The rule in the question lets in Billing together with Admin or Auditor,
// and exactly one option may agree with it for all eight users.

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

const string marked = "b";
var policies = new Dictionary<string, Action<AuthorizationPolicyBuilder>>
{
    ["a"] = policy => policy.RequireRole("Billing", "Admin").RequireRole("Billing", "Auditor"),
    ["b"] = policy => policy.RequireRole("Billing").RequireRole("Admin", "Auditor"),
    ["c"] = policy => policy.RequireRole("Billing").RequireRole("Admin").RequireRole("Auditor"),
    ["d"] = policy => policy.RequireRole("Billing").RequireRole("Admin,Auditor"),
};

var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
var authorization = services.GetRequiredService<IAuthorizationService>();
string[] roles = ["Billing", "Admin", "Auditor"];
var users = Enumerable.Range(0, 8).Select(bits => roles.Where((_, i) => (bits & (1 << i)) != 0).ToArray()).ToArray();
var expected = Describe(users.Where(u => u.Contains("Billing") && (u.Contains("Admin") || u.Contains("Auditor"))));

var admitted = new Dictionary<string, string>();
foreach (var (id, configure) in policies)
{
    var builder = new AuthorizationPolicyBuilder();
    configure(builder);
    var policy = builder.Build();
    var passed = new List<string[]>();
    foreach (var user in users)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(user.Select(role => new Claim(ClaimTypes.Role, role)), "test"));
        if ((await authorization.AuthorizeAsync(principal, null, policy)).Succeeded) passed.Add(user);
    }
    admitted[id] = Describe(passed);
}

var observed = $"rule admits {expected}; {string.Join("; ", admitted.Select(a => $"{a.Key} admits {a.Value}"))}";
var matching = admitted.Where(a => a.Value == expected).Select(a => a.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL rbac-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS rbac-001: {observed}; only option {marked} matches");
return 0;

static string Describe(IEnumerable<string[]> admittedUsers) =>
    string.Join(", ", admittedUsers.Select(u => string.Join("+", u))) is { Length: > 0 } text ? text : "nobody";
