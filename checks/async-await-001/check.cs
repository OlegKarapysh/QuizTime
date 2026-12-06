// Check for async-await-001 (marked answer: c).
// The snippet is a whole program whose second await may crash it, so a module initializer reruns this file as a
// child process (CHECK_CHILD=1) that runs only the snippet, and the parent classifies how the child ended: both lines
// printed (which values), an unhandled InvalidOperationException after the first line, or no exit within 30 seconds.
// It passes only if exactly one option matches that outcome and it is the marked one. Exit code 0 = pass.

// --- snippet statements ---
using System.Runtime.CompilerServices;

var rates = new Rates();
ValueTask<decimal> pending = rates.GetAsync("EUR");

Console.WriteLine($"First: {await pending}");
Console.WriteLine($"Second: {await pending}");
// --- end snippet statements ---

static class Harness
{
    private const string Id = "async-await-001";
    private const string Marked = "c";

    private static readonly Dictionary<string, string> Options = new()
    {
        ["a"] = "same value twice",
        ["b"] = "second value recomputed",
        ["c"] = "InvalidOperationException after the first line",
        ["d"] = "hangs after the first line",
    };

    [ModuleInitializer]
    internal static void Run()
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        if (Environment.GetEnvironmentVariable("CHECK_CHILD") == "1") return;
        Environment.Exit(Decide());
    }

    private static int Decide()
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment = { ["CHECK_CHILD"] = "1" },
        };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);

        using var child = System.Diagnostics.Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        var exited = child.WaitForExit(TimeSpan.FromSeconds(30));
        if (!exited) child.Kill(entireProcessTree: true);
        child.WaitForExit();

        var lines = stdout.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var observed = (exited, child.ExitCode, lines) switch
        {
            (false, _, ["First: 1.01"]) => "hangs after the first line",
            (true, 0, ["First: 1.01", "Second: 1.01"]) => "same value twice",
            (true, 0, ["First: 1.01", "Second: 1.02"]) => "second value recomputed",
            (true, not 0, ["First: 1.01"]) when stderr.Result.Contains("Unhandled exception. System.InvalidOperationException") =>
                "InvalidOperationException after the first line",
            _ => $"exited {exited}, code {(exited ? child.ExitCode : -1)}, printed \"{string.Join(", ", lines)}\", stderr \"{stderr.Result.Split('\n')[0]}\"",
        };

        var matching = Options.Where(o => o.Value == observed).Select(o => o.Key).ToArray();
        if (matching is not [Marked])
        {
            Console.Error.WriteLine($"FAIL {Id}: observed {observed}; matching options [{string.Join(", ", matching)}]; marked {Marked}");
            return 1;
        }

        Console.WriteLine($"PASS {Id}: printed \"First: 1.01\", then the second await threw InvalidOperationException; only option {Marked} matches");
        return 0;
    }
}

// --- snippet types ---
class Rates
{
    private int _calls;

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<decimal> GetAsync(string currency)
    {
        await Task.Delay(50); // stands in for the provider call
        _calls++;
        return 1.00m + _calls / 100m;
    }
}
