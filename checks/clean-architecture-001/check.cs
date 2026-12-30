#:property PublishAot=false

// Check for clean-architecture-001 (marked answer: c).
// Splits the question's code, read from this file, into the two projects and builds them with the .NET SDK, once with
// a reference from Application to Infrastructure and once per option. The mail library is a third project. An option
// matches if everything builds and Application still can't use the library: a file that does must fail to compile there.

using System.Diagnostics;
using System.Runtime.CompilerServices;

const string marked = "c";
const string api = "public interface IMailer { Task SendAsync(string to, string text); }\n";

var root = Directory.CreateTempSubdirectory("clean-architecture-001-").FullName;
try
{
    var (application, infrastructure) = ReadSnippet();
    var usesInterface = application.Replace("SmtpMailer", "IMailer");
    var implementsInterface = infrastructure.Replace("class SmtpMailer", "class SmtpMailer : IMailer");

    var question = Build("question", new() { ["Application"] = ([], application), ["Infrastructure"] = (["Application", "MailLibrary"], infrastructure) });
    var circular = Build("circular", new() { ["Application"] = (["Infrastructure"], application), ["Infrastructure"] = (["Application", "MailLibrary"], infrastructure) });
    var results = new Dictionary<string, string>
    {
        ["a"] = Build("a", new() { ["Application"] = (["MailLibrary"], application + infrastructure), ["Infrastructure"] = (["Application"], "") }),
        ["b"] = Build("b", new() { ["Application"] = (["Infrastructure"], usesInterface), ["Infrastructure"] = (["Application", "MailLibrary"], api + implementsInterface) }),
        ["c"] = Build("c", new() { ["Application"] = ([], api + usesInterface), ["Infrastructure"] = (["Application", "MailLibrary"], implementsInterface) }),
        ["d"] = Build("d", new() { ["Application"] = (["Shared"], application), ["Infrastructure"] = (["Application", "Shared"], ""), ["Shared"] = (["MailLibrary"], infrastructure) }),
    };

    var controls = question == "CS0246" && circular == "MSB4006";
    var observed = $"unchanged: {question}, with a reference back: {circular}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"));
    var matching = results.Where(r => controls && r.Value == "builds, library hidden").Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL clean-architecture-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS clean-architecture-001: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

string Build(string name, Dictionary<string, (string[] References, string Code)> projects)
{
    var folder = Path.Combine(root, name);
    projects["MailLibrary"] = ([], "public class MailClient { public Task SendAsync(string to, string text) => Task.CompletedTask; }");
    foreach (var (project, (references, code)) in projects)
    {
        Directory.CreateDirectory(Path.Combine(folder, project));
        var items = string.Concat(references.Select(r => $"""<ProjectReference Include="../{r}/{r}.csproj" />"""));
        File.WriteAllText(Path.Combine(folder, project, $"{project}.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
              <ItemGroup>{items}</ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(folder, project, "Code.cs"), code);
    }

    if (RunBuild(Path.Combine(folder, "Infrastructure")) is { } error) return error;
    File.WriteAllText(Path.Combine(folder, "Application", "Probe.cs"), "class Probe { MailClient? _client = new(); public override string ToString() => $\"{_client}\"; }");
    return RunBuild(Path.Combine(folder, "Application")) is "CS0246" ? "builds, library hidden" : "builds, Application can use the library";
}

// Returns the first error code, or null if the build succeeds.
static string? RunBuild(string folder)
{
    var start = new ProcessStartInfo("dotnet", ["build", "-nologo", "-v:q", "-nodeReuse:false"])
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
    if (process.ExitCode == 0) return null;
    var match = System.Text.RegularExpressions.Regex.Match(output, "error ([A-Z]+[0-9]+)");
    return match.Success ? match.Groups[1].Value : $"no error code: {output}";
}

// The question's code as it stands in this file, split at the comment of the second project.
static (string Application, string Infrastructure) ReadSnippet([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    var types = lines[(Array.IndexOf(lines, "// --- snippet types ---") + 1)..];
    var second = Array.FindIndex(types, line => line.StartsWith("// project Infrastructure"));
    return (string.Join('\n', types[..second]) + "\n", string.Join('\n', types[second..]) + "\n");
}

class MailClient
{
    public Task SendAsync(string to, string text) => Task.FromResult((to, text));
}

// --- snippet types ---
// project Application
public class PlaceOrder(SmtpMailer mailer)
{
    public Task RunAsync(string customerEmail) =>
        mailer.SendAsync(customerEmail, "Thank you for your order.");
}

// project Infrastructure, which references Application and a mail library
public class SmtpMailer
{
    public Task SendAsync(string to, string text) => new MailClient().SendAsync(to, text);
}
