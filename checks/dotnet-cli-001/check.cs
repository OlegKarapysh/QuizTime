#:property PublishAot=false

// Check for dotnet-cli-001 (marked answer: c).
// Runs the question's commands and those of each option on a small solution. The test writes down the configuration of
// the Shop.Api that it runs on. An option matches if all commands succeed, the published Shop.Api is a Release build,
// and the test ran on a Release build too. With the question's commands, the last one must fail.

using System.Diagnostics;
using System.Reflection;

const string marked = "c";

var root = Directory.CreateTempSubdirectory("dotnet-cli-001-").FullName;
try
{
    var debug = CreateSolution("debug");
    Expect(Run(debug, "dotnet", "build", "Shop.slnx"));
    var beforeTests = Publish(debug, "--no-build");
    Expect(Run(debug, "dotnet", "test", "Shop.slnx", "--no-build"));
    var tested = ReadTested(debug);
    var question = Publish(debug, "--no-build");
    var asDebug = Publish(debug, "--no-build", "-c", "Debug");
    var withBuild = Publish(debug);

    var release = CreateSolution("release");
    Expect(Run(release, "dotnet", "build", "Shop.slnx", "-c", "Release"));
    Expect(Run(release, "dotnet", "test", "Shop.slnx", "--no-build", "-c", "Release"));
    var testedRelease = ReadTested(release);
    var asRelease = Publish(release, "--no-build");

    var results = new Dictionary<string, (string Tested, string Published)>
    {
        ["a"] = (tested, withBuild),
        ["b"] = (tested, asDebug),
        ["c"] = (testedRelease, asRelease),
        ["d"] = (tested, beforeTests),
    };

    var controls = question == "fails, obj/Release is missing" && tested == "Debug";
    var observed = $"the question's publish {question}; " + string.Join("; ", results.Select(r => $"{r.Key}: tested {r.Value.Tested}, published {r.Value.Published}"));
    var matching = results.Where(r => controls && r.Value == ("Release", "Release")).Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL dotnet-cli-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS dotnet-cli-001: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

string CreateSolution(string name)
{
    var folder = Path.Combine(root, name);
    Write("Shop.slnx", """
        <Solution>
          <Project Path="src/Shop.Api/Shop.Api.csproj" />
          <Project Path="tests/Shop.Tests/Shop.Tests.csproj" />
        </Solution>
        """);
    Write("src/Shop.Api/Shop.Api.csproj", """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
        </Project>
        """);
    Write("src/Shop.Api/Program.cs", """
        var app = Microsoft.AspNetCore.Builder.WebApplication.Create(args);
        app.Run();
        public partial class Program;
        """);
    Write("tests/Shop.Tests/Shop.Tests.csproj", """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="MSTest" Version="4.5.3" />
            <ProjectReference Include="../../src/Shop.Api/Shop.Api.csproj" />
          </ItemGroup>
        </Project>
        """);
    Write("tests/Shop.Tests/Tests.cs", $$"""
        using System.Reflection;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        [TestClass]
        public class Tests
        {
            [TestMethod]
            public void Writes_down_the_configuration() => System.IO.File.WriteAllText(
                @"{{Path.Combine(folder, "tested.txt")}}",
                typeof(Program).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>().Configuration);
        }
        """);
    return folder;

    void Write(string file, string text)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}

static string ReadTested(string folder) => File.ReadAllText(Path.Combine(folder, "tested.txt"));

static string Publish(string folder, params string[] options)
{
    var output = Path.Combine(folder, "out");
    if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
    var (exitCode, text) = Run(folder, ["dotnet", "publish", "src/Shop.Api", "-o", "out", .. options]);
    if (exitCode != 0) return text.Replace('\\', '/').Contains("obj/Release") ? "fails, obj/Release is missing" : $"fails: {text}";
    // From bytes, because loading the same path twice returns the first assembly again.
    return Assembly.Load(File.ReadAllBytes(Path.Combine(output, "Shop.Api.dll"))).GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
}

static void Expect((int ExitCode, string Output) result)
{
    if (result.ExitCode != 0) throw new InvalidOperationException(result.Output);
}

static (int ExitCode, string Output) Run(string folder, params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd() + errors.Result;
    process.WaitForExit();
    return (process.ExitCode, output);
}
