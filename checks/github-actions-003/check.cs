#:property PublishAot=false

// Check for github-actions-003 (marked answer: c). Needs Docker.
// Takes GitHub's own workflow parser and expression evaluator (Sdk.dll) out of the official runner image, and lets them
// turn the question's workflow, and one copy per option, into the script of the step and its environment variables.
// Then the image's Bash runs that script as the runner does, with a stand-in for dotnet that prints its arguments.
// An option matches when no title runs a command and the app gets each title unchanged. The question's workflow must
// pass on a normal title and run the command in another one.
// Not covered: GitHub itself and the runner's job loop. The check hands the title over as the event's data, and starts
// Bash with the arguments that the runner uses when a step names no shell (ScriptHandlerHelpers: "-e {0}").

using System.Diagnostics;
using System.Reflection;

const string marked = "c";
const string image = "ghcr.io/actions/actions-runner:2.339.1";
const string titleInQuestion = "\"${{ github.event.issue.title }}\"";

var question = """
on:
  issues:
    types: [opened]
permissions:
  contents: read
  issues: write
jobs:
  triage:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - run: dotnet run --project tools/Triage -- "${{ github.event.issue.title }}"
        env:
          GH_TOKEN: ${{ github.token }}
""";
var withTitleInEnv = question + "\n          TITLE: ${{ github.event.issue.title }}";
var options = new Dictionary<string, string>
{
    ["a"] = question.Replace(titleInQuestion, "'${{ github.event.issue.title }}'"),
    ["b"] = question.Replace(titleInQuestion, "${{ toJSON(github.event.issue.title) }}"),
    ["c"] = withTitleInEnv.Replace(titleInQuestion, "\"$TITLE\""),
    ["d"] = withTitleInEnv.Replace(titleInQuestion, "\"${{ env.TITLE }}\""),
};
string[] titles =
[
    "Total is wrong for order 42",
    "The \"Pay\" button doesn't work",
    "x\"; touch /tmp/carried-out; \"",
    "x'; touch /tmp/carried-out; '",
    "x $(touch /tmp/carried-out)",
    "x `touch /tmp/carried-out`",
];

var folder = Directory.CreateTempSubdirectory("github-actions-003-").FullName;
var container = Run("docker", "run", "-d", "--rm", "--network", "none", image, "sleep", "600").Trim();
try
{
    foreach (var library in (string[])["Sdk.dll", "Newtonsoft.Json.dll", "YamlDotNet.dll"])
    {
        Run("docker", "cp", "-q", $"{container}:/home/runner/bin/{library}", folder);
    }

    File.WriteAllText(Path.Combine(folder, "dotnet"), "#!/bin/bash\nprintf '[%s]' \"$@\"\n");
    Run("docker", "exec", container, "mkdir", "/tmp/bin");
    Run("docker", "cp", "-q", Path.Combine(folder, "dotnet"), $"{container}:/tmp/bin/dotnet");
    Run("docker", "exec", "-u", "root", container, "chmod", "755", "/tmp/bin/dotnet");
    var runner = new RunnerSdk(folder);

    var asked = titles.Select(title => RunStep(question, title)).ToArray();
    var results = options.ToDictionary(o => o.Key, o => titles.Select(title => RunStep(o.Value, title)).ToArray());

    var controls = asked[0] is { CarriedOut: false, Delivered: true } && asked.Any(step => step.CarriedOut);
    var matching = results.Where(o => controls && o.Value.All(step => step is { CarriedOut: false, Delivered: true })).Select(o => o.Key).ToArray();
    var observed = $"the question's workflow {Describe(asked)}; {string.Join("; ", results.Select(o => $"{o.Key} {Describe(o.Value)}"))}";

    if (matching is not [marked])
    {
        Console.Error.WriteLine($"FAIL github-actions-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
        return 1;
    }

    Console.WriteLine($"PASS github-actions-003: {observed}; only option {marked} matches");
    return 0;

    // One run of the step for a new issue: evaluate the workflow as the runner does, then let Bash run the script.
    (bool CarriedOut, bool Delivered) RunStep(string workflow, string title)
    {
        var (script, environment) = runner.Evaluate(workflow, title);
        File.WriteAllText(Path.Combine(folder, "step.sh"), script);
        Run("docker", "cp", "-q", Path.Combine(folder, "step.sh"), $"{container}:/tmp/step.sh");
        var variables = environment.Append(new("PATH", "/tmp/bin:/usr/bin:/bin")).SelectMany(v => (string[])["-e", $"{v.Key}={v.Value}"]);
        var output = Run(["docker", "exec", .. variables, container, "bash", "-c",
            "bash -e /tmp/step.sh 2>&1; if [ -e /tmp/carried-out ]; then rm /tmp/carried-out; echo '|carried out'; fi"]);
        return (output.Contains("|carried out"), output == $"[run][--project][tools/Triage][--][{title}]");
    }
}
finally
{
    Run("docker", "rm", "-f", container);
    Directory.Delete(folder, recursive: true);
}

string Describe((bool CarriedOut, bool Delivered)[] steps) =>
    $"carried out the command in {steps.Count(step => step.CarriedOut)} of {titles.Length - 2} titles and passed on {steps.Count(step => step.Delivered)} of {titles.Length}";

static string Run(params string[] command)
{
    using var process = Process.Start(new ProcessStartInfo(command[0], command[1..]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"{string.Join(' ', command)}: {output}{errors.Result}");
}

/// <summary>Calls the runner's workflow parser and evaluator by reflection, because no package has them.</summary>
sealed class RunnerSdk(string folder)
{
    private readonly Assembly sdk = Assembly.LoadFrom(Path.Combine(folder, "Sdk.dll"));

    /// <summary>Returns the script and the environment variables of the workflow's `run` step, for an issue with this title.</summary>
    public (string Script, Dictionary<string, string> Environment) Evaluate(string workflow, string title)
    {
        var file = DispatchProxy.Create(Find("WorkflowParser.IFileProvider"), typeof(WorkflowFile));
        ((WorkflowFile)file).Content = workflow;
        var parser = New("WorkflowParser.WorkflowTemplateParser", null, null, New("WorkflowParser.ParseOptions"), null);
        var called = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), Find("WorkflowParser.ReferencedWorkflow")));
        dynamic template = parser.GetType().GetMethod("LoadWorkflow")!.Invoke(parser, [file, "triage.yml", "LimitedRead", called, CancellationToken.None])!;
        foreach (var error in template.Errors)
        {
            throw new InvalidOperationException($"The runner rejects the workflow: {error.Message}");
        }

        dynamic step = template.Jobs[0].Steps[1];
        dynamic github = Data(("token", Text("token")), ("event", Data(("issue", Data(("title", Text(title)))))));
        dynamic evaluator = New("WorkflowParser.WorkflowTemplateEvaluator", null, null, null);
        var functions = (dynamic)Activator.CreateInstance(typeof(List<>).MakeGenericType(Find("Expressions.IFunctionInfo")))!;

        // As in the runner: first the variables of the step, then its script, which can read them in the env context.
        Dictionary<string, string> environment = evaluator.EvaluateStepEnvironment(step.Env, Data(("github", github)), functions, StringComparer.Ordinal);
        var env = Data([.. environment.Select(v => (v.Key, Text(v.Value)))]);
        dynamic inputs = New("WorkflowParser.ObjectTemplating.Tokens.MappingToken", null, null, null);
        inputs.Add((dynamic)New("WorkflowParser.ObjectTemplating.Tokens.StringToken", null, null, null, "script"), step.Run);
        return (evaluator.EvaluateStepInputs(inputs, Data(("github", github), ("env", env)), functions)["script"], environment);
    }

    private dynamic Data(params (string Key, dynamic Value)[] pairs)
    {
        dynamic data = New("Expressions.Data.DictionaryExpressionData");
        foreach (var (key, value) in pairs)
        {
            data.Add(key, value);
        }

        return data;
    }

    private dynamic Text(string value) => New("Expressions.Data.StringExpressionData", value);

    private object New(string type, params object?[] arguments) => Activator.CreateInstance(Find(type), arguments)!;

    private Type Find(string type) => sdk.GetType($"GitHub.Actions.{type}", throwOnError: true)!;
}

/// <summary>Gives the parser the workflow's text instead of a file.</summary>
public class WorkflowFile : DispatchProxy
{
    public string Content { get; set; } = "";

    protected override object? Invoke(MethodInfo? method, object?[]? arguments) => method!.Name == "GetFileContent" ? Content : arguments![1];
}
