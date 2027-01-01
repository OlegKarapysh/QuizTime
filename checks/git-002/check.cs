#:property PublishAot=false

// Check for git-002 (marked answer: a). Needs Docker.
// Makes three commits and runs the question's reset with Git 2.56.1 in a container, then tries one option at a time in
// a fresh copy. An option matches when it finds what it looks for and the branch ends at the newest of the three
// commits, with the files of all of them. As controls, the reflog lists the commits in the order that the explanation
// says, and Git drops the entries that are 31 days old, but keeps those that are 29 days old.

using System.Diagnostics;
using System.Globalization;

const string marked = "a";

const string setup = """
    git config --global init.defaultBranch main
    git config --global user.name Dev
    git config --global user.email dev@shop.example
    export GIT_EDITOR=true
    git init -q --bare /server.git
    mkdir /shop && cd /shop && git init -q
    git remote add origin /server.git
    echo 'class Order;' > Order.cs
    git add . && git commit -qm "Add Order"
    git push -q -u origin main
    export GIT_AUTHOR_DATE="$DATE" GIT_COMMITTER_DATE="$DATE"
    git switch -qc discounts
    for part in one two three
    do
        echo "// $part" > "$part.cs"
        git add . && git commit -qm "Part $part"
    done
    newest=$(git rev-parse HEAD)
    git reset --hard HEAD~3
    unset GIT_AUTHOR_DATE GIT_COMMITTER_DATE
    found=no
    """;

const string report = """
    echo "version=$(git --version)"
    echo "found=$found"
    echo "files=$(git ls-tree --name-only discounts | tr '\n' ' ')"
    echo "atNewest=$([ "$(git rev-parse discounts)" = "$newest" ] && echo yes || echo no)"
    echo "reflog=$(git reflog | cut -d' ' -f3- | head -n 4 | tr '\n' ';')"
    echo "commitExists=$(git cat-file -e "$newest" 2> /dev/null && echo yes || echo no)"
    """;

// Each option looks for its entry first, and does the second step only when there is one.
var options = new Dictionary<string, Dictionary<string, string>>
{
    ["a"] = Replay("""
        hash=$(git reflog | grep "Part three" | cut -d' ' -f1)
        if [ -n "$hash" ]; then found=yes; git reset --hard "$hash"; fi
        """),
    ["b"] = Replay("""
        hash=$(git log --all --oneline | grep "Part three" | cut -d' ' -f1) || true
        if [ -n "$hash" ]; then found=yes; git reset --hard "$hash"; fi
        """),
    ["c"] = Replay("""
        entry=$(git stash list | head -n 1 | cut -d: -f1)
        if [ -n "$entry" ]; then found=yes; git stash apply "$entry"; fi
        """),
    ["d"] = Replay("""
        hash=$(git log --oneline | grep -i "reset" | cut -d' ' -f1) || true
        if [ -n "$hash" ]; then found=yes; git revert "$hash"; fi
        """),
};
var afterReset = Replay("");
var after29Days = Replay("git reflog expire --all", daysAgo: 29);
var after31Days = Replay("git reflog expire --all", daysAgo: 31);
var collected = Replay("git gc --quiet --prune=now", daysAgo: 31);

const string moves = "reset: moving to HEAD~3;commit: Part three;commit: Part two;commit: Part one;";
var controls = afterReset["version"] == "git version 2.56.1" && afterReset["files"] == "Order.cs" && afterReset["reflog"] == moves
    && after29Days["reflog"] == moves && !after31Days["reflog"].Contains("Part") && collected["commitExists"] == "no";
var matching = options.Where(o => controls && o.Value["found"] == "yes" && o.Value["atNewest"] == "yes" && o.Value["files"] == "Order.cs one.cs three.cs two.cs")
    .Select(o => o.Key).ToArray();
var observed = $"{afterReset["version"]}: after the reset the branch has [{afterReset["files"]}], the reflog [{afterReset["reflog"]}]; "
    + $"{string.Join("; ", options.Select(o => $"{o.Key}: found {o.Value["found"]}, files [{o.Value["files"]}]"))}; "
    + $"the reflog after 29 days: [{after29Days["reflog"]}], after 31 days: [{after31Days["reflog"]}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL git-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS git-002: {observed}; only option {marked} matches");
return 0;

// Runs the commands in a new container, some days after the commits and the reset, and returns the name=value lines.
static Dictionary<string, string> Replay(string commands, int daysAgo = 0)
{
    var date = DateTimeOffset.UtcNow.AddDays(-daysAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    var script = $"DATE={date}\n{setup}\n{commands}\n{report}\n".ReplaceLineEndings("\n");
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
