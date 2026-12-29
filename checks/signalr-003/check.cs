#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.AspNetCore.SignalR.Client@10.0.16
#:property PublishAot=false

// Check for signalr-003 (marked answer: b).
// Runs the question's hub on Kestrel with a single client that calls Join, waits for it and calls Send. The name must
// be guest, although no other client exists; with one shared object, as in a, it would be Ann. d needs a Join that
// returns a Task to work and c a public property. Context.Items must keep the name.

using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

const string marked = "b";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSignalR();
await using var app = builder.Build();
app.MapHub<SupportHub>("/chat");
app.MapHub<PropertyHub>("/chat-property");
app.MapHub<TaskHub>("/chat-task");
app.MapHub<ItemsHub>("/chat-items");
await app.StartAsync();

// Each hub has one client only, so nobody else can change the name.
var question = await ChatAsync("/chat");
var property = await ChatAsync("/chat-property");
var task = await ChatAsync("/chat-task");
var items = await ChatAsync("/chat-items");

var controls = question == "guest";
var observed = $"with a single client that joined as Ann the message comes from {question}; with a public property {property}, "
    + $"with a Join that returns a Task {task}, with Context.Items {items}";
var options = new Dictionary<string, bool>
{
    ["a"] = question == "Ann",
    ["b"] = items == "Ann" && property == "guest" && task == "guest",
    ["c"] = property == "Ann",
    ["d"] = task == "Ann",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL signalr-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS signalr-003: {observed}; only option {marked} matches");
return 0;

async Task<string> ChatAsync(string path)
{
    var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var client = new HubConnectionBuilder().WithUrl(app.Urls.First() + path).Build();
    client.On<string, string>("Message", (from, _) => name.TrySetResult(from));
    await client.StartAsync();
    await client.InvokeAsync("Join", "Ann");
    await client.InvokeAsync("Send", "Hello");
    return await name.Task.WaitAsync(TimeSpan.FromSeconds(20));
}

public class PropertyHub : Hub
{
    public string Name { get; set; } = "guest";

    public void Join(string name) => Name = name;

    public Task Send(string text) => Clients.All.SendAsync("Message", Name, text);
}

public class TaskHub : Hub
{
    private string _name = "guest";

    public async Task Join(string name)
    {
        await Task.Yield();
        _name = name;
    }

    public Task Send(string text) => Clients.All.SendAsync("Message", _name, text);
}

public class ItemsHub : Hub
{
    public void Join(string name) => Context.Items["name"] = name;

    public Task Send(string text) => Clients.All.SendAsync("Message", Context.Items["name"], text);
}

// --- snippet types ---
public class SupportHub : Hub
{
    private string _name = "guest";

    public void Join(string name) => _name = name;

    public Task Send(string text) =>
        Clients.All.SendAsync("Message", _name, text);
}
