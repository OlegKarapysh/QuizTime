#:property PublishAot=false

// Check for dotnet-cli-002 (marked answer: a).
// Creates the question's project and runs both commands without environment variables. Then it changes one thing at a
// time. Option a needs `dotnet run` without the launch profile to fail and the DLL to work with the environment
// variable that the profile sets. Option b needs the DLL to come from another build, option c needs the output folder
// to have other settings, and option d needs the connection string to come from the user secrets.

using System.Diagnostics;

const string marked = "a";

var folder = Directory.CreateTempSubdirectory("dotnet-cli-002-").FullName;
try
{
    Write("Shop.Api.csproj", """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
        </Project>
        """);
    Write("Program.cs", """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.Extensions.Configuration;
        var builder = WebApplication.CreateBuilder(args);
        var configuration = typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute), false);
        var build = ((System.Reflection.AssemblyConfigurationAttribute)configuration[0]).Configuration;
        var text = builder.Configuration.GetConnectionString("Shop") ?? "missing";
        System.Console.WriteLine($"RESULT {builder.Environment.EnvironmentName}, {build}, {text}");
        """);
    Write("appsettings.json", "{}");
    Write("appsettings.Development.json", """{ "ConnectionStrings": { "Shop": "found" } }""");
    Write("Properties/launchSettings.json", """
        {
          "profiles": {
            "http": {
              "commandName": "Project",
              "dotnetRunMessages": true,
              "applicationUrl": "http://localhost:5080",
              "environmentVariables": { "ASPNETCORE_ENVIRONMENT": "Development" }
            }
          }
        }
        """);
    var output = Path.Combine(folder, "bin", "Debug", "net10.0");

    var run = Run(folder, null, "dotnet", "run");
    var dll = Run(output, null, "dotnet", "Shop.Api.dll");
    var runWithoutProfile = Run(folder, null, "dotnet", "run", "--no-launch-profile");
    var dllInDevelopment = Run(output, "Development", "dotnet", "Shop.Api.dll");
    var sameSettings = File.ReadAllText(Path.Combine(folder, "appsettings.Development.json")) == File.ReadAllText(Path.Combine(output, "appsettings.Development.json"));

    var controls = run == "Development, Debug, found" && dll.EndsWith("missing");
    var observed = $"dotnet run [{run}], the DLL [{dll}], dotnet run without the launch profile [{runWithoutProfile}], "
        + $"the DLL with ASPNETCORE_ENVIRONMENT=Development [{dllInDevelopment}], same settings file in both folders: {sameSettings}";
    var options = new Dictionary<string, bool>
    {
        ["a"] = runWithoutProfile == "Production, Debug, missing" && dllInDevelopment == "Development, Debug, found",
        ["b"] = !dll.Contains("Debug"),
        ["c"] = !sameSettings || !dllInDevelopment.EndsWith("found"),
        ["d"] = File.ReadAllText(Path.Combine(folder, "Shop.Api.csproj")).Contains("UserSecretsId"),
    };
    var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL dotnet-cli-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS dotnet-cli-002: {observed}; only option {marked} matches");
    return 0;
}
finally
{
    Directory.Delete(folder, recursive: true);
}

void Write(string file, string text)
{
    var path = Path.Combine(folder, file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}

// Runs a command without the environment variables that this check may have got itself.
static string Run(string folder, string? environment, params string[] command)
{
    var start = new ProcessStartInfo(command[0], command[1..])
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    start.Environment.Remove("ASPNETCORE_ENVIRONMENT");
    start.Environment.Remove("DOTNET_ENVIRONMENT");
    if (environment is not null) start.Environment["ASPNETCORE_ENVIRONMENT"] = environment;
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd() + errors.Result;
    process.WaitForExit();
    return output.Split('\n').FirstOrDefault(line => line.StartsWith("RESULT "))?["RESULT ".Length..].Trim() ?? output;
}
