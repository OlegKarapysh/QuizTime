#:property PublishAot=false

// Check for ci-cd-001 (marked answer: a).
// Plays both stages of the question's pipeline. Each stage gets an empty agent (a new package folder and a new checkout
// at the same path) and publishes the same source; the feed is a local folder. Between the stages, Shop.Pricing 2.1.0
// arrives in the feed. The tested app must give the discount and the second one not. Option a needs a newer package in
// the second build, b needs another Shop.Api.dll from a rebuild with the same packages, c needs the second build to
// have an older version than the feed offers, and d needs it to have the lowest version. As controls, the artifact of
// the first stage must still give the discount, and so must a rebuild with a fixed version or with a lock file.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

const string marked = "a";

// The question's code.
const string packages = """
    <ItemGroup>
      <PackageReference Include="Shop.Pricing" Version="2.*" />
      <PackageReference Include="Shop.Contracts" Version="1.4.0" />
    </ItemGroup>
    """;

var root = Directory.CreateTempSubdirectory("ci-cd-001-").FullName;
try
{
    Pack("Shop.Contracts", "1.4.0", "public record Order(decimal Total);");
    Pack("Shop.Pricing", "2.0.0", "public static class Discount { public static decimal For(decimal total) => total >= 100 ? 10 : 0; }");

    var tested = Stage("tested", packages);
    var rebuiltAtOnce = Stage("rebuilt-at-once", packages);
    var withLockFile = Stage("with-lock-file", packages, "--use-lock-file");
    var lockFile = File.ReadAllText(Path.Combine(root, "agent", "packages.lock.json"));

    Pack("Shop.Pricing", "2.1.0", "public static class Discount { public static decimal For(decimal total) => total > 100 ? 10 : 0; }");

    var production = Stage("production", packages);
    var fixedVersion = Stage("fixed-version", packages.Replace("2.*", "2.0.0"));
    var locked = Stage("locked", packages, "--locked-mode", lockFile);
    var promoted = RunApp("tested");

    string[] feed = ["2.0.0", "2.1.0"];
    var controls = tested is { Discount: "10", Pricing: "2.0.0" } && production.Discount == "0" && promoted == "10"
        && fixedVersion.Discount == "10" && withLockFile.Discount == "10" && locked.Discount == "10";
    var observed = $"tested: Shop.Pricing {tested.Pricing}, discount {tested.Discount}; production: Shop.Pricing {production.Pricing}, discount {production.Discount}; "
        + $"rebuilt with the same packages: {(rebuiltAtOnce.Hash == tested.Hash ? "same" : "other")} Shop.Api.dll; "
        + $"the tested artifact again: discount {promoted}; rebuilt with version 2.0.0: {fixedVersion.Discount}, with a lock file: {locked.Discount}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = Version.Parse(production.Pricing) > Version.Parse(tested.Pricing),
        ["b"] = rebuiltAtOnce.Hash != tested.Hash,
        ["c"] = production.Pricing != feed[^1],
        ["d"] = production.Pricing == feed[0],
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL ci-cd-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS ci-cd-001: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(root, recursive: true);
}

// Publishes the app as one stage of the pipeline does, and runs what it has published.
(string Discount, string Pricing, string Hash) Stage(string name, string references, string restoreOption = "", string? lockFile = null)
{
    var agent = Path.Combine(root, "agent");
    if (Directory.Exists(agent)) Directory.Delete(agent, recursive: true);
    Write("agent/nuget.config", $"""
        <configuration>
          <packageSources>
            <clear />
            <add key="company" value="{Path.Combine(root, "feed")}" />
          </packageSources>
        </configuration>
        """);
    Write("agent/Shop.Api.csproj", $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><UseAppHost>false</UseAppHost></PropertyGroup>
        {references}
        </Project>
        """);
    Write("agent/Program.cs", "System.Console.WriteLine(Discount.For(new Order(100).Total));");
    if (lockFile is not null) Write("agent/packages.lock.json", lockFile);
    if (restoreOption != "") Run(agent, "dotnet", "restore", restoreOption);
    Run(agent, "dotnet", "publish", "-c", "Release");

    var published = Path.Combine(root, name);
    Directory.Move(Path.Combine(agent, "bin", "Release", "net10.0", "publish"), published);
    var pricing = Regex.Match(File.ReadAllText(Path.Combine(published, "Shop.Api.deps.json")), "\"Shop.Pricing/([0-9.]+)\"").Groups[1].Value;
    return (RunApp(name), pricing, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(published, "Shop.Api.dll")))));
}

string RunApp(string name) => Run(root, "dotnet", Path.Combine(name, "Shop.Api.dll")).Trim();

void Pack(string package, string version, string code)
{
    var folder = $"{package}-{version}";
    Write($"{folder}/{package}.csproj", $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><Version>{version}</Version></PropertyGroup>
        </Project>
        """);
    Write($"{folder}/Code.cs", code);
    Run(Path.Combine(root, folder), "dotnet", "pack", "-o", Path.Combine(root, "feed"));
}

void Write(string file, string text)
{
    var path = Path.Combine(root, file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}

string Run(string folder, params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    // The agent's own package folder, which is gone with the agent.
    start.Environment["NUGET_PACKAGES"] = Path.Combine(root, "agent", "packages");
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"{string.Join(' ', command)}: {output}{errors.Result}");
}
