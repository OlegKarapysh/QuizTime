#:property PublishAot=false

// Check for clean-architecture-002 (marked answer: a).
// Builds the question's three projects with the .NET SDK. The page in Web must compile although Business shows no type
// of Data. The variants test one reason each: without transitive references (a), in one solution but without a
// reference to Business (b), and with Data.dll in the output folder but without transitive references (c). A
// method of Business needs Data in all of them, so d needs the build without transitive references to succeed.

using System.Diagnostics;

const string marked = "a";

var root = Directory.CreateTempSubdirectory("clean-architecture-002-").FullName;
try
{
    const string business = """<ProjectReference Include="../Business/Business.csproj" />""";
    var question = Build("question", business, "", out _);
    var notTransitive = Build("not-transitive", business, "<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>", out var dllInOutput);
    var sameSolution = Build("same-solution", "", "", out _);

    var controls = question == "builds";
    var observed = $"the question's projects: {question}; without transitive references: {notTransitive}, Data.dll in the output folder: {dllInOutput}; "
        + $"in one solution without the reference to Business: {sameSolution}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = notTransitive == "CS0246",
        ["b"] = sameSolution == "builds",
        ["c"] = !dllInOutput || notTransitive == "builds",
        ["d"] = notTransitive == "builds",
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL clean-architecture-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS clean-architecture-002: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

string Build(string name, string webReferences, string webProperties, out bool dllInOutput)
{
    var folder = Path.Combine(root, name);
    Write("Data", "", "", "namespace Data; public class ShopContext { public int CountOrders() => 3; }");
    Write("Business", """<ProjectReference Include="../Data/Data.csproj" />""", "",
        "namespace Business; public class Orders { public int Count() => new Data.ShopContext().CountOrders(); }");
    Write("Web", webReferences, webProperties, "namespace Web; public class OrdersPage { public int Rows => new Data.ShopContext().CountOrders(); }");
    File.WriteAllText(Path.Combine(folder, "Shop.slnx"), """
        <Solution>
          <Project Path="Data/Data.csproj" />
          <Project Path="Business/Business.csproj" />
          <Project Path="Web/Web.csproj" />
        </Solution>
        """);

    var result = RunBuild(folder);
    // A failed compilation copies nothing, so look again after building Web without the page.
    if (result != "builds")
    {
        File.WriteAllText(Path.Combine(folder, "Web", "Code.cs"), "namespace Web; public class OrdersPage;");
        RunBuild(folder);
    }

    dllInOutput = File.Exists(Path.Combine(folder, "Web", "bin", "Debug", "net10.0", "Data.dll"));
    return result;

    void Write(string project, string references, string properties, string code)
    {
        Directory.CreateDirectory(Path.Combine(folder, project));
        File.WriteAllText(Path.Combine(folder, project, $"{project}.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework>{properties}</PropertyGroup>
              <ItemGroup>{references}</ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(folder, project, "Code.cs"), code);
    }
}

// Returns "builds" or the first error code.
static string RunBuild(string folder)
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
    if (process.ExitCode == 0) return "builds";
    var match = System.Text.RegularExpressions.Regex.Match(output, "error ([A-Z]+[0-9]+)");
    return match.Success ? match.Groups[1].Value : $"no error code: {output}";
}
