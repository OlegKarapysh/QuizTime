#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.Mvc.Testing@10.0.16
#:package xunit.v3.assert@4.0.4
#:property PublishAot=false

// Check for webapplicationfactory-002 (marked answer: d).
// This file is both the app, with cookie authentication and a protected page, and the test. The question's test must
// fail as quoted. b and a need the client to see the orders, and c needs the page to be open in Development, where
// the factory runs the app. A client that doesn't follow redirects must get the 302.

using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;
using Xunit.Sdk;

const string marked = "d";

// Started by the factory, this file is the Shop.
if (args.Length > 0)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Logging.ClearProviders();
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => o.LoginPath = "/login");
    builder.Services.AddAuthorization();
    var app = builder.Build();
    app.MapGet("/login", () => "please sign in");
    app.MapGet("/orders", () => "your orders").RequireAuthorization();
    app.Run();
    return 0;
}

// The factory looks for a solution file to find the app's content root. A file-based app has none, so say where it is.
Environment.SetEnvironmentVariable(
    $"ASPNETCORE_TEST_CONTENTROOT_{typeof(Program).Assembly.GetName().Name!.ToUpperInvariant()}", AppContext.BaseDirectory);

await using var factory = new WebApplicationFactory<Program>();
var failure = "";
try
{
    await TestAsync();
}
catch (EqualException exception)
{
    failure = string.Join(", ", exception.Message.Split('\n').Skip(1).Select(line => string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries))));
}

var followed = await factory.CreateClient().GetAsync("/orders");
var page = await followed.Content.ReadAsStringAsync();
var plain = await factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).GetAsync("/orders");
var development = factory.Services.GetRequiredService<IHostEnvironment>().IsDevelopment();

var controls = failure.Contains("Expected: 302") && failure.Contains("Actual: 200") && development;
var observed = $"the test fails with [{failure.Trim(',', ' ')}]; the client gets [{page}] from {followed.RequestMessage!.RequestUri!.PathAndQuery}; "
    + $"without following redirects it gets {(int)plain.StatusCode} to {plain.Headers.Location?.PathAndQuery}, in Development too";
var options = new Dictionary<string, bool>
{
    ["a"] = page == "your orders",
    ["b"] = page == "your orders",
    ["c"] = plain.StatusCode == HttpStatusCode.OK,
    ["d"] = page == "please sign in" && plain.StatusCode == HttpStatusCode.Redirect,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL webapplicationfactory-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS webapplicationfactory-002: {observed}; only option {marked} matches");
return 0;

#pragma warning disable format
async Task TestAsync()
{
// --- snippet statements ---
var client = factory.CreateClient();

var response = await client.GetAsync("/orders");

Assert.Equal(302, (int)response.StatusCode);
// --- end snippet statements ---
}
#pragma warning restore format
