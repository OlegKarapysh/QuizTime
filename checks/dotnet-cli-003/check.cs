#:property PublishAot=false

// Check for dotnet-cli-003 (marked answer: d).
// Publishes a small app with the question's command, but for the platform of this machine, and once more without
// --self-contained. Each app prints where its runtime is and which version it has. Option a needs an app without
// managed code. Option b needs another version in runtimeconfig.json to make a difference for the question's app. Option
// c needs an app that takes the older of two installed patches, so a copy of the installed runtime gets a second folder
// with the name 10.0.0. Option d needs a runtime inside the published folder.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

const string marked = "d";

var folder = Directory.CreateTempSubdirectory("dotnet-cli-003-").FullName;
try
{
    File.WriteAllText(Path.Combine(folder, "Shop.Orders.csproj"), """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
        </Project>
        """);
    File.WriteAllText(Path.Combine(folder, "Program.cs"), """
        System.Console.WriteLine($"{System.Environment.Version}|{typeof(object).Assembly.Location}");
        """);

    var rid = RuntimeInformation.RuntimeIdentifier;
    var platform = rid.StartsWith("osx") || rid.StartsWith("win") || rid.StartsWith("linux") ? rid : $"linux-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";
    Run("dotnet", "publish", "-c", "Release", "-r", platform, "--self-contained", "-o", "out");
    Run("dotnet", "publish", "-c", "Release", "-r", platform, "--no-self-contained", "-o", "out-shared");

    var (_, selfContainedRuntime) = Start("out");
    var (sharedVersion, sharedRuntime) = Start("out-shared");
    var installed = Run("dotnet", "--list-runtimes").Split('\n')
        .Where(line => line.StartsWith("Microsoft.NETCore.App 10.0.") && !line.Contains('-'))
        .Select(line => Version.Parse(line.Split(' ')[1])).Max()!;
    var managed = AssemblyName.GetAssemblyName(Path.Combine(folder, "out", "Shop.Orders.dll")).Name == "Shop.Orders";

    var ownRuntime = IsInside(selfContainedRuntime, "out");
    var sharedIsInstalled = !IsInside(sharedRuntime, "out-shared");

    // The question's app with other versions in its runtimeconfig.json.
    var configFile = Path.Combine(folder, "out", "Shop.Orders.runtimeconfig.json");
    var config = JsonNode.Parse(File.ReadAllText(configFile))!;
    var included = config["runtimeOptions"]!["includedFrameworks"]![0]!;
    var configured = included["version"]!.ToString();
    var afterEdit = new List<(string Version, string Runtime)>();
    foreach (var other in new[] { "10.0.0", "10.0.99" })
    {
        included["version"] = other;
        File.WriteAllText(configFile, config.ToJsonString());
        afterEdit.Add(Start("out"));
    }

    var configDecides = afterEdit.Any(run => run != (configured, selfContainedRuntime));

    // The other app on a server with two patches: the newest one, and one in a folder with an older version.
    var newestFolder = Path.GetDirectoryName(sharedRuntime)!;
    var server = Path.Combine(folder, "server");
    Copy(Path.Combine(newestFolder, "../../../host"), Path.Combine(server, "host"));
    Copy(newestFolder, Path.Combine(server, "shared/Microsoft.NETCore.App/10.0.0"));
    var withOldOnly = VersionFolder(Start("out-shared", server).Runtime);
    Copy(newestFolder, Path.Combine(server, "shared/Microsoft.NETCore.App", installed.ToString()));
    var withBoth = VersionFolder(Start("out-shared", server).Runtime);

    var controls = sharedIsInstalled && configured == installed.ToString() && installed > new Version(10, 0, 0) && withOldOnly == "10.0.0";
    var observed = $"with --self-contained the runtime is in the published folder: {ownRuntime}, the app is managed code: {managed}; "
        + $"its runtimeconfig.json names {configured}, another version there makes a difference: {configDecides}; "
        + $"without it the app uses the installed runtime: {sharedIsInstalled}, version {sharedVersion}, from 10.0.0 and {installed} it takes {withBoth}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = !managed,
        ["b"] = configDecides,
        ["c"] = withBoth == "10.0.0",
        ["d"] = ownRuntime && sharedIsInstalled,
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL dotnet-cli-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS dotnet-cli-003: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(folder, recursive: true);
}

// DOTNET_ROOT tells a framework-dependent app where the runtimes are.
(string Version, string Runtime) Start(string published, string? dotnetRoot = null)
{
    var parts = RunWith(dotnetRoot, Path.Combine(folder, published, "Shop.Orders")).Trim().Split('|');
    return (parts[0], parts[1]);
}

static string VersionFolder(string runtime) => Path.GetFileName(Path.GetDirectoryName(runtime))!;

static void Copy(string from, string to)
{
    foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
}

bool IsInside(string file, string published) => Path.GetFullPath(file).Contains(Path.Combine(Path.GetFileName(folder), published) + Path.DirectorySeparatorChar);

string Run(params string[] command) => RunWith(null, command);

string RunWith(string? dotnetRoot, params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    if (dotnetRoot is not null) start.Environment["DOTNET_ROOT"] = start.Environment[$"DOTNET_ROOT_{RuntimeInformation.OSArchitecture.ToString().ToUpperInvariant()}"] = dotnetRoot;
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException(output + errors.Result);
}
