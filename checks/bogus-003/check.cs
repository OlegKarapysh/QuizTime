#:package Bogus@35.6.5
#:property PublishAot=false

// Check for bogus-003 (marked answer: d).
// Starts itself as a new process for each test run: twice with the question's test alone, and twice with another test
// before it that uses Bogus too, as on the build server. The change that the stem asks for must give the same orders in
// all four runs. Each process runs its tests one after another, as option a wants. The question's code must give other
// orders in each run. The global seed of option c must repeat them as long as the same tests run, so that only the other
// test makes the difference. Five orders with a random name and quantity are never the same by chance.

using System.Diagnostics;
using Bogus;

const string marked = "d";

if (args is [var change, var tests])
{
    if (change == "c") Randomizer.Seed = new Random(1234);
    if (tests == "all") _ = new Faker<Customer>().RuleFor(c => c.Name, f => f.Name.FullName()).Generate(3);
    Console.WriteLine(string.Join(", ", CreateOrders(change).Select(o => $"{o.Quantity} for {o.Customer}")));
    return 0;
}

var runs = new[] { "question", "a", "b", "c", "d" }.ToDictionary(
    change => change,
    change => (Alone: Run(change, "alone"), AloneAgain: Run(change, "alone"), All: Run(change, "all"), AllAgain: Run(change, "all")));
var different = runs.ToDictionary(run => run.Key, run => new[] { run.Value.Alone, run.Value.AloneAgain, run.Value.All, run.Value.AllAgain }.Distinct().Count());

var controls = different["question"] == 4 && runs["c"].Alone == runs["c"].AloneAgain && runs["c"].All == runs["c"].AllAgain
    && runs.Values.All(run => run.Alone.Split(", ").Length == 5);
var matching = different.Where(option => controls && option.Key != "question" && option.Value == 1).Select(option => option.Key).ToArray();
var observed = $"different orders in four runs, two alone and two after another test: {string.Join(", ", different.Select(option => $"{option.Key} {option.Value}"))}; "
    + $"first order with c: {runs["c"].Alone.Split(", ")[0]} alone, {runs["c"].All.Split(", ")[0]} after another test; "
    + $"with d: {runs["d"].Alone.Split(", ")[0]} and {runs["d"].All.Split(", ")[0]}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL bogus-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS bogus-003: {observed}; only option {marked} matches");
return 0;

static List<Order> CreateOrders(string change)
{
    // Options a and c leave the code of the test as it is.
    if (change == "b") return AddRules(new Faker<Order>("en")).Generate(5);
    if (change == "d") return AddRules(new Faker<Order>()).UseSeed(1234).Generate(5);

#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var faker = new Faker<Order>()
    .RuleFor(o => o.Customer, f => f.Name.FullName())
    .RuleFor(o => o.Quantity, f => f.Random.Number(1, 100));
var orders = faker.Generate(5);
// --- end snippet statements ---
#pragma warning restore format
    return orders;
}

static Faker<Order> AddRules(Faker<Order> faker) => faker
    .RuleFor(o => o.Customer, f => f.Name.FullName())
    .RuleFor(o => o.Quantity, f => f.Random.Number(1, 100));

static string Run(string change, string tests)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true };
    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
    start.ArgumentList.Add(change);
    start.ArgumentList.Add(tests);
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException($"The run '{change}' ended with exit code {process.ExitCode}.");
}

public class Order
{
    public string Customer { get; set; } = "";
    public int Quantity { get; set; }
}

public class Customer
{
    public string Name { get; set; } = "";
}
