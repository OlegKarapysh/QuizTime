#:package FluentAssertions@8.12.1
#:property FluentAssertionsSkill=false
#:property PublishAot=false

// Check for fluentassertions-003 (marked answer: b).
// Runs the question's assertion on two summaries whose customers differ only in the email: it must pass. Then it tests
// each option's reason on types without an Equals of their own, one reason at a time. Option a needs a difference on the
// second level to pass, c needs an empty value to pass, and d needs a difference in a property without a setter to pass.
// Option b needs the question's types to fail for another id, and for the email as soon as their members are compared.
// The package's build copies a file for coding agents into the repo, and FluentAssertionsSkill=false turns that off.

using FluentAssertions;
using FluentAssertions.Execution;

const string marked = "b";
const string email = "ann@example.com";

var savedSummary = new OrderSummary(17, new Customer(7, email));
var loadedSummary = new OrderSummary(17, new Customer(7, ""));

var question = Failure(() => Question(loadedSummary, savedSummary));
var otherId = Failure(() => Question(new OrderSummary(17, new Customer(8, email)), savedSummary));
var customerMembers = Failure(() => loadedSummary.Should().BeEquivalentTo(savedSummary, options => options.ComparingByMembers<Customer>()));
var entityMembers = Failure(() => loadedSummary.Should().BeEquivalentTo(savedSummary, options => options.ComparingByMembers<Entity>()));

var secondLevel = Failure(() => new Outer { Inner = new() { Email = "bob@example.com" } }.Should().BeEquivalentTo(new Outer { Inner = new() { Email = email } }));
var empty = Failure(() => new Inner { Email = "" }.Should().BeEquivalentTo(new Inner { Email = email }));
var withoutSetter = Failure(() => new WithoutSetter("bob@example.com").Should().BeEquivalentTo(new WithoutSetter(email)));
var record = Failure(() => new CustomerRecord(7, "").Should().BeEquivalentTo(new CustomerRecord(7, email)));
var tuple = Failure(() => (Id: 7, Email: "").Should().BeEquivalentTo((Id: 7, Email: email)));
var anonymous = Failure(() => new { Id = 7, Email = "" }.Should().BeEquivalentTo(new { Id = 7, Email = email }));

// Records, tuples and anonymous types have an Equals too, but they must be compared by their members.
var controls = question is null && record is not null && record.Contains("Email")
    && tuple is not null && tuple.Contains("Item2") && anonymous is not null && anonymous.Contains("Email");
var observed = $"the question's assertion: {question ?? "passes"}; with another id: {otherId}; with ComparingByMembers<Customer>: {customerMembers}; "
    + $"with ComparingByMembers<Entity>: {entityMembers}; without an Equals: second level: {secondLevel}, empty value: {empty}, no setter: {withoutSetter}; record: {record}, tuple: {tuple}, anonymous type: {anonymous}";
var options = new Dictionary<string, bool>
{
    ["a"] = secondLevel is null,
    ["b"] = otherId is not null && customerMembers is not null && customerMembers.Contains("Customer.Email") && entityMembers is not null && entityMembers.Contains("Customer.Email"),
    ["c"] = empty is null,
    ["d"] = withoutSetter is null,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL fluentassertions-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS fluentassertions-003: {observed}; only option {marked} matches");
return 0;

// What the assertion expected, without the values; null when the assertion passes.
static string? Failure(Action assertion)
{
    try
    {
        assertion();
        return null;
    }
    catch (AssertionFailedException e)
    {
        return e.Message.Split(" to be ")[0];
    }
}

static void Question(OrderSummary loaded, OrderSummary saved)
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
loaded.Should().BeEquivalentTo(saved);
// --- end snippet statements ---
#pragma warning restore format
}

public sealed class Outer
{
    public Inner? Inner { get; set; }
}

public sealed class Inner
{
    public string Email { get; set; } = "";
}

public sealed class WithoutSetter(string email)
{
    public string Email { get; } = email;
}

public sealed record CustomerRecord(int Id, string Email);

// --- snippet types ---
public abstract class Entity(int id)
{
    public int Id { get; } = id;

    public override bool Equals(object? obj) =>
        obj is Entity other && other.GetType() == GetType() && other.Id == Id;

    public override int GetHashCode() => Id;
}

public sealed class Customer(int id, string email) : Entity(id)
{
    public string Email { get; } = email;
}

public sealed class OrderSummary(int number, Customer customer)
{
    public int Number { get; } = number;
    public Customer Customer { get; } = customer;
}
