#:property PublishAot=false

// Check for git-001 (marked answer: c). Needs Docker.
// Runs the question's commands with Git 2.56.1 in a container. Afterwards, main must have the registration, but not
// DiscountCalculator.cs. Option a needs the file to be gone from the branch discounts too, option b needs the last
// commit of main to have one parent, and option d needs a registration that is dated before the revert to be skipped.
// Option c needs the old commits to be part of main, and the second merge to bring the file as soon as they aren't:
// there, main goes back with a reset instead of a revert. A revert of the revert, before the second merge or after it,
// must bring the file back.

using System.Diagnostics;

const string marked = "c";

// The question's commands, unchanged.
const string question = """
    git switch main
    git merge discounts         # merge commit 7c1e2f4
    git revert -m 1 7c1e2f4     # the tests failed
    git switch discounts
    # Add the registration to Program.cs
    git commit -am "Register DiscountCalculator"
    git switch main
    git merge discounts         # no conflicts
    """;

const string setup = """
    git config --global init.defaultBranch main
    git config --global user.name Dev
    git config --global user.email dev@shop.example
    export GIT_EDITOR=true
    mkdir /shop && cd /shop && git init -q
    echo 'var app = builder.Build();' > Program.cs
    git add . && git commit -qm "Add the app"
    git switch -qc discounts
    echo 'class DiscountCalculator;' > DiscountCalculator.cs
    git add . && git commit -qm "Add DiscountCalculator"
    echo 'class DiscountCalculator { }' > DiscountCalculator.cs
    git commit -qam "Give DiscountCalculator a body"
    git tag old-end
    git switch -q main
    echo 'class Order;' > Order.cs
    git add . && git commit -qm "Add Order"
    """;

const string report = """
    has() { git cat-file -e "$1" 2> /dev/null && echo yes || echo no; }
    echo "version=$(git --version)"
    echo "registration=$(git show main:Program.cs | grep -c DiscountCalculator)"
    echo "file=$(has main:DiscountCalculator.cs)"
    echo "fileOnBranch=$(has discounts:DiscountCalculator.cs)"
    echo "parents=$(git show -s --format=%P main | wc -w)"
    echo "oldCommitsInMain=$(git merge-base --is-ancestor old-end main^1 && echo yes || echo no)"
    echo "sharedCommit=$([ "$(git merge-base main^1 discounts)" = "$(git rev-parse old-end)" ] && echo old-end || echo other)"
    """;

// Git gives the merge commit another hash than the question does. At the revert, it's the last commit of main.
var commands = question.Replace("7c1e2f4", "$(git rev-parse HEAD)")
    .Replace("# Add the registration to Program.cs", "echo 'builder.Services.AddScoped<DiscountCalculator>();' >> Program.cs");
const string commit = "git commit -am";
const string revert = "git revert -m 1 $(git rev-parse HEAD)";
const string secondMerge = "git merge discounts         # no conflicts";

var asked = Replay(commands);
var olderFix = Replay(Change(commands, commit, $"GIT_AUTHOR_DATE='2020-01-01T00:00:00Z' GIT_COMMITTER_DATE='2020-01-01T00:00:00Z' {commit}"));
var reset = Replay(Change(commands, revert, "git reset --hard HEAD~1"));
var revertedFirst = Replay(Change(commands, secondMerge, $"git revert HEAD\n{secondMerge}"));
var revertedAfter = Replay($"{commands}\ngit revert HEAD~1");

var controls = asked["version"] == "git version 2.56.1" && asked["registration"] == "1" && asked["file"] == "no"
    && revertedFirst["file"] == "yes" && revertedFirst["registration"] == "1"
    && revertedAfter["file"] == "yes" && revertedAfter["registration"] == "1";
var options = new Dictionary<string, bool>
{
    ["a"] = asked["fileOnBranch"] == "no",
    ["b"] = asked["parents"] == "1",
    ["c"] = asked["oldCommitsInMain"] == "yes" && asked["sharedCommit"] == "old-end" && reset["oldCommitsInMain"] == "no" && reset["file"] == "yes",
    ["d"] = olderFix["registration"] == "0",
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();
var observed = $"{asked["version"]}: main has the registration: {asked["registration"] == "1"}, the file: {asked["file"]}; the file on discounts: {asked["fileOnBranch"]}; "
    + $"parents of the second merge: {asked["parents"]}; old commits in main before it: {asked["oldCommitsInMain"]}; the file after a reset instead of the revert: {reset["file"]}; "
    + $"a registration dated before the revert gets merged: {olderFix["registration"] == "1"}; the file after a revert of the revert: {revertedFirst["file"]}, {revertedAfter["file"]}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL git-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS git-001: {observed}; only option {marked} matches");
return 0;

static string Change(string text, string old, string replacement) =>
    text.Contains(old) ? text.Replace(old, replacement) : throw new InvalidOperationException($"'{old}' isn't in the commands.");

// Runs the commands in a new container, and returns the name=value lines of the report.
static Dictionary<string, string> Replay(string commands)
{
    var script = $"{setup}\n{commands}\n{report}\n".ReplaceLineEndings("\n");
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
