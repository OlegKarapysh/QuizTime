#:package Bogus@35.6.5
#:property PublishAot=false

// Check for bogus-002 (marked answer: a).
// Applies each option's change to the question's faker and generates an order. The change that the stem asks for must
// throw an exception that names Discount. As controls, the question's faker must return an order with the discount 0, and
// strict mode must accept a faker with a rule for Discount, or with Ignore.

using Bogus;

const string marked = "a";

// --- snippet statements ---
var orders = new Faker<Order>()
    .RuleFor(o => o.Id, f => f.Random.Guid())
    .RuleFor(o => o.Total, f => f.Finance.Amount());
// --- end snippet statements ---

var question = Try(() => orders.Generate().Discount);
var strictWithRule = Try(() => orders.Clone().StrictMode(true).RuleFor(o => o.Discount, 5m).Generate().Discount);
var strictWithIgnore = Try(() => orders.Clone().StrictMode(true).Ignore(o => o.Discount).Generate().Discount);

var results = new Dictionary<string, string>
{
    ["a"] = Try(() => new Faker<Order>()
        .StrictMode(true)
        .RuleFor(o => o.Id, f => f.Random.Guid())
        .RuleFor(o => o.Total, f => f.Finance.Amount())
        .Generate().Discount),
    ["b"] = Try(() =>
    {
        orders.Clone().AssertConfigurationIsValid();
        return orders.Generate().Discount;
    }),
    ["c"] = Try(() => new Faker<OrderWithRequired>()
        .RuleFor(o => o.Id, f => f.Random.Guid())
        .RuleFor(o => o.Total, f => f.Finance.Amount())
        .Generate().Discount),
    ["d"] = Try(() => new Faker<Order>()
        .Rules((f, o) =>
        {
            o.Id = f.Random.Guid();
            o.Total = f.Finance.Amount();
        })
        .Generate().Discount),
};
Faker.DefaultStrictMode = true;
var strictForAll = Try(() => orders.Clone().Generate().Discount);

const string missing = "ValidationException, missing: Discount";
var controls = question == "discount 0" && strictWithRule == "discount 5" && strictWithIgnore == "discount 0" && strictForAll == missing;
var matching = results.Where(option => controls && option.Value == missing).Select(option => option.Key).ToArray();
var observed = $"the question's faker: {question}; {string.Join("; ", results.Select(option => $"{option.Key}: {option.Value}"))}; "
    + $"strict with a rule: {strictWithRule}; strict with Ignore: {strictWithIgnore}; strict by default: {strictForAll}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL bogus-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS bogus-002: {observed}; only option {marked} matches");
return 0;

static string Try(Func<decimal> generate)
{
    try
    {
        return FormattableString.Invariant($"discount {generate()}");
    }
    catch (ValidationException e)
    {
        return $"ValidationException, missing: {string.Join(", ", e.Message.Split("Missing Rules ===========")[1].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))}";
    }
}

public class Order
{
    public Guid Id { get; set; }
    public decimal Total { get; set; }
    public decimal Discount { get; set; }
}

public class OrderWithRequired
{
    public required Guid Id { get; set; }
    public required decimal Total { get; set; }
    public required decimal Discount { get; set; }
}
