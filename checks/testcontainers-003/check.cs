#:package Testcontainers@4.17.0
#:property PublishAot=false

// Check for testcontainers-003 (marked answer: b). Needs Docker.
// Builds an image without a HEALTHCHECK that logs `Starting`, sleeps for 3 seconds and then answers every request on
// port 8080. The question's code must fail, because the connection is closed. An option matches if the container starts
// with its wait strategy and the first request after that succeeds. As a control, a check of the port inside the
// container must wait until the service listens.

using System.Diagnostics;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;

const string marked = "b";

var folder = Directory.CreateTempSubdirectory("testcontainers-003-").FullName;
var catalogImage = $"quiztime-testcontainers-003:{Guid.NewGuid():N}";
try
{
    await File.WriteAllTextAsync(Path.Combine(folder, "serve.sh"), """
        echo Starting
        sleep 3
        exec nc -lk -p 8080 -e sh /answer.sh
        """);
    await File.WriteAllTextAsync(Path.Combine(folder, "answer.sh"), """
        while read -r line && [ ${#line} -gt 1 ]; do :; done
        printf 'HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n[]'
        """);
    await File.WriteAllTextAsync(Path.Combine(folder, "Dockerfile"), """
        FROM redis:8.4-alpine
        COPY serve.sh answer.sh /
        ENTRYPOINT ["sh", "/serve.sh"]
        """);
    Docker("build", "-q", "-t", catalogImage, folder);

    var question = await OutcomeAsync(QuestionAsync);
    var inside = await OutcomeAsync(() => WithAsync(wait => wait.UntilInternalTcpPortIsAvailable(8080)));
    var results = new Dictionary<string, string>
    {
        ["a"] = await OutcomeAsync(() => WithAsync(wait => wait.UntilExternalTcpPortIsAvailable(8080))),
        ["b"] = await OutcomeAsync(() => WithAsync(wait => wait.UntilHttpRequestIsSucceeded(request => request.ForPort(8080).ForPath("/health")))),
        ["c"] = await OutcomeAsync(() => WithAsync(wait => wait.UntilMessageIsLogged("Starting"))),
        ["d"] = await OutcomeAsync(() => WithAsync(wait => wait.UntilContainerIsHealthy())),
    };

    var controls = question == "connection closed" && inside == "answered";
    var observed = $"the question's code: {question}; port checked inside: {inside}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
    var matching = results.Where(r => controls && r.Value == "answered").Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL testcontainers-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS testcontainers-003: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Docker("image", "rm", "--force", catalogImage);
    Directory.Delete(folder, recursive: true);
}

static async Task<string> OutcomeAsync(Func<Task<string>> run)
{
    try
    {
        await run();
        return "answered";
    }
    catch (OperationCanceledException)
    {
        return "not started after 10 seconds";
    }
    catch (HttpRequestException exception) when (exception.InnerException is IOException or SocketException { SocketErrorCode: SocketError.ConnectionReset })
    {
        // Docker's proxy closes the connection after accepting it, which can also surface while the client still connects.
        // A refused connection is something else, and must not count.
        return "connection closed";
    }
}

async Task<string> WithAsync(Func<IWaitForContainerOS, IWaitForContainerOS> strategy)
{
    await using var catalog = new ContainerBuilder(catalogImage)
        .WithPortBinding(8080, true)
        .WithWaitStrategy(strategy(Wait.ForUnixContainer()))
        .Build();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await catalog.StartAsync(timeout.Token);

    using var http = new HttpClient();
    return await http.GetStringAsync($"http://{catalog.Hostname}:{catalog.GetMappedPublicPort(8080)}/products");
}

async Task<string> QuestionAsync()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
await using var catalog = new ContainerBuilder(catalogImage)
    .WithPortBinding(8080, true)
    .Build();
await catalog.StartAsync();

using var http = new HttpClient();
var port = catalog.GetMappedPublicPort(8080);
var products = await http.GetStringAsync($"http://{catalog.Hostname}:{port}/products");
// --- end snippet statements ---
#pragma warning restore format
    return products;
}

static void Docker(params string[] arguments)
{
    using var docker = Process.Start(new ProcessStartInfo("docker", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
    var output = docker.StandardOutput.ReadToEndAsync();
    var errors = docker.StandardError.ReadToEnd();
    docker.WaitForExit();
    if (docker.ExitCode != 0) throw new InvalidOperationException($"docker {arguments[0]} failed: {errors}{output.Result}");
}
