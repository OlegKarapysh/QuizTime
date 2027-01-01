#:property PublishAot=false

// Check for ci-cd-003 (marked answer: b). Needs Docker.
// Runs the question's script with `bash -e`, as the runner does, in a container with Bash 5.3 and the .NET 10 SDK, on a
// solution with one failing test. The script must end with 0 and publish. Then it runs the script with one change at a
// time. Option a needs dotnet test itself to exit with 0, and c needs bash -e to go on after it without the pipe.
// Option d needs the failed test to be missing from the script's output, and a script that hides the output for real to
// succeed. Option b needs tee to exit with 0 and dotnet test not, and pipefail to stop the script before the publish.

using System.Diagnostics;

const string marked = "b";

// The question's code.
const string script = """
    dotnet build Shop.slnx -c Release
    dotnet test Shop.slnx -c Release --no-build | tee test.log
    dotnet publish Shop.Api -c Release --no-build -o out
    """;

var folder = Directory.CreateTempSubdirectory("ci-cd-003-").FullName;
// A name of its own, because the output of the first `docker run` has the messages of the pull in it, not only the id.
var container = $"quiztime-ci-cd-003-{Guid.NewGuid():N}";
Expect(Run("docker", "run", "-d", "--rm", "--name", container, "-w", "/src", "-e", "DOTNET_CLI_TELEMETRY_OPTOUT=1", "mcr.microsoft.com/dotnet/sdk:10.0.405-resolute", "sleep", "600"));
try
{
    Write("Shop.slnx", """
        <Solution>
          <Project Path="Shop.Api/Shop.Api.csproj" />
          <Project Path="Shop.Tests/Shop.Tests.csproj" />
        </Solution>
        """);
    Write("Shop.Api/Shop.Api.csproj", """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
        </Project>
        """);
    Write("Shop.Api/Program.cs", "Microsoft.AspNetCore.Builder.WebApplication.Create(args).Run();");
    Write("Shop.Tests/Shop.Tests.csproj", """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup><PackageReference Include="MSTest" Version="4.5.3" /></ItemGroup>
        </Project>
        """);
    Write("Shop.Tests/Tests.cs", """
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        [TestClass]
        public class Tests
        {
            [TestMethod]
            public void Order_gets_its_discount() => Assert.AreEqual(10, 0);
        }
        """);
    Write("step.sh", script);
    Write("without-pipe.sh", script.Replace(" | tee test.log", ""));
    Write("hidden.sh", script.Replace(" | tee test.log", " > test.log"));
    Write("pipefail.sh", "set -o pipefail\n" + script);
    Write("codes.sh", """
        dotnet test Shop.slnx -c Release --no-build | tee test.log > /dev/null
        echo "${PIPESTATUS[@]}"
        """);
    Expect(Run("docker", "cp", $"{folder}/.", $"{container}:/src"));

    var bash = Expect(Run("docker", "exec", container, "bash", "--version"));
    var question = Step("step.sh");
    var codes = Expect(Run("docker", "exec", container, "bash", "codes.sh")).Trim();
    var withoutPipe = Step("without-pipe.sh");
    var hidden = Step("hidden.sh");
    var pipefail = Step("pipefail.sh");

    var controls = bash.StartsWith("GNU bash, version 5.3.") && question is { ExitCode: 0, Published: true };
    var observed = $"the question's script {question}; exit codes of dotnet test and tee: {codes}; "
        + $"without the pipe {withoutPipe}; with the output in the file only {hidden}; with pipefail {pipefail}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = codes.StartsWith("0 "),
        ["b"] = codes == "1 0" && pipefail is { ExitCode: 1, Published: false },
        ["c"] = withoutPipe.ExitCode == 0 || withoutPipe.Published,
        ["d"] = !question.ShowsFailedTest || (!hidden.ShowsFailedTest && hidden.ExitCode == 0),
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL ci-cd-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS ci-cd-003: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Run("docker", "stop", "-t", "1", container);
    Directory.Delete(folder, recursive: true);
}

// Runs a script as the runner does, and reports what the step leaves behind.
StepResult Step(string file)
{
    Expect(Run("docker", "exec", container, "rm", "-rf", "out"));
    var (exitCode, output) = Run("docker", "exec", container, "bash", "-e", file);
    var published = Run("docker", "exec", container, "test", "-f", "out/Shop.Api.dll").ExitCode == 0;
    return new StepResult(exitCode, published, output.Contains("Failed Order_gets_its_discount"));
}

void Write(string file, string text)
{
    var path = Path.Combine(folder, file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text + "\n");
}

static string Expect((int ExitCode, string Output) result) =>
    result.ExitCode == 0 ? result.Output : throw new InvalidOperationException(result.Output);

static (int ExitCode, string Output) Run(params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..]) { RedirectStandardOutput = true, RedirectStandardError = true };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd() + errors.Result;
    process.WaitForExit();
    return (process.ExitCode, output);
}

record StepResult(int ExitCode, bool Published, bool ShowsFailedTest)
{
    public override string ToString() =>
        $"[exits with {ExitCode}, {(Published ? "publishes" : "doesn't publish")}, {(ShowsFailedTest ? "shows" : "hides")} the failed test]";
}
