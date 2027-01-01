#:package Npgsql@10.0.4
#:package Testcontainers.PostgreSql@4.17.0
#:property PublishAot=false

// Check for github-004 (marked answer: c). Needs Docker.
// Pushes a real database password to a bare Git repository that stands for the one on GitHub, takes a stranger's clone,
// and carries out options a, b and d with Git 2.56 in a container. Then it logs in to a real database (PostgreSQL 16)
// with each password that Git still gives away. An option is enough only when no copy yields a password that works.
// For option d, the repository on the server is gone, which is stricter than making it private: only the clone is left.
// Option c changes the password in the database, and the stranger tries the old one again. What GitHub itself keeps
// after a force push (cached views, pull requests) can't be run here; GitHub's docs state it.

using System.Diagnostics;
using Npgsql;
using Testcontainers.PostgreSql;

const string marked = "c";
const string leaked = "leaked-password";
const string replacement = "new-password";

await using var database = new PostgreSqlBuilder("postgres:16.15").WithUsername("billing").WithPassword(leaked).Build();
await database.StartAsync();

var found = ReplayGit();
var beforeChange = new Dictionary<string, bool>();
foreach (var (copy, password) in found) beforeChange[copy] = await CanLogInAsync(password);

// Option c. A session that a stranger opened before stays open.
await using var openSession = await OpenAsync(leaked);
await using (var admin = await OpenAsync(leaked))
await using (var command = new NpgsqlCommand($"ALTER ROLE billing PASSWORD '{replacement}'", admin))
{
    await command.ExecuteNonQueryAsync();
}

var oldPasswordWorks = await CanLogInAsync(found["clone from before"]);
var newPasswordWorks = await CanLogInAsync(replacement);
await using var stillOpen = new NpgsqlCommand("SELECT current_user", openSession);
var sessionSurvives = (string?)await stillOpen.ExecuteScalarAsync() == "billing";

var controls = beforeChange["fresh clone before any step"] && found["file after a"] == "" && newPasswordWorks && sessionSurvives;
var matching = new Dictionary<string, bool>
{
    ["a"] = !beforeChange["fresh clone after a"] && !beforeChange["clone from before"],
    ["b"] = !beforeChange["fresh clone after b"] && !beforeChange["clone from before"],
    ["c"] = !oldPasswordWorks,
    ["d"] = !beforeChange["clone from before"],
}.Where(option => controls && option.Value).Select(option => option.Key).ToArray();
var observed = $"logins with the password found in each copy: {string.Join(", ", beforeChange.Select(pair => $"{pair.Key} [{(pair.Value ? "works" : "no")}]"))}; "
    + $"after the change in the database: old password [{(oldPasswordWorks ? "works" : "refused")}], new password [{(newPasswordWorks ? "works" : "refused")}], "
    + $"session opened before [{(sessionSurvives ? "still open" : "closed")}]";

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL github-004: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS github-004: {observed}; only option {marked} matches");
return 0;

async Task<NpgsqlConnection> OpenAsync(string password)
{
    var settings = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { Password = password, Pooling = false };
    var connection = new NpgsqlConnection(settings.ConnectionString);
    await connection.OpenAsync();
    return connection;
}

async Task<bool> CanLogInAsync(string password)
{
    if (password == "") return false;
    try
    {
        await using var connection = await OpenAsync(password);
        return true;
    }
    catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InvalidPassword)
    {
        return false;
    }
}

static Dictionary<string, string> ReplayGit()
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
        export FILTER_BRANCH_SQUELCH_WARNING=1
        git config --global user.name Dev
        git config --global user.email dev@example.com
        git config --global init.defaultBranch main
        mkdir /shop && cd /shop
        git init -q --bare github.git
        git clone -q github.git yours 2> /dev/null

        # Prints the password that the whole history of a clone still shows.
        password() { git -C "$1" log --all -p | sed -n 's/^[-+].*"Password": "\([^"]\{1,\}\)".*/\1/p' | sort -u; }

        cd /shop/yours
        echo '// Shop' > Program.cs
        git add . && git commit -qm start
        echo '{ "Password": "{{leaked}}" }' > appsettings.json
        git add . && git commit -qm 'Add settings'
        leak=$(git rev-parse HEAD)
        echo '// Shop 2' > Program.cs
        git commit -qam 'More code' && git push -q origin main
        git clone -q /shop/github.git /shop/stranger
        echo "fresh clone before any step=$(password /shop/stranger)"

        # Option a.
        echo '{ "Password": "" }' > appsettings.json
        git commit -qam 'Remove the password' && git push -q origin main
        git clone -q /shop/github.git /shop/after-a
        echo "file after a=$(sed 's/.*: "\(.*\)".*/\1/' /shop/after-a/appsettings.json)"
        echo "fresh clone after a=$(password /shop/after-a)"

        # Option b. The server still has the old commit for everybody who knows its hash.
        git filter-branch --index-filter 'git rm -q --cached --ignore-unmatch appsettings.json' -- --all > /dev/null
        git push -q --force --all origin
        git clone -q file:///shop/github.git /shop/after-b
        echo "fresh clone after b=$(password /shop/after-b)"
        echo "old commit by its hash after b=$(git -C /shop/github.git show $leak:appsettings.json | sed 's/.*: "\(.*\)".*/\1/')"

        # Option d: nobody can reach the repository any more.
        rm -rf /shop/github.git
        echo "clone from before=$(password /shop/stranger)"
        """.ReplaceLineEndings("\n") + "\n");
    process.StandardInput.Close();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"The Git container failed: {output}{errors.Result}");
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
}
