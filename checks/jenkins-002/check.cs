#:property PublishAot=false

// Check for jenkins-002 (marked answer: d). Needs Docker.
// Runs the question's code on a real Jenkins 2.580.3 (LTS) with a secret text in its credentials store, once unchanged and
// once per option. deploy.sh saves the key that it gets. Unchanged, the key must lose its end and Jenkins must log the
// warning. An option matches when deploy.sh gets the whole key and the warning is gone. The check also looks at the shell
// script that Jenkins wrote, and tries two more keys, because the explanation names them: one with a second command and
// one with a single quote.

using System.Diagnostics;
using System.Text.Json;

const string id = "jenkins-002";
const string marked = "d";

// The question's code, unchanged.
const string question = """
    withCredentials([string(credentialsId: 'shop-api-key', variable: 'API_KEY')]) {
        sh "./deploy.sh ${API_KEY}"
    }
    """;
// The lines have a space at the end, because a raw string can't end with a quotation mark.
const string questionLine = """sh "./deploy.sh ${API_KEY}" """;
const string key = "q7$Kx9";
const string keyWithCommand = "x; touch injected";
const string keyWithQuote = "q7'Kx9";

var lines = new Dictionary<string, string>
{
    ["a"] = """sh "./deploy.sh '${API_KEY}'" """,
    ["b"] = """sh "set +x; ./deploy.sh ${API_KEY}" """,
    ["c"] = """sh './deploy.sh ' + API_KEY""",
    ["d"] = """sh './deploy.sh "$API_KEY"' """,
};

return await WithJenkinsAsync(async jenkins =>
{
    var original = await RunAsync(jenkins, questionLine, key);
    var results = new Dictionary<string, Run>();
    foreach (var (option, line) in lines) results[option] = await RunAsync(jenkins, line, key);

    var injected = await RunAsync(jenkins, questionLine, keyWithCommand);
    var notInjected = await RunAsync(jenkins, lines["d"], keyWithCommand);
    var quoteInA = await RunAsync(jenkins, lines["a"], keyWithQuote);
    var quoteInD = await RunAsync(jenkins, lines["d"], keyWithQuote);

    var controls = original is { Key: "q7", Warning: true, Script: "./deploy.sh q7$Kx9" }
        && injected.Injected && !notInjected.Injected && notInjected.Key == keyWithCommand
        && quoteInA.Result == "FAILURE" && quoteInD.Key == keyWithQuote
        && results["a"].Script.Contains(key) && results["c"].Script == original.Script && results["d"].Script == "./deploy.sh \"$API_KEY\""
        && original.LogsCommand && !results["b"].LogsCommand && results["d"].Process.Contains(key);
    var observed = $"unchanged: {original}; " + string.Join("; ", results.Select(r => $"{r.Key}: {r.Value}"))
        + $"; a key with a command runs it: unchanged [{injected.Injected}], d [{notInjected.Injected}]; a key with a quote: a [{quoteInA.Result}], d [{quoteInD.Result}]";
    return (observed, results.Where(r => controls && r.Value is { Key: key, Warning: false }).Select(r => r.Key).ToArray());
});

// Stores the key as a secret text, runs the question's code with this line in a new job, and returns what deploy.sh saw.
static async Task<Run> RunAsync(HttpClient jenkins, string line, string secret)
{
    var code = question.Split(questionLine.Trim()) is [var before, var after] ? before + line.Trim() + after : throw new InvalidOperationException("The line isn't in the code once");
    var run = await GroovyAsync(jenkins, """
        def store = com.cloudbees.plugins.credentials.SystemCredentialsProvider.instance
        store.credentials.clear()
        store.credentials.add(new org.jenkinsci.plugins.plaincredentials.impl.StringCredentialsImpl(
            com.cloudbees.plugins.credentials.CredentialsScope.GLOBAL, 'shop-api-key', '', hudson.util.Secret.fromString(input.secret)))
        store.save()

        def job = Jenkins.get().createProject(WorkflowJob, "shop-${Jenkins.get().items.size() + 1}")
        job.definition = new CpsFlowDefinition(input.pipeline, true)
        def workspace = Jenkins.get().getWorkspaceFor(job)
        workspace.child('deploy.sh').write(input.deploy, 'UTF-8')
        workspace.child('deploy.sh').chmod(0755)
        def build = job.scheduleBuild2(0).get()
        def read = { name -> workspace.child(name).exists() ? workspace.child(name).readToString() : '' }
        return [result: build.result.toString(), log: ConsoleNote.removeNotes(build.log), key: read('key.txt'), script: read('script.txt'),
            process: read('process.txt'), injected: workspace.child('injected').exists()]
        """, new
    {
        secret,
        pipeline = $"pipeline {{ agent any\n stages {{ stage('Deploy') {{ steps {{\n{code}\n}} }} }} }}",
        // Saves the key, the script that Jenkins wrote for this step, and the command line of its own process.
        deploy = """
            #!/bin/sh
            printf %s "$1" > key.txt
            cat "$WORKSPACE@tmp"/durable-*/script.sh.copy > script.txt
            tr '\0' ' ' < /proc/$$/cmdline > process.txt
            """,
    });
    string Text(string name) => run.GetProperty(name).GetString()!;
    return new Run(Text("result"), Text("key"), Text("log").Contains("Warning: A secret was passed to \"sh\" using Groovy String interpolation, which is insecure."),
        Text("script").Trim(), Text("log").Contains("+ ./deploy.sh"), Text("process"), run.GetProperty("injected").GetBoolean());
}

// Runs a Groovy script inside Jenkins with this input, and returns its result.
static async Task<JsonElement> GroovyAsync(HttpClient jenkins, string script, object? input = null)
{
    var json = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(input ?? new { }));
    var groovy = $$"""
        import hudson.console.ConsoleNote
        import jenkins.model.Jenkins
        import org.jenkinsci.plugins.workflow.cps.CpsFlowDefinition
        import org.jenkinsci.plugins.workflow.job.WorkflowJob
        def input = new groovy.json.JsonSlurperClassic().parseText(new String('{{json}}'.decodeBase64(), 'UTF-8'))
        def run = {
        {{script}}
        }
        print(groovy.json.JsonOutput.toJson([value: run()]))
        """;
    using var response = await jenkins.PostAsync("scriptText", new FormUrlEncodedContent([new("script", groovy)]));
    var text = await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
    return text.StartsWith('{') ? JsonDocument.Parse(text).RootElement.GetProperty("value") : throw new InvalidOperationException($"Jenkins answered: {text[..Math.Min(text.Length, 500)]}");
}

// Builds a Jenkins image with the plugins that the pipelines need, starts it with two executors, and runs the test on it.
static async Task<int> WithJenkinsAsync(Func<HttpClient, Task<(string Observed, string[] Matching)>> test)
{
    // The same text in all jenkins checks, so that Docker builds it only once. These are the plugin versions of 2026-12-30
    // for this Jenkins; with "--latest false", the other plugins that they need come in the versions they ask for.
    const string dockerfile = """
        FROM jenkins/jenkins:2.580.3-lts-slim
        RUN jenkins-plugin-cli --latest false --plugins \
            workflow-job:1624.ve973eb_34e031 \
            workflow-cps:4410.vb_cd9345ec5d5 \
            workflow-durable-task-step:1479.v56e587f413a_7 \
            workflow-basic-steps:1135.va_71e373564a_3 \
            pipeline-model-definition:2.2296.vdf475b_647b_d8 \
            pipeline-input-step:569.v0f8e151653c2 \
            credentials-binding:728.v902a_273b_8947 \
            plain-credentials:199.v9f8e1f741799 \
            junit:1458.1460.vd53b_087eeb_2c
        """;
    // No setup wizard, no login and no CSRF token: this server lives for one check, on a port of this computer only.
    const string javaOptions = "-Xmx512m -Djenkins.install.runSetupWizard=false -Dhudson.security.csrf.GlobalCrumbIssuerConfiguration.DISABLE_CSRF_PROTECTION=true";
    var image = $"quiztime-{id}:{Guid.NewGuid():N}";
    var container = "";
    try
    {
        Docker(dockerfile + "\n", "build", "-q", "-t", image, "-");
        container = Docker("", "run", "-d", "--rm", "-m", "1200m", "-p", "127.0.0.1::8080", "-e", $"JAVA_OPTS={javaOptions}", image).Trim();
        using var jenkins = new HttpClient { BaseAddress = new Uri($"http://{Docker("", "port", container, "8080").Trim()}/"), Timeout = TimeSpan.FromMinutes(3) };
        await WaitForStartAsync(jenkins);
        var (observed, matching) = await test(jenkins);
        if (matching is not [marked])
        {
            Console.Error.WriteLine($"FAIL {id}: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
            return 1;
        }

        Console.WriteLine($"PASS {id}: {observed}; only option {marked} matches");
        return 0;
    }
    finally
    {
        if (container != "") Docker("", "rm", "-f", "-v", container);
        Docker("", "image", "rm", "-f", image);
    }
}

static async Task WaitForStartAsync(HttpClient jenkins)
{
    for (var time = Stopwatch.StartNew(); time.Elapsed < TimeSpan.FromMinutes(3); await Task.Delay(300))
    {
        try
        {
            if ((await GroovyAsync(jenkins, "return Jenkins.get().initLevel.name()")).GetString() == "COMPLETED") return;
        }
        catch (HttpRequestException)
        {
            // Jenkins doesn't listen yet, or answers 503 while it starts.
        }
    }

    throw new InvalidOperationException("Jenkins didn't start within 3 minutes");
}

static string Docker(string input, params string[] arguments)
{
    using var process = Process.Start(new ProcessStartInfo("docker", arguments)
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    })!;
    process.StandardInput.Write(input);
    process.StandardInput.Close();
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"docker {string.Join(' ', arguments)}: {output}{errors.Result}");
}

sealed record Run(string Result, string Key, bool Warning, string Script, bool LogsCommand, string Process, bool Injected)
{
    public override string ToString() => $"key [{Key}], warning [{Warning}], script [{Script}]";
}
