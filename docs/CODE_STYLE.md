# Code style

`dotnet format` handles layout (`tools/format`, checked by `tools/verify`), and `.editorconfig` records the C# preferences. This guide covers what tools can't decide. Where it describes the code in `tools/QuizBank`, the code is the reference: if they disagree, fix the guide.

## Everywhere

- English, UTF-8, LF line endings, final newline (`.editorconfig`).
- Use the words docs/PLAN.md uses: question, concept, node, area, level, gate, check, source, batch. Don't invent synonyms in code or docs.
- Comments explain why, not what. No commented-out code. A TODO names its milestone: `// TODO(milestone 5): ...`.
- Each new package needs a reason in the PR description.
- Example names are neutral (Shop, Orders, Billing, Customer). The repo is public.

## C# tools (`tools/QuizBank`)

The tools are one .NET 10 console app. Each tool is a command (`quizbank validate`) with a wrapper script in `tools/` (`tools/validate`), so running them needs only the .NET SDK.

**Project setup**

- `tools/Directory.Build.props` sets net10.0, implicit usings, nullable and warnings as errors for every tool project. Don't relax them per project.
- Package versions go in `tools/Directory.Packages.props`. Project files reference packages without a version.
- A new project is added to `QuizTime.slnx`.

**Commands**

- `Cli.RunAsync(args, stdout, stderr)` parses arguments and returns the exit code. It takes writers instead of using `Console`, so tests call it directly.
- Exit codes: `0` passed, `1` found errors, `2` bad usage or environment (unknown command, no repo root, Docker not running), `130` cancelled with Ctrl+C. Environment problems are thrown as `EnvironmentException` and turned into exit code 2 by `Cli`. Ctrl+C and SIGTERM cancel the command's token instead of ending the process, so cleanup such as removing run-checks' container still runs.
- Errors go to stdout, one per line, as `file:line:column: message` with the file relative to the repo root and forward slashes (`Diagnostic`). A summary line comes last, like `validate: OK, 1 roadmap (41 nodes), 16 concepts, 9 questions`. `tools/recheck-report` reads this format back from run-checks and check-links, so change it there too.
- The tool's own messages are full sentences that end with a period and quote values in single quotes, and say how to fix the problem when it isn't obvious: `Concept 'x' does not list node 'linq'; add it to the concept in concepts/sample.yaml.` Schema errors are JsonSchema.Net's messages, a few of them reworded in `BankSchemas`, prefixed with the JSON pointer: `/targets/dotnet: Value is "integer" but should be "string"`.
- Output is deterministic: same input, same lines in the same order, in any culture. Format numbers with the invariant culture. run-checks prints results in question id order even though checks run in parallel.
- run-checks prints each passing check's `PASS` line. A failing SQL check's diagnostic is followed by the check's full output, indented four spaces, so the expected block can be updated from it.

**Code**

- File-scoped namespaces matching the folder (`QuizBank.Validation`). One main type per file.
- Keep logic apart from I/O. A validator collects `Diagnostic`s and returns a report; only `Cli` writes output.
- `sealed` records for data, `sealed` or `static` classes otherwise. Private fields are `_camelCase`.
- `var` everywhere. Pattern matching (`args is ["validate", .. var options]`) and switch expressions where they read better than `if` chains.
- An `if`, `else` or loop whose body is a single statement may skip braces, on the same line or the next. A body of two or more statements gets them.
- `/// <summary>` on public types and members whose purpose isn't obvious from the name.
- `[GeneratedRegex]` for regular expressions.
- No network in validate or lint. A tool that needs the network (the link checker) takes an `HttpMessageHandler` or similar seam, so tests can fake it.

## Checks (`checks/<id>/check.cs`)

A check proves a question's marked answer by running the question's own code on .NET 10. `checks/csharp-001/check.cs` is the reference.

- A file-based app with top-level statements and no project file. Directives come first: `#:sdk Microsoft.NET.Sdk.Web` when ASP.NET Core is needed, `#:package Name@1.2.3` with an exact version.
- The header comment names the question and the marked answer, and says how the check decides: `// Check for csharp-001 (marked answer: b).`
- Copy the question's code unchanged between markers. Statements go between `// --- snippet statements ---` and `// --- end snippet statements ---`; types go after `// --- snippet types ---` at the end of the file. Harness code stays outside the markers. `tools/validate` compares the snippet with the question's code, ignoring trailing spaces and blank lines at either end.
- Assert the exact claim: printed output, exception type, HTTP status, or the SQL sent (`ToQueryString()` or EF logging). For "what does this print" questions, capture the output and check that exactly one option matches it and that it is the marked one.
- On success, print `PASS <id>: <what was observed>` to stdout and return 0. On failure, print `FAIL <id>: <what was observed>; <what was expected>` to stderr and return 1.
- Deterministic: no wall-clock time, random values, network calls, or results that depend on thread scheduling, unless the question is about that and the check controls it.
- Database checks read the connection string from `QUIZTIME_PG`. run-checks creates an empty database for each check (`check_<id>`), passes its connection string in `QUIZTIME_PG`, and drops it afterwards, so checks can run in parallel. A check that reads `QUIZTIME_PG` is treated as a database check. Use only that database; never create or drop others.
- Compiler warnings are allowed. A snippet may warn on purpose: CS0252 on `object == string` is often the point of the question.
- Question code follows the same C# layout, so a copy passes `tools/verify`.

## SQL checks (`checks/<id>/check.sql`)

A SQL check is a script plus the output it must produce. `checks/postgresql-001/check.sql` is the reference.

```sql
-- Check for <id> (marked answer: c): only option c says 1 and 2.
CREATE TABLE orders (id int PRIMARY KEY, total numeric(10,2));
INSERT INTO orders VALUES (1, 10), (2, NULL);

-- --- snippet ---
SELECT count(total) AS priced, count(*) AS all_orders FROM orders;
-- --- end snippet ---

-- --- expected ---
-- priced|all_orders
-- 1|2
-- --- end expected ---
```

- PostgreSQL 16. Uppercase keywords, lowercase types and functions, snake_case identifiers.
- The header comment names the question and the marked answer, and says which output only the marked option states.
- Copy the question's SQL unchanged between `-- --- snippet ---` and `-- --- end snippet ---`; `tools/validate` compares them. Setup the question doesn't show goes before the snippet.
- run-checks runs the script in a fresh database it creates and drops, so the script needs no cleanup. Statements run one at a time with autocommit, as in psql. `BEGIN`/`COMMIT` work; psql meta-commands (`\set`), `COPY` and `BEGIN ATOMIC` function bodies don't. A statement that runs for more than 60 seconds fails the check.
- The expected block comes last. Each line starts with `--`. It holds the output of every statement that returns rows: a header of column names, then one line per row, values separated by `|`, in PostgreSQL's text format (`t`, `10.00`, `2026-11-02 08:00:00+00`) and `NULL` for null. Statements without rows (DDL, plain `INSERT`) print nothing. A blank `--` line separates consecutive results.
- A failing statement prints `ERROR <SQLSTATE>: <message>` and stops the script, so an answer that is an error is asserted the same way. As in psql, rows it returned before failing aren't printed. A line break in the message, or in a value, prints as `\n`.
- Values aren't escaped, as in psql: null and the text `NULL` print the same, and so does a `|` inside a value. When the difference matters to the answer, select `quote_nullable(x)` or `x IS NULL` instead of `x`.
- Trailing spaces don't count, because `.editorconfig` trims them.
- To write the block, leave it empty, run `tools/run-checks <id>`, and copy the output it prints after the failure, once you've confirmed it is the marked answer.

## YAML (questions, concepts, roadmaps)

The schemas and `tools/validate` enforce structure. Beyond that, follow the existing files:

- One question per file: `questions/<roadmap>/<node-id>/<question-id>.yaml`. The file name equals `id`. Ids are lowercase kebab-case; question ids are `<node-id>-<3-digit seq>`.
- Keys follow the order of the PLAN.md example, with a blank line between top-level sections, as in `questions/dotnet-developer/csharp/csharp-001.yaml`.
- Prose goes in block scalars (`|`, or `>-` for a one-paragraph takeaway), wrapped at about 80 characters. URLs and one-line fields such as `look_for` aren't wrapped.
- Quote strings that YAML would otherwise read as something else: versions (`dotnet: "10.0"`), `true`/`false`/`null`, and text containing `: ` or ` #`.
- Dates are ISO and unquoted: `checked: 2026-11-02`.
- Short records use inline maps with spaces inside the braces: `- { id: a, text: "..." }`.
- Code in a question is C# in the style above, about 20 lines at most.
- Explanations have no code blocks. The app shows paragraphs, `-` and `1.` lists, and `code` in backticks, and joins every other line into one paragraph. Put a fix into a sentence: ``Pass the clock: `Task.Delay(delay, time)` ``.

What makes a good question (no trivia, option lengths, explanations, sources) is in the PLAN.md section "Question writing rules". It isn't repeated here. `tools/validate` enforces the parts a tool can decide: the longest option is at most 1.3 times the shortest (not for ordering questions); across the bank the correct option is the longest in at most 35% of single-choice questions, once there are 20; Learn links pin `?view=aspnetcore-10.0` (ASP.NET Core) or a 10.0 view (API reference), and PostgreSQL links use `/docs/16/`; a check's snippet matches the question's code; and no name from `private/denylist.txt` appears in roadmaps, concepts, questions or checks, as a word of its own or as part of a camelCase identifier (`AcmeOrders`, `myAcme`, `IAcmeClient`). A name of several words is also found across a line break, joined by `-` or `_`, or written as one word.

## Scripts (`tools/<name>`, `.githooks/`)

- Bash, no extension, executable: `#!/usr/bin/env bash` and `set -euo pipefail`. Quote every variable.
- A tool's wrapper finds the repo root from its own path and `exec`s the console app, like `tools/validate`. Logic belongs in C#, not in the script.

## Roadmap app (`app/`)

- TypeScript in strict mode, built with Vite, tested with Vitest and jsdom, linted and formatted with Biome (warnings fail). `npm --prefix app run verify` runs all of it, and `tools/verify` runs that.
- No packages in the shipped app: `package.json` has only `devDependencies`, with exact versions and a lock file. Adding one that ships needs a good reason.
- No external requests, accounts, analytics or cookies. Results stay in `localStorage`. The Content-Security-Policy that `vite.config.ts` puts in the page enforces it, so don't loosen it to make something work.
- The two fonts, Inter and JetBrains Mono, are files in `public/fonts/` with their licences beside them. `font-src 'self'` in the policy lets the app load them from its own address and nowhere else.
- Bank text is data. Build elements with `h()` and show text with `inlineText` or `richText` and code with `highlight`, which only create text nodes. Never use `innerHTML`; the policy blocks it in browsers that support Trusted Types.
- The app reads JSON that `tools/build-app-data` wrote, built into the bundle. It never parses YAML in the browser. Only `verified` and `reviewed` questions go in.
- Keep rules apart from pages: `quiz.ts`, `scoring.ts` and `results.ts` don't touch the page, and `views/` holds what's on it.
- Single- and multi-choice options keep the bank's order, because explanations name them by letter ("option d").
- `#/<roadmap>/<node-id>` addresses are permanent. Other sites link to them.
- Everything works with the keyboard and at phone width. When a page or question changes, focus moves to its heading. Never show correct and wrong by colour alone.

### Look of the app

A quiz reads like a test run: some questions pass, and what's left is a list of gaps with something to read for each. The tokens at the top of `styles.css` hold every colour and the spaces, corners and sizes that repeat.

- **The run bar** is the one thing to remember, so nothing else competes with it. One segment per question (per quiz on the roadmap), always in their order: solid for a pass, hollow for a gap, half full for a partly right answer, a thin line for the question on screen. Build it with `runBar`.
- **Purple means you can act, or you are here.** Green and amber mean answers and nothing else. A wrong answer is an amber gap; red is only for something the app or a form couldn't do.
- Dark and light are equals and follow the system, so write each colour as `light-dark(<light>, <dark>)`. Text needs a contrast of 4.5:1 on its ground, marks and control borders 3:1. Segments not answered yet are fainter on purpose, so words or a count beside the bar always say how many there are.
- Depth comes from grounds and thin lines, never from shadows. Related rows share one border instead of being separate cards.
- Checking an answer doesn't move the start of the list of options, and the page scrolls no further than it takes to show the outcome. Rows can still move down, because a note such as "Your pick" can make the row above taller. The tests have no layout, so check this in a browser.
- Words are in Inter, code and counts that line up are in JetBrains Mono. Emphasis is weight, never italics or capitals.
- The clean run, when every segment locks into one bar, is the only celebration. No praise, exclamation marks or emoji.
- Syntax colours come from `highlight.ts`, which guesses from tokens. Never use one to point at the line that matters.

## Dependencies

[Renovate](https://docs.renovatebot.com/) keeps every pinned version current, set up in `.github/renovate.json5`: NuGet (the tools and the checks' `#:package` lines), npm, actions, Node and the PostgreSQL image.

- It opens PRs on Mondays, for releases at least 3 days old. Minor and patch updates merge by themselves once every CI job is green. Major versions wait for a person.
- Pin exact versions, so an update is always a PR that CI has tested.
- Microsoft and Npgsql packages stay on 10.x and PostgreSQL on 16, because the bank covers those. Raise the limits in the config when the bank moves on.
- A new Node major also needs `engines` in `app/package.json`, README.md and AGENTS.md changed by hand.
- An update that fails CI may mean a question's answer changed. Fix the cause; never loosen the check to merge it.

## GitHub Actions

- Pin actions to a major version (`actions/checkout@v7`); pin `docker://` steps to an exact image version. Renovate proposes bumps for both.
- Least-privilege `permissions:`, `contents: read` unless a job writes.
- Every job has `timeout-minutes`.
- actionlint runs in CI, and in `tools/verify` when it's installed.

## Markdown

- Sentence-case headings, fenced code blocks with a language, relative links between repo files.
- Docs describe the repo as it is now. Planned things carry their milestone.
