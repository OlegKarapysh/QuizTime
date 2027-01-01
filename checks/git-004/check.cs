#:property PublishAot=false

// Check for git-004 (marked answer: b). Needs Docker.
// Replays the question with Git 2.56.1 and a server repository in a container: a pull, a rebase, and maybe a push of a
// teammate. Then it tries one option at a time, once with the teammate's new commit and once without it. An option
// matches when the server's branch keeps the new commit in the first case and gets the rebased branch in the second.
// As controls, a plain push fails in both cases, --force-if-includes refuses the push of option c, and after a refused
// push, a fetch and a cherry-pick make the same command succeed with all commits on the server.

using System.Diagnostics;

const string marked = "b";

const string setup = """
    git config --global init.defaultBranch main
    git config --global user.name Dev
    git config --global user.email dev@shop.example
    export GIT_EDITOR=true
    save() { echo "// $1" > "$1.cs" && git add . && git commit -qm "$1"; }
    git init -q --bare /server.git
    git clone -q /server.git /shop && cd /shop
    save Order && git push -q -u origin main
    git switch -qc discounts && save Mine && git push -q -u origin discounts
    git clone -q -b discounts /server.git /teammate
    cd /teammate && save Teammate && git push -q
    cd /shop && git switch -q main && save Billing && git push -q
    git switch -q discounts
    git pull -q
    git rebase -q main
    if [ $PUSHED = yes ]; then (cd /teammate && save New && git push -q); fi
    plain=$(git push -q 2> /dev/null && echo accepted || echo rejected)
    """;

const string report = """
    echo "version=$(git --version)"
    echo "plain=$plain"
    echo "push=$push"
    echo "commits=$(git --git-dir=/server.git log --format=%s discounts | sort | tr '\n' ' ')"
    """;

var questionOptions = new Dictionary<string, string>
{
    ["a"] = "git push --force && push=accepted || push=rejected",
    ["b"] = "git push --force-with-lease && push=accepted || push=rejected",
    ["c"] = "git fetch\ngit push --force-with-lease && push=accepted || push=rejected",
    ["d"] = "git push origin --delete discounts\ngit push && push=accepted || push=rejected",
};
var options = questionOptions.ToDictionary(o => o.Key, o => (Pushed: Replay(o.Value, teammatePushed: true), Quiet: Replay(o.Value, teammatePushed: false)));
var withIncludes = Replay("git fetch\ngit push --force-with-lease --force-if-includes && push=accepted || push=rejected", teammatePushed: true);
var secondTry = Replay("""
    git push --force-with-lease || true
    git fetch
    git cherry-pick origin/discounts
    git push --force-with-lease && push=accepted || push=rejected
    """, teammatePushed: true);

const string rebased = "Billing Mine Order Teammate";
var controls = options.Values.All(o => o.Pushed["version"] == "git version 2.56.1" && o.Pushed["plain"] == "rejected" && o.Quiet["plain"] == "rejected")
    && withIncludes["push"] == "rejected" && withIncludes["commits"].Contains("New")
    && secondTry["push"] == "accepted" && secondTry["commits"] == "Billing Mine New Order Teammate";
var matching = options.Where(o => controls && o.Value.Pushed["commits"].Contains("New") && o.Value.Quiet["commits"] == rebased).Select(o => o.Key).ToArray();
var observed = $"{options["b"].Pushed["version"]}: "
    + $"{string.Join("; ", options.Select(o => $"{o.Key}: with a new commit {Describe(o.Value.Pushed)}, without one {Describe(o.Value.Quiet)}"))}; "
    + $"c with --force-if-includes: {Describe(withIncludes)}; b after a fetch and a cherry-pick: {Describe(secondTry)}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL git-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS git-004: {observed}; only option {marked} matches");
return 0;

static string Describe(Dictionary<string, string> result) => $"{result["push"]} [{result["commits"]}]";

// Runs the commands in a new container, and returns the name=value lines of the report.
static Dictionary<string, string> Replay(string commands, bool teammatePushed)
{
    var script = $"PUSHED={(teammatePushed ? "yes" : "no")}\n{setup}\n{commands}\n{report}\n".ReplaceLineEndings("\n");
    var start = new ProcessStartInfo("docker", ["run", "--rm", "--network", "none", "--entrypoint", "sh", "alpine/git:v2.56.1", "-ec", script])
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"The commands failed: {output}{errors.Result}");
    return output.Split('\n').Select(line => line.Split('=', 2)).Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1].Trim());
}
