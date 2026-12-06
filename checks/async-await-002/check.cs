// Check for async-await-002 (marked answer: b).
// Runs the question's snippet unchanged, captures the two lines the catch block prints, and passes only if exactly
// one option matches them and it is the marked one. FailA is both first in argument order and first to fail, so the
// rethrown exception is the same whichever order Task.WhenAll keeps its exceptions in. Exit code 0 = pass.

var options = new Dictionary<string, string>
{
    ["a"] = "AggregateException, 2",
    ["b"] = "TimeoutException, 2",
    ["c"] = "TimeoutException, 1",
    ["d"] = "InvalidOperationException, 2",
};
const string marked = "b";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
Task all = Task.WhenAll(FailA(), FailB());
try
{
    await all;
}
catch (Exception ex)
{
    Console.WriteLine(ex.GetType().Name);
    Console.WriteLine(all.Exception!.InnerExceptions.Count);
}

async Task FailA()
{
    await Task.Delay(10);
    throw new TimeoutException("Rates timed out");
}

async Task FailB()
{
    await Task.Delay(100);
    throw new InvalidOperationException("Stock is negative");
}
// --- end snippet statements ---

Console.SetOut(stdout);
var printed = string.Join(", ", captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var matching = options.Where(o => o.Value == printed).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL async-await-002: printed \"{printed}\"; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS async-await-002: printed \"{printed}\", only option {marked} matches");
return 0;
