#:property PublishAot=false

// Check for github-001 (marked answer: b). Needs Docker.
// Replays the question with real Git 2.56 in a container: a bare repository stands for the one on GitHub, one clone for
// yours, and another clone does what the merge button does. It proves what follows from Git's history: which commits are
// in the branch but not in main, and whether merging the two conflicts. It can't show GitHub's own pages; GitHub's docs
// state the same result for a squash merge. Option a needs the squash commit to have other files than the branch, b needs
// the branch's commits to be missing in main, c needs the merge to move the branch on the server, and d needs the second
// pull request to go wrong after a normal merge commit too. The advice in the explanation (rebase --onto) must work.

using System.Diagnostics;

const string marked = "b";

var squash = Replay("git merge -q --squash origin/discounts && git commit -qm 'Discounts (#1)'");
var mergeCommit = Replay("git merge -q --no-ff -m 'Merge pull request #1' origin/discounts");

var controls = squash["commits"] == "commit 1,commit 2,commit 3,commit 4," && squash["conflict"] == "yes"
    && squash["rebased commits"] == "commit 4," && squash["rebased conflict"] == "no";
var matching = new Dictionary<string, bool>
{
    ["a"] = squash["same files"] == "no",
    ["b"] = squash["merged commits in main"] == "0" && squash["new commits in main"] == "1" && mergeCommit["merged commits in main"] == "3",
    ["c"] = squash["branch moved"] == "yes" || squash["push"] == "rejected",
    ["d"] = mergeCommit["commits"] != "commit 4," || mergeCommit["conflict"] == "yes",
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"after the squash merge: {Describe(squash)}; after a merge commit: {Describe(mergeCommit)}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL github-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS github-001: {observed}; only option {marked} matches");
return 0;

static string Describe(Dictionary<string, string> result) => string.Join(", ", result.Select(pair => $"{pair.Key} [{pair.Value.TrimEnd(',')}]"));

static Dictionary<string, string> Replay(string mergeButton)
{
    var start = new ProcessStartInfo("docker", ["run", "--rm", "-i", "--network", "none", "--entrypoint", "sh", "alpine/git:v2.56.1", "-s"])
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = Process.Start(start)!;
    var errors = process.StandardError.ReadToEndAsync();
    process.StandardInput.Write($$"""
        set -eu
        git config --global user.name Dev
        git config --global user.email dev@example.com
        git config --global init.defaultBranch main
        mkdir /shop && cd /shop
        git init -q --bare github.git
        git clone -q github.git yours 2> /dev/null

        # The branch with three commits, as pushed for the first pull request.
        cd /shop/yours
        echo 'max = 10' > discounts.txt
        git add . && git commit -qm start && git push -q origin main
        git switch -qc discounts
        for i in 1 2 3; do echo "max = 1$i" > discounts.txt; git commit -qam "commit $i"; done
        git push -qu origin discounts
        merged=$(git rev-parse HEAD)

        # The merge button.
        git clone -q /shop/github.git /shop/button && cd /shop/button
        { {{mergeButton}}; } > /dev/null
        git push -q origin main
        echo "same files=$(git diff --quiet main origin/discounts && echo yes || echo no)"

        # The fourth commit, in your clone. A push without force works only if the branch on the server hasn't changed.
        cd /shop/yours
        echo "branch moved=$([ "$(git ls-remote origin refs/heads/discounts | cut -f1)" = "$merged" ] && echo no || echo yes)"
        echo 'max = 20' > discounts.txt
        git commit -qam 'commit 4'
        echo "push=$(git push -q origin discounts && echo accepted || echo rejected)"

        # The second pull request: the commits that main doesn't have, and a trial merge.
        cd /shop/github.git
        list() { git log --reverse --format=%s "main..$1" | tr '\n' ','; }
        conflict() { code=0; git merge-tree --write-tree main "$1" > /dev/null || code=$?; case $code in 0) echo no;; 1) echo yes;; *) echo "error $code";; esac; }
        echo "commits=$(list discounts)"
        echo "conflict=$(conflict discounts)"
        echo "merged commits in main=$(git log --format=%s main | grep -c '^commit [123]$' || true)"
        echo "new commits in main=$(git rev-list --count --first-parent main ^$(git rev-list --max-parents=0 main))"

        # The advice: take over only the new commits.
        cd /shop/yours
        git fetch -q
        git rebase -q --onto origin/main $merged
        git push -q --force origin discounts
        cd /shop/github.git
        echo "rebased commits=$(list discounts)"
        echo "rebased conflict=$(conflict discounts)"
        """.ReplaceLineEndings("\n") + "\n");
    process.StandardInput.Close();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"The Git container failed: {output}{errors.Result}");
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
}
