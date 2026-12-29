#:property PublishAot=false

// Check for docker-002 (marked answer: d). Needs Docker.
// Builds the question's Dockerfile and those of the options with Docker's layer cache, changes Program.cs, and builds
// again. The question is about the cache and not about .NET, so a small image with a stand-in for `dotnet` takes the
// place of both .NET images. The stand-in prints a line when a command would restore the packages, and like the real
// one, it can't publish with --no-restore if the restored file in obj is missing or comes from another computer. An
// option matches if the second build prints no such line. The question's Dockerfile must restore again. As a control,
// the marked change must fail without the question's .dockerignore file.

using System.Diagnostics;
using System.Runtime.CompilerServices;

const string marked = "d";

/* The question's Dockerfile:
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore
RUN dotnet publish -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Shop.Api.dll"]
*/

var root = Directory.CreateTempSubdirectory("docker-002-").FullName;
var stand = $"quiztime-docker-002:{Guid.NewGuid():N}";
try
{
    Write("stand-in/Dockerfile", "FROM busybox:1.37\nCOPY dotnet /bin/dotnet\nRUN chmod +x /bin/dotnet\n");
    Write("stand-in/dotnet", """
        #!/bin/sh
        case "$*" in
          *--no-restore*) grep -q "restored in the image" obj/project.assets.json || { echo "NETSDK1064"; exit 1; } ;;
          *) echo "PACKAGES RESTORED by dotnet $1"; mkdir -p obj; echo "restored in the image" > obj/project.assets.json ;;
        esac
        mkdir -p /app && ls > /app/files.txt
        """);
    Run(root, "docker", "build", "-q", "-t", stand, "stand-in");

    var dockerfile = ReadDockerfile();
    const string restore = "RUN dotnet restore\n";
    const string publish = "RUN dotnet publish -c Release --no-restore -o /app\n";
    var projectFileFirst = dockerfile.Replace("COPY . .\n" + restore, "COPY Shop.Api.csproj .\n" + restore + "COPY . .\n");
    var question = BuildTwice("question", dockerfile);
    var results = new Dictionary<string, (bool First, bool Second)>
    {
        ["a"] = BuildTwice("a", dockerfile.Replace(restore + publish, "RUN dotnet restore && dotnet publish -c Release --no-restore -o /app\n")),
        ["b"] = BuildTwice("b", dockerfile, restoreOutside: true),
        ["c"] = BuildTwice("c", dockerfile.Replace(restore + publish, "RUN dotnet publish -c Release -o /app\n")),
        ["d"] = BuildTwice("d", projectFileFirst),
    };

    string withoutIgnoreFile;
    try
    {
        BuildTwice("d-without-ignore-file", projectFileFirst, ignore: null);
        withoutIgnoreFile = "builds";
    }
    catch (InvalidOperationException e) when (e.Message.Contains("NETSDK1064"))
    {
        withoutIgnoreFile = "fails";
    }

    var controls = question == (true, true) && results.Values.All(r => r.First) && withoutIgnoreFile == "fails";
    var observed = $"after a change of Program.cs, the question's build restores again: {question.Second}; "
        + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value.Second}")) + $"; d without .dockerignore {withoutIgnoreFile}";
    var matching = results.Where(r => controls && !r.Value.Second).Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL docker-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS docker-002: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
    Process.Start(new ProcessStartInfo("docker", ["image", "rm", "-f", stand]) { RedirectStandardOutput = true, RedirectStandardError = true })!.WaitForExit();
}

(bool First, bool Second) BuildTwice(string name, string dockerfile, string? ignore = "bin\nobj\n", bool restoreOutside = false)
{
    // The project file is new in each run, so that no layer of an earlier run fits.
    Write($"{name}/Shop.Api.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk.Web\"><!-- {Guid.NewGuid()} --></Project>");
    Write($"{name}/Program.cs", "// first version");
    Write($"{name}/obj/project.assets.json", "restored on the computer");
    Write($"{name}/Dockerfile", dockerfile);
    if (ignore is not null) Write($"{name}/.dockerignore", ignore);

    var first = Build();
    Write($"{name}/Program.cs", "// second version");
    if (restoreOutside) Write($"{name}/obj/project.assets.json", "restored on the computer again");
    return (first, Build());

    bool Build() => Run(Path.Combine(root, name), "docker", "build", "--progress=plain", "--output", "type=cacheonly",
        "--build-context", $"mcr.microsoft.com/dotnet/sdk:10.0=docker-image://{stand}",
        "--build-context", $"mcr.microsoft.com/dotnet/aspnet:10.0=docker-image://{stand}", ".")
        .Split('\n').Any(line => line.StartsWith('#') && line.Contains(" PACKAGES RESTORED by dotnet "));
}

void Write(string file, string text)
{
    var path = Path.Combine(root, file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text.ReplaceLineEndings("\n"));
}

static string Run(string folder, params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd() + errors.Result;
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"{string.Join(' ', command)}: {output}");
}

static string ReadDockerfile([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    var start = Array.FindIndex(lines, line => line.StartsWith("FROM "));
    return string.Join('\n', lines[start..Array.IndexOf(lines, "*/")]) + "\n";
}
