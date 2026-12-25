using System.Text.Json.Nodes;
using Json.Schema;
using QuizBank.Validation;

namespace QuizBank.Tests;

public sealed class BankSchemasTests
{
    [Fact]
    public void Nested_not_failure_reports_its_pointer_without_leaking_unmatched_if_errors()
    {
        var schema = JsonSchema.FromText("""
            {
              "allOf": [
                { "if": { "properties": { "a": { "const": 1 } } }, "then": {} },
                { "properties": { "b": { "not": { "const": "bad" } } } }
              ]
            }
            """);

        var error = Assert.Single(BankSchemas.Evaluate(schema, JsonNode.Parse("""{"a":2,"b":"bad"}""")!));

        Assert.Equal(new SchemaError("/b", "not", "The subschema passed evaluation but was expected to fail"), error);
    }

    [Theory]
    [InlineData("""{"properties":{"b":{"oneOf":[{"type":"string"},{"type":"boolean"}]}}}""", """{"b":123}""", "oneOf",
        "Expected 1 matching subschema but found 0")]
    [InlineData("""{"properties":{"b":{"oneOf":[{"type":"integer"},{"minimum":0}]}}}""", """{"b":5}""", "oneOf",
        "Expected 1 matching subschema but found 2")]
    [InlineData("""{"properties":{"b":{"anyOf":[{"type":"string"},{"type":"boolean"}]}}}""", """{"b":123}""", "anyOf",
        "Value does not match any of the specified schemas")]
    public void Nested_oneOf_and_anyOf_failures_report_their_pointer_and_keyword(
        string schemaJson, string instanceJson, string keyword, string expectedMessage)
    {
        var schema = JsonSchema.FromText(schemaJson);

        var error = Assert.Single(BankSchemas.Evaluate(schema, JsonNode.Parse(instanceJson)!));

        Assert.Equal(new SchemaError("/b", keyword, expectedMessage), error);
    }

    [Fact]
    public void Branch_keyword_errors_are_reported_alongside_regular_errors()
    {
        var schema = JsonSchema.FromText("""
            {
              "properties": {
                "a": { "type": "integer" },
                "b": { "not": { "const": "bad" } }
              }
            }
            """);

        var errors = BankSchemas.Evaluate(schema, JsonNode.Parse("""{"a":"nope","b":"bad"}""")!);

        Assert.Equal(
            [
                new SchemaError("/a", "type", "Value is \"string\" but should be \"integer\""),
                new SchemaError("/b", "not", "The subschema passed evaluation but was expected to fail"),
            ],
            errors);
    }
}
