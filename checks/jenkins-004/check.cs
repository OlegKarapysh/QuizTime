#:property PublishAot=false

// Check for jenkins-004 (marked answer: b). Needs Docker.
// Runs the question's pipeline on a real Jenkins 2.580.3 (LTS). run-tests.sh stands in for the test runner: it writes a
// JUnit XML file and fails when a test failed. deploy.sh waits until the check has read the result that the build has at
// this moment. Option a needs a result without problems, b needs UNSTABLE, c needs FAILURE and a pipeline that goes on after
// it, and d needs the failed tests not to be recorded yet. As controls, the pipeline must deploy when all tests pass, and
// the fixes that the explanation names must stop the deployment only when a test failed.

using System.Diagnostics;
using System.Text.Json;

const string id = "jenkins-004";
const string marked = "b";

// The question's pipeline, unchanged.
const string question = """
    pipeline {
        agent any
        stages {
            stage('Test') {
                steps {
                    sh './run-tests.sh || true'
                    junit 'results/*.xml'
                }
            }
            stage('Deploy') {
                steps { sh './deploy.sh' }
            }
        }
    }
    """;
const string runTests = "sh './run-tests.sh || true'";
const string runTestsStrictly = "sh './run-tests.sh'";
const string testSteps = """
                steps {
                    sh './run-tests.sh || true'
                    junit 'results/*.xml'
                }
    """;
const string deploySteps = "steps { sh './deploy.sh' }";

var skipOption = Change("agent any\n", "agent any\noptions { skipStagesAfterUnstable() }\n");
var whenCondition = Change(deploySteps, "when { expression { currentBuild.currentResult == 'SUCCESS' } }\n" + deploySteps);
var junitInPost = Change(testSteps, "steps { sh './run-tests.sh' }\npost { always { junit 'results/*.xml' } }\n");

return await WithJenkinsAsync(async jenkins =>
{
    var original = await RunAsync(jenkins, question, failedTests: 2);
    var allPass = await RunAsync(jenkins, question, failedTests: 0);
    var failure = await RunAsync(jenkins, Change(runTests, runTestsStrictly), failedTests: 2);
    var fixes = new List<(Run Failed, Run Passed)>();
    foreach (var pipeline in new[] { skipOption, whenCondition, junitInPost })
    {
        fixes.Add((await RunAsync(jenkins, pipeline, failedTests: 2), await RunAsync(jenkins, pipeline, failedTests: 0)));
    }

    var controls = original.Deployed && allPass is { Deployed: true, Result: "SUCCESS" }
        && fixes.All(fix => fix is { Failed: { Deployed: false, FailedTests: 2 }, Passed: { Deployed: true, Result: "SUCCESS" } });
    var options = new Dictionary<string, bool>
    {
        ["a"] = original.ResultInDeploy is "null" or "SUCCESS",
        ["b"] = original is { ResultInDeploy: "UNSTABLE", Result: "UNSTABLE" },
        ["c"] = original.ResultInDeploy == "FAILURE" || failure is not { Result: "FAILURE", Deployed: false },
        ["d"] = original.FailedTestsInDeploy != 2,
    };
    var observed = $"unchanged: {original}; all tests pass: {allPass}; a failing step instead: {failure}; "
        + $"with skipStagesAfterUnstable: {fixes[0].Failed}; with when: {fixes[1].Failed}; with junit in post: {fixes[2].Failed}";
    return (observed, options.Where(o => controls && o.Value).Select(o => o.Key).ToArray());
});

static string Change(string old, string changed) => question.Split(old) is [var before, var after]
    ? before + changed + after
    : throw new InvalidOperationException($"Not found once: {old}");

static async Task<Run> RunAsync(HttpClient jenkins, string pipeline, int failedTests)
{
    var run = await GroovyAsync(jenkins, """
        def job = Jenkins.get().createProject(WorkflowJob, "shop-${Jenkins.get().items.size() + 1}")
        job.definition = new CpsFlowDefinition(input.pipeline, true)
        def workspace = Jenkins.get().getWorkspaceFor(job)
        input.files.each { name, content ->
            workspace.child(name).write(content, 'UTF-8')
            workspace.child(name).chmod(0755)
        }
        def failedTests = { it.getAction(hudson.tasks.junit.TestResultAction)?.failCount ?: 0 }

        def started = job.scheduleBuild2(0)
        def build = started.waitForStart()
        def deploying = workspace.child('deploying')
        def deadline = System.nanoTime() + 120_000_000_000L
        while (build.building && !deploying.exists()) {
            if (System.nanoTime() > deadline) throw new IllegalStateException(build.log)
            sleep(100)
        }
        def deployed = deploying.exists()
        def resultInDeploy = build.result.toString()
        def failedTestsInDeploy = failedTests(build)
        workspace.child('go').write('', 'UTF-8')
        started.get()
        return [deployed: deployed, resultInDeploy: resultInDeploy, failedTestsInDeploy: failedTestsInDeploy,
            result: build.result.toString(), failedTests: failedTests(build)]
        """, new
    {
        pipeline,
        files = new Dictionary<string, string>
        {
            ["run-tests.sh"] = $"""
                #!/bin/sh
                mkdir -p results
                cat > results/tests.xml <<'XML'
                <testsuite name="Shop" tests="{failedTests + 1}" failures="{failedTests}">
                  <testcase classname="Shop.Orders" name="Total" />
                  {string.Concat(Enumerable.Range(1, failedTests).Select(n => $"<testcase classname=\"Shop.Orders\" name=\"Discount{n}\"><failure message=\"wrong price\" /></testcase>"))}
                </testsuite>
                XML
                exit {(failedTests > 0 ? 1 : 0)}
                """,
            ["deploy.sh"] = "#!/bin/sh\ntouch deploying\nwhile [ ! -f go ]; do sleep 0.1; done\n",
        },
    });
    return new Run(run.GetProperty("deployed").GetBoolean(), run.GetProperty("resultInDeploy").GetString()!, run.GetProperty("failedTestsInDeploy").GetInt32(),
        run.GetProperty("result").GetString()!, run.GetProperty("failedTests").GetInt32());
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

/// <summary>What the check saw. ResultInDeploy and FailedTestsInDeploy are from the moment when deploy.sh ran.</summary>
sealed record Run(bool Deployed, string ResultInDeploy, int FailedTestsInDeploy, string Result, int FailedTests)
{
    public override string ToString() => Deployed
        ? $"Deploy ran, with the result {ResultInDeploy} and {FailedTestsInDeploy} failed tests at this moment, and {Result} at the end"
        : $"Deploy didn't run, {FailedTests} failed tests, {Result} at the end";
}
