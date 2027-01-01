#:package Mapster@10.0.16
#:property PublishAot=false

// Check for object-mapping-001 (marked answer: b).
// Writes a small project with the question's code, read from this file, and one per option with that option's change.
// Then it runs `dotnet build` and the built app for each. The question's project must build without a warning and give a
// total of 0. An option matches if the build reports `Total`. As a control, the generated mapper must build without a
// warning, and map the total, as soon as `Total` has a source.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Mapster;

const string marked = "b";
const string mapster = """<PackageReference Include="Mapster" Version="10.0.16" />""";
const string mapperly = """<PackageReference Include="Riok.Mapperly" Version="4.3.1" />""";
const string generatedMapper = """

    [Riok.Mapperly.Abstractions.Mapper]
    public partial class OrderMapper
    {
        public partial OrderDto ToDto(Order order);
    }
    """;

var order = new Order { Id = 7, Amount = 49.90m };
#pragma warning disable format
// --- snippet statements ---
OrderDto dto = order.Adapt<OrderDto>();
// --- end snippet statements ---
#pragma warning restore format

var question = ReadSnippet();
var generated = question.Replace("order.Adapt<OrderDto>()", "new OrderMapper().ToDto(order)") + generatedMapper;
var folder = Directory.CreateTempSubdirectory("object-mapping-001-").FullName;
try
{
    var results = new Dictionary<string, (string Build, string Run)>
    {
        ["question"] = BuildAndRun("question", question, mapster),
        ["a"] = BuildAndRun("a", "TypeAdapterConfig.GlobalSettings.RequireDestinationMemberSource = true;\n" + question, mapster),
        ["b"] = BuildAndRun("b", generated, mapperly),
        ["c"] = BuildAndRun("c", question, mapster, "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>"),
        ["d"] = BuildAndRun("d", question.Replace("Adapt<OrderDto>", "Adapt<Order, OrderDto>"), mapster),
        ["b with a source"] = BuildAndRun("source", generated.Replace(
            "    public partial OrderDto", "    [Riok.Mapperly.Abstractions.MapProperty(\"Amount\", \"Total\")] public partial OrderDto"), mapperly),
    };

    var controls = dto.Total == 0 && results["question"] == ("no warning", "total 0")
        && results["b with a source"] == ("no warning", "total 49.90");
    var observed = string.Join("; ", results.Select(r => $"{r.Key}: build {r.Value.Build}, run {r.Value.Run}"));
    var matching = results.Where(r => controls && r.Key.Length == 1 && r.Value.Build.Contains("The member Total on the mapping target type"))
        .Select(r => r.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL object-mapping-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS object-mapping-001: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(folder, recursive: true);
}

(string Build, string Run) BuildAndRun(string name, string code, string package, string property = "")
{
    var project = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
    File.WriteAllText(Path.Combine(project, "Shop.csproj"), $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable><InvariantGlobalization>true</InvariantGlobalization>{property}
          </PropertyGroup>
          <ItemGroup>{package}</ItemGroup>
        </Project>
        """);
    var usings = package == mapster ? "using Mapster;\n" : "";
    var statement = code.IndexOf("OrderDto dto", StringComparison.Ordinal);
    var afterStatement = code.IndexOf('\n', statement) + 1;
    File.WriteAllText(Path.Combine(project, "Program.cs"), usings + code[..statement] + "var order = new Order { Id = 7, Amount = 49.90m };\n"
        + code[statement..afterStatement] + "Console.WriteLine($\"total {dto.Total}\");\n" + code[afterStatement..]);

    var build = Run(project, "build", "Shop.csproj", "-o", "out", "--nologo", "--disable-build-servers");
    var reports = Regex.Matches(build.Output, @"(?:warning|error) \w+: .*?(?= \[|$)", RegexOptions.Multiline).Select(m => m.Value.Trim()).Distinct().ToArray();
    if (build.ExitCode != 0) return ($"fails with [{string.Join(", ", reports)}]", "nothing");

    var run = Run(project, Path.Combine("out", "Shop.dll"));
    var result = run.ExitCode == 0 ? run.Output.Trim() : "ends with " + Regex.Match(run.Output, @"Unhandled exception\. ([\w.]+)").Groups[1].Value;
    return (reports.Length == 0 ? "no warning" : $"[{string.Join(", ", reports)}]", result);
}

static (int ExitCode, string Output) Run(string project, params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = project, RedirectStandardOutput = true, RedirectStandardError = true };
    start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return (process.ExitCode, output + errors.Result);
}

// The question's code as it stands in this file: the statement, then the types.
static string ReadSnippet([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    var start = Array.IndexOf(lines, "// --- snippet statements ---");
    var end = Array.IndexOf(lines, "// --- end snippet statements ---");
    var types = Array.IndexOf(lines, "// --- snippet types ---");
    return string.Join('\n', lines[(start + 1)..end].Concat(lines[(types + 1)..]));
}

// --- snippet types ---
public class Order
{
    public int Id { get; set; }
    public decimal Amount { get; set; }
}

public class OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
}
