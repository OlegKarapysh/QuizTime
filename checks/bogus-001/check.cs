#:package Bogus@35.6.5
#:property PublishAot=false

// Check for bogus-001 (marked answer: c).
// Runs the question's code, then the same rules with ids that the check can count and compare. Option a needs calls of
// Guid.NewGuid() in a row to return the same value, b needs a new value with the next Generate call, c needs the value to
// be computed once before Generate and to stay, and d needs the ids to follow the seed of Bogus, as the names do.

using Bogus;

const string marked = "c";

// The names must differ in every run of this check, so they come from a fixed seed. Guid.NewGuid() doesn't use it.
Randomizer.Seed = new Random(1);

// --- snippet statements ---
var customers = new Faker<Customer>()
    .RuleFor(c => c.Id, Guid.NewGuid())
    .RuleFor(c => c.Name, f => f.Name.FullName())
    .Generate(3);
// --- end snippet statements ---

Randomizer.Seed = new Random(1);
var sameSeed = new Faker<Customer>()
    .RuleFor(c => c.Id, Guid.NewGuid())
    .RuleFor(c => c.Name, f => f.Name.FullName())
    .Generate(3);

var ids = new List<Guid>();
var withValue = new Faker<Customer>().RuleFor(c => c.Id, NextId());
var callsBeforeGenerate = ids.Count;
Customer[] fromTwoCalls = [.. withValue.Generate(3), .. withValue.Generate(3)];
var callsAfterGenerate = ids.Count;

var withFunction = new Faker<Customer>().RuleFor(c => c.Id, f => Guid.NewGuid()).Generate(3);
var withFunctionWithoutF = new Faker<Customer>().RuleFor(c => c.Id, () => Guid.NewGuid()).Generate(3);
var inARow = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
var seeded = SeededIds();
var seededAgain = SeededIds();

var controls = Ids(customers) == 1 && customers.Select(c => c.Name).Distinct().Count() == 3
    && Ids(withFunction) == 3 && Ids(withFunctionWithoutF) == 3 && seeded.Distinct().Count() == 3 && seeded.SequenceEqual(seededAgain)
    && customers.Select(c => c.Name).SequenceEqual(sameSeed.Select(c => c.Name));
var matching = new Dictionary<string, bool>
{
    ["a"] = inARow.Distinct().Count() < 3,
    ["b"] = Ids(fromTwoCalls) == 2,
    ["c"] = callsBeforeGenerate == 1 && callsAfterGenerate == 1 && fromTwoCalls.All(c => c.Id == ids[0]),
    ["d"] = customers[0].Id == sameSeed[0].Id || fromTwoCalls[0].Id != ids[0],
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"the question's customers: {Ids(customers)} id; with a value: computed {callsBeforeGenerate} time before Generate and "
    + $"{callsAfterGenerate - callsBeforeGenerate} times later, {Ids(fromTwoCalls)} id after two Generate calls; with f => Guid.NewGuid(): "
    + $"{Ids(withFunction)} ids, without f: {Ids(withFunctionWithoutF)} ids; same seed, same id: {customers[0].Id == sameSeed[0].Id}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL bogus-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS bogus-001: {observed}; only option {marked} matches");
return 0;

Guid NextId()
{
    ids.Add(Guid.NewGuid());
    return ids[^1];
}

static int Ids(IEnumerable<Customer> customers) => customers.Select(c => c.Id).Distinct().Count();

static Guid[] SeededIds() => [.. new Faker<Customer>().UseSeed(1).RuleFor(c => c.Id, f => f.Random.Guid()).Generate(3).Select(c => c.Id)];

public class Customer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
