#:property PublishAot=false

// Check for jenkins-003 (marked answer: a). Needs Docker.
// Starts two builds of the question's pipeline on a real Jenkins 2.580.3 (LTS) with two executors, and waits until both
// ask for the approval. Then it starts a build of another job. With the question's pipeline, the other build must find no
// free executor. An option matches when the other build finishes while both builds still wait. In the end the check
// approves both builds, and both must deploy. It also tries a timeout around the input step, which must not help either.

using System.Diagnostics;
using System.Text.Json;

const string id = "jenkins-003";
const string marked = "a";

// The question's pipeline, unchanged.
const string question = """
    pipeline {
        agent any
        stages {
            stage('Build') {
                steps { sh './build.sh' }
            }
            stage('Approve') {
                steps { input 'Deploy to production?' }
            }
            stage('Deploy') {
                steps { sh './deploy.sh' }
            }
        }
    }
    """;
const string top = "pipeline {\n    agent any\n";
const string noAgentAtTheTop = "pipeline {\n    agent none\n";
const string build = "steps { sh './build.sh' }";
const string approve = "steps { input 'Deploy to production?' }";
const string deploy = "steps { sh './deploy.sh' }";

var pipelines = new Dictionary<string, string>
{
    ["unchanged"] = question,
    ["a"] = Change((top, noAgentAtTheTop), (build, $"agent any\n{build}"), (deploy, $"agent any\n{deploy}")),
    ["b"] = Change((top, noAgentAtTheTop), (build, $"agent any\n{build}"), (approve, $"agent any\n{approve}"), (deploy, $"agent any\n{deploy}")),
    ["c"] = Change((approve, $"agent none\n{approve}")),
    ["d"] = Change((approve, "steps { echo 'The next stage asks' }"), (deploy, $"input {{ message 'Deploy to production?' }}\n{deploy}")),
    ["timeout"] = Change((approve, "steps { timeout(time: 1, unit: 'HOURS') { input 'Deploy to production?' } }")),
};

return await WithJenkinsAsync(async jenkins =>
{
    var runs = new Dictionary<string, (bool OtherBuildRan, int Busy, bool Deployed)>();
    foreach (var (name, pipeline) in pipelines) runs[name] = await RunAsync(jenkins, pipeline);

    var controls = runs["unchanged"] is { OtherBuildRan: false, Busy: 2 } && !runs["timeout"].OtherBuildRan && runs.Values.All(run => run.Deployed);
    var observed = string.Join("; ", runs.Select(r => $"{r.Key}: while two builds wait, {r.Value.Busy} of 2 executors are busy, another build runs [{r.Value.OtherBuildRan}]"));
    return (observed, runs.Where(r => controls && r.Key.Length == 1 && r.Value.OtherBuildRan).Select(r => r.Key).ToArray());
});

static string Change(params (string Old, string New)[] changes)
{
    var pipeline = question;
    foreach (var (old, changed) in changes)
    {
        if (pipeline.Split(old).Length != 2) throw new InvalidOperationException($"Not found once: {old}");
        pipeline = pipeline.Replace(old, changed);
    }

    return pipeline;
}

static async Task<(bool OtherBuildRan, int Busy, bool Deployed)> RunAsync(HttpClient jenkins, string pipeline)
{
    var run = await GroovyAsync(jenkins, """
        def waitFor = { String what, Closure<Boolean> condition ->
            def deadline = System.nanoTime() + 120_000_000_000L
            while (!condition()) {
                if (System.nanoTime() > deadline) throw new IllegalStateException("Waited too long until $what")
                sleep(100)
            }
        }
        def newJob = { String name, String script ->
            def job = Jenkins.get().createProject(WorkflowJob, "$name-${Jenkins.get().items.size() + 1}")
            job.definition = new CpsFlowDefinition(script, true)
            return job
        }
        def questions = { it.getAction(org.jenkinsci.plugins.workflow.support.steps.input.InputAction)?.executions ?: [] }
        def computer = Jenkins.get().toComputer()
        waitFor('no executor is busy') { computer.countBusy() == 0 }

        // Two builds of one job use two workspaces, so both get the scripts.
        def job = newJob('shop', input.pipeline)
        def workspace = Jenkins.get().getWorkspaceFor(job)
        [workspace, workspace.sibling(workspace.name + '@2')].each { folder ->
            input.files.each { name, content ->
                folder.child(name).write(content, 'UTF-8')
                folder.child(name).chmod(0755)
            }
        }
        def running = [1, 2].collect { job.scheduleBuild2(0).waitForStart() }
        waitFor('both builds ask') { running.every { !it.building || questions(it) } }
        if (running.any { !it.building }) throw new IllegalStateException(running.collect { it.log }.join('\n'))

        // The other build runs, or no executor has been free for 3 seconds, and it is still in the queue.
        def other = newJob('billing', "node { echo 'billing' }").scheduleBuild2(0).waitForStart()
        def full = 0L
        waitFor('the other build runs or has to wait') {
            if (computer.countIdle() > 0) full = 0L
            else if (full == 0L) full = System.nanoTime()
            return !other.building || full != 0L && System.nanoTime() - full > 3_000_000_000L
        }
        def otherRan = !other.building
        waitFor('the other build has left its executor') { !otherRan || !computer.executors.any { it.currentExecutable?.parent?.fullDisplayName?.contains('billing') } }
        def busy = computer.countBusy()
        def waiting = running.every { it.building && questions(it) }

        running.each { build -> questions(build).each { it.proceed(null) } }
        waitFor('all builds are finished') { !other.building && running.every { !it.building } }
        def deployed = running.every { it.result.toString() == 'SUCCESS' && it.log.contains("Deployed package ${it.number}") }
        return [otherRan: otherRan, busy: busy, waiting: waiting, deployed: deployed, log: ConsoleNote.removeNotes(running[0].log)]
        """, new
    {
        pipeline,
        files = new Dictionary<string, string>
        {
            // The folder /tmp stands in for the package registry.
            ["build.sh"] = "#!/bin/sh\ntouch /tmp/$JOB_NAME-$BUILD_NUMBER\n",
            ["deploy.sh"] = "#!/bin/sh\ntest -f /tmp/$JOB_NAME-$BUILD_NUMBER && echo \"Deployed package $BUILD_NUMBER\"\n",
        },
    });
    return run.GetProperty("waiting").GetBoolean()
        ? (run.GetProperty("otherRan").GetBoolean(), run.GetProperty("busy").GetInt32(), run.GetProperty("deployed").GetBoolean())
        : throw new InvalidOperationException(run.GetProperty("log").GetString());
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
