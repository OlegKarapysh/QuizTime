#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property PublishAot=false

// Check for manual-mapping-002 (marked answer: c).
// Compiles the question's code, read from this file, once unchanged and once per option, with nullable reference types
// on and all warnings as errors. An option matches if the compiler reports the initializer, and only because
// DeliveryDate is missing: with DeliveryDate set, the same code must compile. Unchanged, the code must compile.

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string marked = "c";

var order = new { Id = 7, Total = 49.90m, DeliveryDate = new DateOnly(2026, 3, 1) };
#pragma warning disable format
// --- snippet statements ---
OrderDto dto = new()
{
    Id = order.Id,
    Total = order.Total,
};
// --- end snippet statements ---
#pragma warning restore format

var question = ReadSnippet();
var sent = $"DeliveryDate = {dto.DeliveryDate:yyyy-MM-dd}";
var unchanged = Compile(question, nullable: false);
var results = new Dictionary<string, (string Forgotten, string Complete)>
{
    ["a"] = Both(question),
    ["b"] = Both(question.Replace("    public ", "    [Required] public ")),
    ["c"] = Both(question.Replace("    public ", "    public required ")),
    ["d"] = Both(question.Replace("class OrderDto", "record OrderDto")),
};

var controls = unchanged == "compiles" && dto.DeliveryDate == default;
var observed = $"unchanged: {unchanged} and sends {sent}; "
    + string.Join("; ", results.Select(r => $"{r.Key} without the date: {r.Value.Forgotten}, with it: {r.Value.Complete}"));
var matching = results.Where(r => controls && r.Value is { Forgotten: "CS9035", Complete: "compiles" }).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL manual-mapping-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS manual-mapping-002: {observed}; only option {marked} matches");
return 0;

static (string Forgotten, string Complete) Both(string code) => (
    Compile(code, nullable: true),
    Compile(code.Replace("Total = order.Total,", "Total = order.Total, DeliveryDate = order.DeliveryDate,"), nullable: true));

static string Compile(string code, bool nullable)
{
    var source = "using System; using System.ComponentModel.DataAnnotations;\n"
        + "var order = new { Id = 7, Total = 49.90m, DeliveryDate = new DateOnly(2026, 3, 1) };\n" + code;
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(RequiredAttribute).Assembly.Location)
        .Select(path => MetadataReference.CreateFromFile(path));
    var options = new CSharpCompilationOptions(OutputKind.ConsoleApplication)
        .WithNullableContextOptions(nullable ? NullableContextOptions.Enable : NullableContextOptions.Disable)
        .WithGeneralDiagnosticOption(nullable ? ReportDiagnostic.Error : ReportDiagnostic.Default);
    var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
    var errors = CSharpCompilation.Create("question", [tree], references, options).GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).Distinct().ToArray();
    return errors.Length == 0 ? "compiles" : string.Join("+", errors);
}

// The question's code as it stands in this file: the statements, then the type.
static string ReadSnippet([CallerFilePath] string path = "")
{
    var lines = File.ReadAllLines(path);
    var start = Array.IndexOf(lines, "// --- snippet statements ---");
    var end = Array.IndexOf(lines, "// --- end snippet statements ---");
    var types = Array.IndexOf(lines, "// --- snippet types ---");
    return string.Join('\n', lines[(start + 1)..end].Concat(lines[(types + 1)..]));
}

// --- snippet types ---
class OrderDto
{
    public int Id { get; init; }
    public decimal Total { get; init; }
    public DateOnly DeliveryDate { get; init; }
}
