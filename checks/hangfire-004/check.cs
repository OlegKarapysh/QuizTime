#:sdk Microsoft.NET.Sdk.Web
#:package Hangfire.AspNetCore@1.8.25
#:package Hangfire.InMemory@1.0.0
#:package Newtonsoft.Json@13.0.4
#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for hangfire-004 (marked answer: a). Needs Docker.
// Runs this program as the app in a container, because a request from outside the container isn't local for the app. The
// question's app must show the dashboard to a request from inside the container, refuse a signed-in admin outside with a
// 403, and still serve another page. Option a needs an authorization filter to let the admin in, option b needs the
// Development environment to do so, option c needs the dashboard before UseAuthorization, and option d needs the role
// that it names. With the filter, a signed-in customer must still get a 403.

using System.Net;
using System.Security.Claims;
using DotNet.Testcontainers.Builders;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

const string marked = "a";
const int question = 8080, development = 8081, dashboardFirst = 8082, withFilter = 8083;

if (args is ["app"])
{
    await Task.WhenAll(
        RunAppAsync(question, "Production", UseQuestion),
        RunAppAsync(development, "Development", UseQuestion),
        RunAppAsync(dashboardFirst, "Production", app =>
        {
            app.UseAuthentication();
            app.UseHangfireDashboard("/hangfire");
            app.UseAuthorization();
            app.MapControllers();
        }),
        RunAppAsync(withFilter, "Production", app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseHangfireDashboard("/hangfire", new DashboardOptions { Authorization = [new AdminsOnly()] });
            app.MapControllers();
        }));
    return 0;
}

if (args is ["local-request"])
{
    using var http = new HttpClient();
    Console.WriteLine((int)(await http.GetAsync($"http://localhost:{question}/hangfire")).StatusCode);
    return 0;
}

var assembly = $"/app/{Path.GetFileName(typeof(AdminsOnly).Assembly.Location)}";
await using var container = new ContainerBuilder("mcr.microsoft.com/dotnet/aspnet:10.0")
    .WithResourceMapping(DirectoryPath.Of(AppContext.BaseDirectory), DirectoryPath.Of("/app"))
    .WithEntrypoint("dotnet", assembly, "app")
    .WithPortBinding(question, true).WithPortBinding(development, true).WithPortBinding(dashboardFirst, true).WithPortBinding(withFilter, true)
    .WithWaitStrategy(Array.ConvertAll([question, development, dashboardFirst, withFilter], port => (ushort)port)
        .Aggregate(Wait.ForUnixContainer(), (wait, port) => wait.UntilHttpRequestIsSucceeded(request => request.ForPort(port).ForPath("/sign-in"))))
    .Build();
await container.StartAsync();

var local = (await container.ExecAsync(["dotnet", assembly, "local-request"])).Stdout.Trim();
var admin = await RequestAsync(question, "Admin");
var namedRole = await RequestAsync(question, "HangfireAdmin");
var inDevelopment = await RequestAsync(development, "Admin");
var beforeAuthorization = await RequestAsync(dashboardFirst, "Admin");
var filterForAdmin = await RequestAsync(withFilter, "Admin");
var filterForCustomer = await RequestAsync(withFilter, "Customer");

var controls = local == "200" && admin is { Page: 200, Dashboard: 403, Anonymous: 401 } && filterForCustomer.Dashboard == 403;
var matching = new Dictionary<string, bool>
{
    ["a"] = filterForAdmin.Dashboard == 200,
    ["b"] = inDevelopment.Dashboard == 200,
    ["c"] = beforeAuthorization.Dashboard == 200,
    ["d"] = namedRole.Dashboard == 200,
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"dashboard for a local request: {local}; for an admin from outside: {admin.Dashboard}, orders page: {admin.Page}, not signed in: {admin.Anonymous}; "
    + $"with a filter: {filterForAdmin.Dashboard}, for a customer: {filterForCustomer.Dashboard}; in Development: {inDevelopment.Dashboard}; "
    + $"before UseAuthorization: {beforeAuthorization.Dashboard}; with the role HangfireAdmin: {namedRole.Dashboard}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL hangfire-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS hangfire-004: {observed}; only option {marked} matches");
return 0;

async Task<(int Page, int Dashboard, int Anonymous)> RequestAsync(int port, string role)
{
    using var http = new HttpClient { BaseAddress = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(port)}") };
    var anonymous = await http.GetAsync("/hangfire");
    (await http.GetAsync($"/sign-in?role={role}")).EnsureSuccessStatusCode();
    var page = await http.GetAsync("/orders");
    var dashboard = await http.GetAsync("/hangfire");
    return ((int)page.StatusCode, (int)dashboard.StatusCode, (int)anonymous.StatusCode);
}

static async Task RunAppAsync(int port, string environment, Action<WebApplication> usePipeline)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
    builder.WebHost.UseUrls($"http://*:{port}");
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
    builder.Services.AddAuthorization();
    builder.Services.AddControllers();
    builder.Services.AddHangfire(c => c.UseInMemoryStorage());
    await using var app = builder.Build();
    usePipeline(app);
    app.MapGet("/sign-in", (HttpContext http, string role = "") =>
        http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"))));
    app.MapGet("/orders", () => "orders").RequireAuthorization();
    await app.RunAsync();
}

static void UseQuestion(WebApplication app)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
app.UseAuthentication();
app.UseAuthorization();
app.UseHangfireDashboard("/hangfire");
app.MapControllers();
// --- end snippet statements ---
#pragma warning restore format
}

sealed class AdminsOnly : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context) => context.GetHttpContext().User.IsInRole("Admin");
}
