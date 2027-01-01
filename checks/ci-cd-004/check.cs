#:property PublishAot=false

// Check for ci-cd-004 (marked answer: d). Needs Docker.
// Starts a registry (CNCF Distribution 3.1) and runs the question's commands for the releases 41 and 42, and then the
// commands with the change of each option, in a repository of its own. An option matches if release 41 can be pulled
// afterwards under a name that the commands gave it: one of the tags in the registry, or the label's value for option c.
// As a control, release 41 must still be there under its digest, without a tag.

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;

const string marked = "d";

// The question's code.
const string commands = """
    docker build -t registry.shop.example/shop-api:latest .
    docker push registry.shop.example/shop-api:latest
    """;

var folder = Directory.CreateTempSubdirectory("ci-cd-004-").FullName;
var (registry, address) = StartRegistry();
var images = new HashSet<string>();
try
{
    using var http = new HttpClient { BaseAddress = new Uri($"http://{address}") };
    await WaitForRegistryAsync();

    var question = await ReleaseTwiceAsync("question", commands);
    var stable = await ReleaseTwiceAsync("stable", commands.Replace(":latest", ":stable"));
    var noCache = await ReleaseTwiceAsync("no-cache", commands.Replace("docker build", "docker build --no-cache"));
    var label = await ReleaseTwiceAsync("label", commands.Replace("docker build", "docker build --label build=$BUILD_NUMBER"));
    var buildTag = await ReleaseTwiceAsync("build-tag", commands
        + "\ndocker tag registry.shop.example/shop-api:latest registry.shop.example/shop-api:$BUILD_NUMBER"
        + "\ndocker push registry.shop.example/shop-api:$BUILD_NUMBER");

    var controls = question.ByName == "latest: 42" && question.ByDigest == "41";
    var observed = $"names and releases with the question's commands [{question.ByName}], and release {question.ByDigest} by the old digest; "
        + $"a [{stable.ByName}]; b [{noCache.ByName}]; c [{label.ByName}], label {label.Label}; d [{buildTag.ByName}]";
    var options = new Dictionary<string, bool>
    {
        ["a"] = stable.ByName.Contains(": 41"),
        ["b"] = noCache.ByName.Contains(": 41"),
        ["c"] = label.ByName.Contains(": 41"),
        ["d"] = buildTag.ByName.Contains("41: 41"),
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL ci-cd-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS ci-cd-004: {observed}; only option {marked} matches");
    return 0;

    // Runs the commands for release 41 and for release 42, and then asks the registry for every name it knows.
    async Task<(string ByName, string ByDigest, string Label)> ReleaseTwiceAsync(string repository, string script)
    {
        var image = $"{address}/{repository}";
        var oldDigest = "";
        foreach (var build in new[] { "41", "42" })
        {
            File.WriteAllText(Path.Combine(folder, "Dockerfile"), $"FROM alpine:3.22\nRUN echo {build} > /release\nCMD [\"cat\", \"/release\"]\n");
            foreach (var line in script.Split('\n'))
            {
                var command = line.Trim().Replace("registry.shop.example/shop-api", image).Replace("$BUILD_NUMBER", build).Split(' ');
                foreach (var name in command.Where(part => part.StartsWith(image))) images.Add(name);
                Run(command);
            }

            if (build == "41") oldDigest = await DigestAsync(repository);
        }

        // The label's value is tried as a name too: 41 is what a server would have to ask for.
        var tags = (await http.GetFromJsonAsync<TagList>($"/v2/{repository}/tags/list"))!.Tags;
        var names = tags.Union(["41"]).Order().Select(tag => (Tag: tag, Release: Start($"{image}:{tag}")));
        var label = Run("docker", "image", "inspect", "--format", "{{index .Config.Labels \"build\"}}", $"{image}:{tags[0]}").Trim();
        return (string.Join(", ", names.Where(n => n.Release != "not found").Select(n => $"{n.Tag}: {n.Release}")), Start($"{image}@{oldDigest}"), label);
    }

    // What a server gets that has none of the images yet.
    string Start(string name)
    {
        images.Add(name);
        Remove(name);
        return TryRun("docker", "pull", "-q", name) is { ExitCode: 0 } ? Run("docker", "run", "--rm", name).Trim() : "not found";
    }

    async Task<string> DigestAsync(string repository)
    {
        var tag = (await http.GetFromJsonAsync<TagList>($"/v2/{repository}/tags/list"))!.Tags[0];
        using var request = new HttpRequestMessage(HttpMethod.Head, $"/v2/{repository}/manifests/{tag}");
        request.Headers.Accept.ParseAdd("application/vnd.oci.image.index.v1+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json");
        using var response = await http.SendAsync(request);
        return response.EnsureSuccessStatusCode().Headers.GetValues("Docker-Content-Digest").Single();
    }

    async Task WaitForRegistryAsync()
    {
        for (var i = 0; ; i++)
        {
            try
            {
                using var response = await http.GetAsync("/v2/");
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) when (i < 100)
            {
            }

            await Task.Delay(100);
        }
    }
}
finally
{
    foreach (var image in images) Remove(image);
    Run("docker", "stop", "-t", "1", registry);
    Directory.Delete(folder, recursive: true);
}

// Docker Desktop pushes to a port on localhost only if the port was named, so this picks a free one instead of Docker.
(string Container, string Address) StartRegistry()
{
    for (var attempt = 1; ; attempt++)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var freeAddress = listener.LocalEndpoint.ToString()!;
        listener.Stop();
        var (exitCode, output) = TryRun("docker", "run", "-d", "--rm", "-p", $"{freeAddress}:5000", "registry:3.1.5");
        if (exitCode == 0) return (output.Trim(), freeAddress);
        if (attempt == 5) throw new InvalidOperationException(output);
    }
}

void Remove(string image) => TryRun("docker", "image", "rm", "-f", image);

string Run(params string[] command)
{
    var (exitCode, output) = TryRun(command);
    return exitCode == 0 ? output : throw new InvalidOperationException($"{string.Join(' ', command)}: {output}");
}

(int ExitCode, string Output) TryRun(params string[] command)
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
    return (process.ExitCode, process.ExitCode == 0 ? output : output + errors.Result);
}

record TagList(string Name, string[] Tags);
