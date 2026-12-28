# Testing and verification strategy

Two different things have to be correct here, and they're verified in different ways:

- **Code:** the tools, the check harness and the app. Verified by tests, the compiler (warnings are errors) and formatting checks.
- **Content:** each question's marked answer. Verified by the five gates in the PLAN.md section "Verification pipeline". After merge, `weekly-recheck.yml` runs every check and link again once a week.

A bug in the code weakens the content without anyone noticing: a validator that misses a rule lets bad questions through. So tool tests are held to a higher bar than usual. Every rule must be shown to fire.

## Where each check runs

| Check | Local | pre-commit | PR CI | `main` CI | Weekly | Available |
| --- | --- | --- | --- | --- | --- | --- |
| `dotnet format` (tools and checks) | `tools/verify` | | ✓ | ✓ | | now |
| Build with warnings as errors, tool tests | `tools/verify` | | ✓ | ✓ | | now |
| Gate 1: schemas and cross-references | `tools/validate` | ✓ | ✓ | ✓ | | now |
| actionlint | `tools/verify` if installed | | ✓ | ✓ | | now |
| Gate 1: lint rules (option lengths, pinned docs, check snippets, denylist) | `tools/validate` | ✓ | ✓, without denylist | ✓, without denylist | | now |
| Gate 2: run checks | `tools/run-checks` | | changed questions | all | all | now |
| Link check | `tools/check-links` | | changed questions | all | all | now |
| Gate 1 on the calibration questions | `tools/verify` | | ✓ | ✓ | | now |
| The app: lint, type check, tests, production build | `tools/verify` | | ✓ | ✓ | | now |
| Gates 3–5: blind solve, audit, fix loop | write-quiz-batch skill | | | | | now |
| Gate calibration | write-quiz-batch skill | | | | | now |

CI's verify job runs `tools/verify`; its checks job runs `tools/run-checks` and `tools/check-links`. Those two stay out of `tools/verify` because they need Docker and the network. PLAN.md puts the lint rules in gate 1, so they belong in `tools/validate` and run wherever it runs. The denylist needs `private/`, which CI can't see, so it only runs locally: in the pre-commit hook and in the batch skill. The hook validates a copy of the staged files, so the `tools/validate` wrapper passes `--denylist` with the real repo root's `private/denylist.txt`. Without that file, validate says so in its summary line. When a tool lands, wire it into `tools/verify` (if it's offline and fast) or the checks job, the hook if it's fast, and CI in the same PR, and update this table.

"Changed questions" means `--changed-since <PR base>`: questions whose YAML file or `checks/<id>/` folder differs from the merge base. Any other change can change every result (the tools, `global.json`, build files the checks would inherit, such as a `Directory.Build.props` above `checks/`, CI), so it selects every question. The exceptions are the rest of the bank (`concepts/`, `roadmaps/`, `schema/`), `docs/`, Markdown files, `tools/QuizBank.Tests/`, `calibration/`, `app/`, `.claude/` and `.githooks/`.

## Testing the tools

xunit v3 on Microsoft.Testing.Platform, in `tools/QuizBank.Tests`. Run all of them with `dotnet test --solution QuizTime.slnx`, or one with `--filter-method "*Test_name"` (see AGENTS.md).

**Break one thing in a throwaway bank.** `TestRepo` writes the real schemas plus a small valid roadmap, concept file, question and check to a temp folder. A test changes one thing with `Replace`, `Move`, `Write` or `Delete`, runs the validator, and asserts the exact message and the line it points to (`AssertError`). `TestRepo` is the shared fixture, so new tests don't need fixture files.

- Every rule gets at least one test that makes it fire, and the sample bank must stay clean (`Sample_repo_is_valid`). Write that test first, watch it fail, then implement the rule. A rule with no failing test is unproven.
- Assert the full message and its location, not just "some error". Messages are part of the interface: agents read them and fix files from them.
- The validator's tests are split by area: `QuestionSchemaTests`, `ReferenceTests` (questions, concepts and roadmaps), `VerificationTests`, `LintTests`, `CheckSnippetTests` and `DenylistTests`. `BankValidatorTests` keeps the ones on whole repos.
- Test the commands through `Cli.RunAsync` with string writers: exit codes, the summary line, and usage errors.
- Keep one test against the real repo (`Real_repo_is_valid`), so a bad commit to the bank fails the tests too.
- Test names read as sentences: `Unknown_node_is_reported`, `Bad_usage_exits_with_2`. Group related tests with a `// Questions: references` style comment.

**No network in tests.** The link checker gets a fake `HttpMessageHandler` and a delay function that doesn't sleep (`LinkCheckerTests`). Real link checks run only in the CI jobs meant for them.

**Check harness tests** run checks for real. `CheckRunnerTests` runs C# checks with `dotnet run` (a pass, a FAIL line, a compile error, a crash, no PASS line); they need only the .NET SDK. `DatabaseCheckTests` runs SQL checks and a C# database check against PostgreSQL 16, through `PostgresFixture`, which starts the server the way run-checks does: `QUIZTIME_PG` if set, else a `postgres:16.15` container. Without Docker those tests skip and show why. `PostgresServerTests` covers a start that goes wrong, with a fake `docker` script and `FakePostgres`, so it needs neither. In CI they must never skip: the verify job sets `QUIZTIME_REQUIRE_DOCKER=1`, and then a missing Docker fails them, so a broken harness can't pass as skipped.

## Testing the app

Vitest, in `app/src/*.test.ts`, next to the code. Run all of them with `npm --prefix app test`.

- **Rules** (`quiz.ts`, `scoring.ts`, `results.ts`, `router.ts`, `text.ts`, `highlight.ts`) are tested directly, with made-up questions from `fixtures.ts` and a random source that repeats.
- **Pages** are tested through `startApp` in jsdom, as a person uses them: open an address, press a button by its text, read the page. "Reload" means starting the app again on the same `localStorage`.
- **The real bank:** `bank.test.ts` reads what `tools/build-app-data` wrote, checks that it has the shape `bank.ts` declares, and shows and scores every question in it. `tools/verify` writes that file first.
- jsdom has no layout, no Content-Security-Policy and no real keyboard, so check those in a browser (see "Verifying your change").

## Verifying questions

The gates, in short. The full rules are in PLAN.md.

1. **Schema and lint** (`tools/validate`).
2. **Run it** (`tools/run-checks`): `checks/<id>/check.cs` or `check.sql` asserts the marked answer.
3. **Blind solve** (`blind-solver` subagent): no tools, a different model from the writer, never sees the answer. Its whole prompt is the output of `tools/solver-input <id>`.
4. **Adversarial audit** (`adversarial-reviewer` subagent): tries to break the question and opens every source.
5. **Fix loop:** at most two rounds. Anything still failing is dropped and listed in the PR.

Rules for agents running the gates:

- Run them in order. A question that fails gate N doesn't go to gate N+1 until it's fixed.
- Record each result in the question's `verification` block from the gate's actual output, with the date. Never record a result you didn't observe.
- **Prove a check can fail.** Before committing a new check, change its marked answer (for a SQL check, put a wrong option's claim in the expected block), confirm `tools/run-checks <id>` prints `FAIL`, then change it back. A check that passes no matter what proves nothing.
- `method: docs` questions have no runnable proof. Gate 4 treats them with extra suspicion, and the PR lists them.

### Gate calibration

The gates are prompts and code, and both drift. Milestone 3 plants three faulty questions: a wrong marked answer, two defensible answers, and a false sentence in an explanation. Keep them in a top-level `calibration/` folder laid out like the bank (`calibration/questions/`, `calibration/checks/`). That keeps them out of the pool in `questions/`, and out of `tools/`, where the test project would compile their checks and `tools/Directory.*.props` would break them as file-based apps. `calibration/schema`, `roadmaps` and `concepts` are symlinks to the real ones, so every tool runs on it with `--root calibration`. `tools/verify` runs gate 1 on it; its checks never run in CI, because one of them fails on purpose. `calibration/README.md` is the answer key, and the procedure is in `.claude/skills/write-quiz-batch/references/calibration.md`.

Re-run calibration whenever `SKILL.md`, a subagent prompt or the model behind a gate changes. Each planted fault must still be caught, and the run report names the gate that caught it. Put the results in the PR.

## Verifying your change

`tools/verify` is necessary, not sufficient. Also do the check for what you changed:

| You changed | Also do |
| --- | --- |
| A tool | Run it on the real bank and read the output. For a new rule, show it firing in its test. |
| A question or check | Run `tools/validate`, `tools/run-checks <id>` and `tools/check-links <id>`, prove the check can fail, then run gates 3–4 through the skill. |
| A schema | Run `tools/validate` on the whole bank, and add tests for the constraint in both directions. |
| A workflow | Push the branch and watch the run with `gh run watch`. A workflow isn't verified until it has run. `weekly-recheck.yml` and `pages.yml` only run from `main`: run their scripts locally, and say in the PR that the first real run is still to come. |
| A skill or subagent prompt | Run gate calibration. |
| The app | `tools/build-app-data`, `npm --prefix app run build`, then `serve` and open `localhost:4173/QuizTime/`. Take one node quiz end to end with a wrong answer, reload, and confirm the result persisted. Try it with the keyboard and at phone width, and check that no request leaves the site. |
| Docs only | Check that every command and path you mention exists. |

Say in the PR what you ran and what you couldn't run (for example, Docker unavailable). "Should work" isn't verification.

## CI

- **`ci.yml`** (now): on PRs, pushes to `main` and manual runs. The `verify` job runs `tools/verify` on the SDK from `global.json` and the Node version from `app/.nvmrc`, with `QUIZTIME_REQUIRE_DOCKER=1`. The `checks` job runs `tools/run-checks` and `tools/check-links`: on PRs with `--changed-since` the PR's base commit, on `main` and manual runs for every question. run-checks starts its own `postgres:16.15` container, so CI and local runs use the same server; the link check runs even when a check failed. A `workflows` job runs actionlint. A new push to a PR cancels the PR's older run; runs on `main` always finish.
- **`weekly-recheck.yml`** (now): Mondays at 05:17 UTC and on manual runs, always on `main`. It runs `tools/run-checks` and `tools/check-links` for every question. When either fails, it opens an issue labelled `weekly-recheck`, or adds a comment to the one that's still open. It never edits questions: whoever handles the issue confirms each failure, then fixes or quarantines the question.
  - `tools/recheck-report` writes the issue text from what the two tools printed. It lists a question for quarantine only when its check failed or its link is broken. A tool that printed no summary line didn't finish (Docker or the build failed, or it timed out), so it lists no questions. A page that stayed unreachable (429, 5xx, no answer), a lost database connection or an unreachable NuGet feed is listed under "Not checked".
  - Exit codes can't make that distinction: a rate-limited page exits with 1, and so does a tool that doesn't build. If you reword a summary line or one of those messages, `RecheckReportTests` fails until `ToolOutput` matches again.
  - Scheduled and manual runs need the workflow file on `main`, so a change to it only runs for real after the merge. GitHub turns scheduled workflows off in a public repo after 60 days without activity.
- **`pages.yml`** (now): on pushes to `main`. It runs `tools/build-app-data`, builds the app and deploys it to GitHub Pages.
  - It needs Pages turned on once: Settings → Pages → Source: GitHub Actions. Until then the deploy job fails.
  - It doesn't wait for `ci.yml`. PRs must be green before merge, and `tools/build-app-data` refuses a bank that fails validation.

## Flaky checks

- A flaky check is a bug. Don't re-run until green. Find the nondeterminism (time, ordering, network) and remove it.
- The link checker sends at most one request per second to each site, so a full run takes about as many seconds as the bank cites Learn pages. Learn answers 429 (Too Many Requests) after about 85 requests at full speed. It sends no `Retry-After` and doesn't say what the limit is, so the gap is a margin that worked on GitHub's runners, not a documented value.
- The link checker retries transient errors (timeouts, 429, 5xx) with backoff before failing. Pages a site still refuses with 429 get two more rounds, each after a one-minute pause, because a rate limit outlasts the backoff. Every request opens a new connection: Learn goes on refusing one it has answered with 429, while a new one sometimes gets through sooner. A page that never opens still fails the run. A 404 or a missing anchor fails at once.
