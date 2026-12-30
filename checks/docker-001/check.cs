#:property PublishAot=false

// Check for docker-001 (marked answer: b). Needs Docker.
// Builds the question's image from this file's Dockerfile and runs it with one change at a time. Each time, it sends a
// request to the published port and one from inside the container. The question's container must answer only inside.
// Option a needs EXPOSE to help, option c needs a request without a proxy to fail always, and option d needs the port
// to be closed inside the container too. Option b needs an address for all interfaces to make the difference. Without
// the ENV line, the app must use the port that the .NET image sets, and answer outside too.

using System.Diagnostics;
using System.Runtime.CompilerServices;

const string marked = "b";

/* The question's Dockerfile:
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY out .
USER $APP_UID
ENV ASPNETCORE_URLS=http://localhost:8080
ENTRYPOINT ["dotnet", "Shop.Api.dll"]
*/

var folder = Directory.CreateTempSubdirectory("docker-001-").FullName;
var image = $"quiztime-docker-001:{Guid.NewGuid():N}";
var imageWithoutEnv = $"{image}-without-env";
try
{
    File.WriteAllText(Path.Combine(folder, "Dockerfile"), ReadDockerfile());
    File.WriteAllText(Path.Combine(folder, "Dockerfile.without-env"), ReadDockerfile().Replace("ENV ASPNETCORE_URLS=http://localhost:8080\n", ""));
    File.WriteAllText(Path.Combine(folder, "Shop.Api.csproj"), """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
        </Project>
        """);
    // With the argument "probe", the same app sends a request from inside the container.
    File.WriteAllText(Path.Combine(folder, "Program.cs"), """
        if (args is ["probe"])
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            try
            {
                Console.WriteLine(await http.GetStringAsync("http://localhost:8080/"));
            }
            catch (Exception)
            {
                Console.WriteLine("no answer");
            }

            return;
        }

        var app = WebApplication.Create(args);
        app.MapGet("/", () => $"orders, root: {Environment.IsPrivilegedProcess}");
        app.Run();
        """);
    Run("dotnet", "publish", "Shop.Api.csproj", "-o", "out", "--no-self-contained", "-p:UseAppHost=false");
    Run("docker", "build", "-q", "-t", image, ".");
    Run("docker", "build", "-q", "-t", imageWithoutEnv, "-f", "Dockerfile.without-env", ".");
    var imageSetsPort = Run("docker", "image", "inspect", "--format", "{{json .Config.Env}}", imageWithoutEnv) is var env
        && env.Contains("\"ASPNETCORE_HTTP_PORTS=8080\"") && !env.Contains("ASPNETCORE_URLS");

    var question = await ProbeAsync(image);
    var exposed = await ProbeAsync(image, "--expose", "8080");
    var allInterfaces = await ProbeAsync(image, "-e", "ASPNETCORE_URLS=http://+:8080");
    var withoutEnv = await ProbeAsync(imageWithoutEnv);

    var controls = question.Outside == "no answer" && question.LogsLocalhost && imageSetsPort && withoutEnv.Outside == "orders, root: False";
    var observed = $"the question's container: outside [{question.Outside}], inside [{question.Inside}]; with the port exposed: outside [{exposed.Outside}]; "
        + $"with http://+:8080: outside [{allInterfaces.Outside}]; without the ENV line: outside [{withoutEnv.Outside}]";
    var options = new Dictionary<string, bool>
    {
        ["a"] = exposed.Outside != "no answer" || allInterfaces.Outside == "no answer",
        ["b"] = question.Inside == "orders, root: False" && allInterfaces.Outside == "orders, root: False",
        ["c"] = allInterfaces.Outside == "no answer",
        ["d"] = question.Inside == "no answer",
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL docker-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS docker-001: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(folder, recursive: true);
    Process.Start(new ProcessStartInfo("docker", ["image", "rm", "-f", image, imageWithoutEnv]) { RedirectStandardOutput = true, RedirectStandardError = true })!.WaitForExit();
}

async Task<(string Outside, string Inside, bool LogsLocalhost)> ProbeAsync(string probedImage, params string[] options)
{
    var container = Run(["docker", "run", "-d", "--rm", "-p", "127.0.0.1::8080", .. options, probedImage]).Trim();
    try
    {
        // Wait until the app answers inside the container. If it never does, that's the result.
        var inside = "no answer";
        for (var i = 0; i < 20 && inside == "no answer"; i++)
        {
            await Task.Delay(300);
            inside = Run("docker", "exec", container, "dotnet", "Shop.Api.dll", "probe").Trim();
        }

        var port = Run("docker", "port", container, "8080").Trim();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        string outside;
        try
        {
            outside = await http.GetStringAsync($"http://{port}/");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            outside = "no answer";
        }

        return (outside, inside, Run("docker", "logs", container).Contains("Now listening on: http://localhost:8080"));
    }
    finally
    {
        Run("docker", "stop", "-t", "1", container);
    }
}

string Run(params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"{string.Join(' ', command)}: {output}{errors.Result}");
}

static string ReadDockerfile([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    var start = Array.FindIndex(lines, line => line.StartsWith("FROM "));
    return string.Join('\n', lines[start..Array.IndexOf(lines, "*/")]) + "\n";
}
