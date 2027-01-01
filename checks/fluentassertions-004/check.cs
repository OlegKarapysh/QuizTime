#:package FluentAssertions@8.12.1
#:property FluentAssertionsSkill=false
#:property PublishAot=false

// Check for fluentassertions-004 (marked answer: c).
// Runs the question's assertion: it must pass, although the response has a member that the expected object doesn't have.
// Option a needs a member that only the expected object has to pass as well, b needs a named type for the expected object
// to make the assertion fail, and d needs the output to mention the extra member. Option c needs the member to count as
// soon as the response is the expected object, and a missing member and a wrong value to fail.
// The package's build copies a file for coding agents into the repo, and FluentAssertionsSkill=false turns that off.

using FluentAssertions;
using FluentAssertions.Execution;

const string marked = "c";

var stdout = Console.Out;
var stderr = Console.Error;
using var written = new StringWriter();
Console.SetOut(written);
Console.SetError(written);
var question = Failure(Question);
Console.SetOut(stdout);
Console.SetError(stderr);

var fromApi = CustomerResponse.From(new Customer(7, "ann@example.com", "x1y2z3"));
var expectedCustomer = new { Id = 7, Email = "ann@example.com" };
var renamed = Failure(() => new RenamedResponse(7, "ann@example.com").Should().BeEquivalentTo(expectedCustomer));
var otherValue = Failure(() => (fromApi with { Email = "bob@example.com" }).Should().BeEquivalentTo(expectedCustomer));
var namedType = Failure(() => fromApi.Should().BeEquivalentTo(new ExpectedCustomer(7, "ann@example.com")));
var opposite = Failure(() => expectedCustomer.Should().BeEquivalentTo(fromApi));

var controls = question is null && fromApi.PasswordHash == "x1y2z3";
var observed = $"the question's assertion: {question ?? "passes"}; with a named type: {namedType ?? "passes"}; with Email renamed: {renamed ?? "passes"}; "
    + $"with another email: {otherValue ?? "passes"}; the opposite assertion: {opposite ?? "passes"}; the output mentions the hash: {written.ToString().Contains("PasswordHash")}";
var options = new Dictionary<string, bool>
{
    ["a"] = renamed is null,
    ["b"] = namedType is not null,
    ["c"] = renamed is not null && otherValue is not null && opposite is not null && opposite.Contains("PasswordHash"),
    ["d"] = written.ToString().Contains("PasswordHash"),
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL fluentassertions-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS fluentassertions-004: {observed}; only option {marked} matches");
return 0;

// The first line of the failure's message; null when the assertion passes.
static string? Failure(Action assertion)
{
    try
    {
        assertion();
        return null;
    }
    catch (AssertionFailedException e)
    {
        return e.Message.Split('\n')[0].Trim();
    }
}

static void Question()
{
#pragma warning disable format // The question's code is copied unchanged, without the indentation of this method.
// --- snippet statements ---
var customer = new Customer(7, "ann@example.com", "x1y2z3");
var expected = new { Id = 7, Email = "ann@example.com" };

var response = CustomerResponse.From(customer);

response.Should().BeEquivalentTo(expected);
// --- end snippet statements ---
#pragma warning restore format
}

public sealed record Customer(int Id, string Email, string PasswordHash);

public sealed record RenamedResponse(int Id, string Mail);

public sealed record ExpectedCustomer(int Id, string Email);

// --- snippet types ---
public sealed record CustomerResponse(int Id, string Email, string PasswordHash)
{
    public static CustomerResponse From(Customer customer) =>
        new(customer.Id, customer.Email, customer.PasswordHash);
}
