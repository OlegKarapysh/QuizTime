#:property PublishAot=false

// Check for jenkins-005 (marked answer: c). Needs Docker.
// Runs the question's pipeline on a real Jenkins 2.580.3 (LTS) with DEPLOY switched off, while another build keeps the only
// agent with the label production busy. The build must wait for that agent, and skip the stage as soon as the agent is
// free. Option a needs the build to wait already before the stage Build. Option b needs the condition to be unreadable
// without the agent. Option c needs the build to skip the stage at once when beforeAgent makes Jenkins check first. Option d
// needs the build not to wait when the condition is written above the agent. As controls, a build with DEPLOY switched on
// must wait and then deploy, also with beforeAgent, and a condition that needs a workspace must fail with beforeAgent.

using System.Diagnostics;
using System.Text.Json;

const string id = "jenkins-005";
const string marked = "c";

// The question's pipeline, unchanged.
const string question = """
    pipeline {
        agent none
        parameters {
            booleanParam(name: 'DEPLOY', defaultValue: false)
        }
        stages {
            stage('Build') {
                agent { label 'linux' }
                steps { sh './build.sh' }
            }
            stage('Deploy') {
                agent { label 'production' }
                when { expression { params.DEPLOY } }
                steps { sh './deploy.sh' }
            }
        }
    }
    """;
const string agent = "agent { label 'production' }";
const string condition = "when { expression { params.DEPLOY } }";
const string beforeAgent = "when {\nbeforeAgent true\nexpression { params.DEPLOY }\n}";

return await WithJenkinsAsync(async jenkins =>
{
    await StartProductionAgentAsync(jenkins);
    var original = await RunAsync(jenkins, question, deploy: false);
    var originalOn = await RunAsync(jenkins, question, deploy: true);
    var checkFirst = await RunAsync(jenkins, Change((condition, beforeAgent)), deploy: false);
    var checkFirstOn = await RunAsync(jenkins, Change((condition, beforeAgent)), deploy: true);
    var conditionAbove = await RunAsync(jenkins, Change((agent, condition), (condition, agent)), deploy: false);
    var needsFiles = await RunAsync(jenkins, Change((condition, "when {\nbeforeAgent true\nexpression { fileExists('build.sh') }\n}")), deploy: false);

    var controls = original is { Skipped: true, Deployed: false, Result: "SUCCESS" }
        && originalOn is { Waited: true, Deployed: true } && checkFirstOn is { Waited: true, Deployed: true }
        && needsFiles is { Waited: false, Result: "FAILURE" };
    var options = new Dictionary<string, bool>
    {
        ["a"] = !original.BuiltBeforeTheWait,
        ["b"] = checkFirst is not { Waited: false, Skipped: true },
        ["c"] = original.Waited && checkFirst is { Waited: false, Skipped: true, Deployed: false, Result: "SUCCESS" },
        ["d"] = !conditionAbove.Waited,
    };
    var observed = $"unchanged: {original}; with beforeAgent: {checkFirst}; with when above agent: {conditionAbove}; "
        + $"DEPLOY switched on: {originalOn}, with beforeAgent: {checkFirstOn}; a condition on a file with beforeAgent: {needsFiles.Result}";
    return (observed, options.Where(o => controls && o.Value).Select(o => o.Key).ToArray());
});

// Replaces all texts at the same time, so that two of them can change places.
static string Change(params (string Old, string New)[] changes)
{
    if (changes.Any(change => question.Split(change.Old).Length != 2)) throw new InvalidOperationException("Not found once in the pipeline");
    var marks = changes.Select((change, i) => (change.Old, change.New, Mark: $"<{i}>")).ToArray();
    var pipeline = marks.Aggregate(question, (text, change) => text.Replace(change.Old, change.Mark));
    return marks.Aggregate(pipeline, (text, change) => text.Replace(change.Mark, change.New));
}

// Gives the built-in node the label linux, and starts a second agent with the label production and one executor.
static async Task StartProductionAgentAsync(HttpClient jenkins) => await GroovyAsync(jenkins, """
    Jenkins.get().labelString = 'linux'
    def node = new hudson.slaves.DumbSlave('production-1', '/tmp/production-1', new hudson.slaves.JNLPLauncher())
    node.numExecutors = 1
    node.labelString = 'production'
    Jenkins.get().addNode(node)
    def computer = node.toComputer()
    new File('/tmp/agent.jar').bytes = new URL('http://localhost:8080/jnlpJars/agent.jar').bytes
    ['java', '-Xmx128m', '-jar', '/tmp/agent.jar', '-url', 'http://localhost:8080/', '-webSocket', '-name', 'production-1', '-secret', computer.jnlpMac]
        .execute().consumeProcessOutput()
    def deadline = System.nanoTime() + 120_000_000_000L
    while (!computer.online) {
        if (System.nanoTime() > deadline) throw new IllegalStateException('The agent did not connect: ' + computer.log)
        sleep(200)
    }
    return true
    """);

// Keeps the production agent busy, runs the pipeline until it is finished or waits for this agent, and frees the agent then.
static async Task<Run> RunAsync(HttpClient jenkins, string pipeline, bool deploy)
{
    var run = await GroovyAsync(jenkins, """
        def waitFor = { String what, Closure<Boolean> condition ->
            def deadline = System.nanoTime() + 120_000_000_000L
            while (!condition()) {
                if (System.nanoTime() > deadline) throw new IllegalStateException("Waited too long until $what")
                sleep(100)
            }
        }
        def production = Jenkins.get().getNode('production-1')
        def number = Jenkins.get().items.size() + 1
        waitFor('the agent is free') { production.toComputer().countBusy() == 0 }

        def blocker = Jenkins.get().createProject(WorkflowJob, "billing-$number")
        blocker.definition = new CpsFlowDefinition("node('production') { sh 'while [ ! -f /tmp/free-$number ]; do sleep 0.1; done' }", true)
        def blocking = blocker.scheduleBuild2(0).waitForStart()
        waitFor('the agent is busy') { production.toComputer().countBusy() == 1 }

        def job = Jenkins.get().createProject(WorkflowJob, "shop-$number")
        job.definition = new CpsFlowDefinition(input.pipeline, true)
        // Jenkins knows the parameters of a pipeline after its first build. This is as if there had been one.
        job.addProperty(new hudson.model.ParametersDefinitionProperty(new hudson.model.BooleanParameterDefinition('DEPLOY', false, '')))
        [Jenkins.get(), production].each { node ->
            input.files.each { name, content ->
                node.getWorkspaceFor(job).child(name).write(content, 'UTF-8')
                node.getWorkspaceFor(job).child(name).chmod(0755)
            }
        }
        def build = job.scheduleBuild2(0, new hudson.model.ParametersAction(new hudson.model.BooleanParameterValue('DEPLOY', input.deploy))).waitForStart()
        def waits = { Jenkins.get().queue.items.any { it.assignedLabel?.name == 'production' } }
        waitFor('the build is finished or waits') { !build.building || waits() }
        def waited = build.building
        def built = build.log.contains('The package is ready')
        if (!blocking.building || production.toComputer().countBusy() != 1) throw new IllegalStateException('The agent was not busy all the time')

        new File("/tmp/free-$number").createNewFile()
        waitFor('all builds are finished') { !build.building && !blocking.building }
        def log = ConsoleNote.removeNotes(build.log)
        return [waited: waited, built: built, skipped: log.contains('Stage "Deploy" skipped due to when conditional'),
            deployed: log.contains('The Shop is deployed'), result: build.result.toString()]
        """, new
    {
        pipeline,
        deploy,
        files = new Dictionary<string, string>
        {
            ["build.sh"] = "#!/bin/sh\necho 'The package is ready'\n",
            ["deploy.sh"] = "#!/bin/sh\necho 'The Shop is deployed'\n",
        },
    });
    bool Is(string name) => run.GetProperty(name).GetBoolean();
    return new Run(Is("waited"), Is("built"), Is("skipped"), Is("deployed"), run.GetProperty("result").GetString()!);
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

sealed record Run(bool Waited, bool BuiltBeforeTheWait, bool Skipped, bool Deployed, string Result)
{
    public override string ToString() => $"{(Waited ? "waits for the busy agent" : "doesn't wait")}, {(Skipped ? "skips Deploy" : Deployed ? "deploys" : "no Deploy")}, {Result}";
}
