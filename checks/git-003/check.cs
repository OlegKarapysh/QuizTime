#:property PublishAot=false

// Check for git-003 (marked answer: d). Needs Docker.
// Replays the question with Git 2.56.1 in a container: a committed settings file, a new line in .gitignore, and an edit
// that git status lists. Then it tries one option at a time in a fresh copy and edits the file again. An option matches
// when git status no longer mentions the file and the file is still there with the last edit. As controls, the new line
// already matches a file in another folder before it's committed, git rm without --cached deletes the file, and a pull
// deletes the file of a teammate, or fails if the teammate has changed it.

using System.Diagnostics;

const string marked = "d";

const string setup = """
    git config --global init.defaultBranch main
    git config --global user.name Dev
    git config --global user.email dev@shop.example
    git config --global pull.rebase false
    file=src/Shop.Api/appsettings.Development.json
    git init -q --bare /server.git
    mkdir -p /shop/src/Shop.Api && cd /shop && git init -q
    git remote add origin /server.git
    echo '{ "Db": "shared" }' > $file
    echo 'bin/' > .gitignore
    git add . && git commit -qm "Add the settings"
    git push -q -u origin main
    git clone -q /server.git /teammate
    git clone -q /server.git /teammate-with-changes
    echo '{ "Db": "teammate" }' > /teammate-with-changes/$file
    echo 'appsettings.Development.json' >> .gitignore
    echo '{ "Db": "mine" }' > $file
    mkdir other && echo '{}' > other/appsettings.Development.json
    before=$(git status --porcelain | tr '\n' ';')
    """;

const string report = """
    if [ -e $file ]; then echo '{ "Db": "edited again" }' > $file; exists=yes; else exists=no; fi
    echo "version=$(git --version)"
    echo "before=$before"
    echo "exists=$exists"
    echo "status=$(git status --porcelain -- $file)"
    echo "tracked=$(git ls-files $file | wc -l)"
    echo "inHistory=$(git log --oneline -- $file | grep -c 'Add the settings')"
    git push -q
    echo "teammate=$(cd /teammate && git pull -q > /dev/null 2>&1 && echo pulled || echo failed), file: $([ -e /teammate/$file ] && echo there || echo deleted)"
    echo "teammateWithChanges=$(cd /teammate-with-changes && git pull -q > /dev/null 2>&1 && echo pulled || echo failed), file: $(cat /teammate-with-changes/$file)"
    """;

var asked = Replay("");
var options = new Dictionary<string, Dictionary<string, string>>
{
    ["a"] = Replay("""
        sed -i 's|^appsettings|**/appsettings|' .gitignore
        grep -qx '\*\*/appsettings.Development.json' .gitignore
        """),
    ["b"] = Replay("""git commit -qm "Ignore the settings" .gitignore"""),
    ["c"] = Replay("git restore --staged $file"),
    ["d"] = Replay("""
        git rm --cached $file
        git commit -qm "Stop tracking the settings"
        """),
};
var stagedFirst = Replay("git add $file && git restore --staged $file");
var notCached = Replay("git rm -q -f $file");

const string modified = "M src/Shop.Api/appsettings.Development.json";
var d = options["d"];
var controls = asked["version"] == "git version 2.56.1" && asked["before"] == $"M .gitignore; {modified};" && asked["status"] == modified
    && stagedFirst["status"] == modified && notCached["exists"] == "no" && d["inHistory"] == "1"
    && d["teammate"] == "pulled, file: deleted" && d["teammateWithChanges"] == """failed, file: { "Db": "teammate" }""";
var matching = options.Where(o => controls && o.Value["status"] == "" && o.Value["exists"] == "yes").Select(o => o.Key).ToArray();
var observed = $"{asked["version"]}: git status in the question [{asked["before"]}]; "
    + $"{string.Join("; ", options.Select(o => $"{o.Key}: status [{o.Value["status"]}], file on disk: {o.Value["exists"]}, tracked: {o.Value["tracked"]}"))}; "
    + $"after git rm without --cached, file on disk: {notCached["exists"]}; a teammate {d["teammate"]}; a teammate with changes {d["teammateWithChanges"]}";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL git-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS git-003: {observed}; only option {marked} matches");
return 0;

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
