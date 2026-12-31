# AGENTS.md

Instructions for coding agents (Claude Code, Codex, Copilot and others) working in this repo. Humans start at [README.md](README.md).

## What this repo is

A public, verified question bank for .NET 10 developers, the tooling that verifies it, and a roadmap quiz app. Questions are written by agents in weekly batches. No question reaches anyone until its marked answer has been proven by running code, a blind solver, an adversarial reviewer and sources that were opened and confirmed.

[docs/PLAN.md](docs/PLAN.md) is the source of truth for what to build. Its "Decisions locked in" table holds requirements, not suggestions: ask Oleh before changing one.

**Status:** milestones 1 (repo skeleton, `tools/validate`), 2 (lint rules, run-checks, link checker, the checks CI job), 3 (the write-quiz-batch skill, blind-solver and adversarial-reviewer, gate calibration), 4 (the first weekly batch: 38 new questions rebuilt from past quizzes, plus the first week's review questions) and 5 (the roadmap app, live at <https://olegkarapysh.github.io/QuizTime/>) are done. Update this line when a milestone's acceptance check passes.

## Repo map

| Path | What | When |
| --- | --- | --- |
| `docs/PLAN.md` | Plan: schemas, writing rules, gates, milestones | now |
| `docs/CODE_STYLE.md` | Style for C# tools and checks, YAML, scripts, the app | now |
| `docs/TESTING.md` | Testing and verification strategy | now |
| `schema/*.schema.json` | JSON Schemas for roadmaps, concepts and questions, plus shared definitions | now |
| `roadmaps/`, `concepts/`, `questions/` | The bank | now |
| `checks/<id>/check.cs`, `check.sql` | Runnable proof for one question | now |
| `tools/QuizBank/` | The tools: one .NET 10 console app, one command per tool (`Validation/`, `Checks/`, `Links/`, `Solving/`, `Recheck/`, `App/`) | now |
| `tools/QuizBank.Tests/` | xunit v3 tests for the tools | now |
| `tools/validate`, `tools/run-checks`, `tools/check-links`, `tools/solver-input`, `tools/recheck-report`, `tools/build-app-data` | Wrapper scripts, one per tool | now |
| `tools/verify`, `tools/format` | Dev scripts | now |
| `.github/workflows/ci.yml` | CI on PRs and `main`: `tools/verify`, run-checks and check-links, actionlint | now |
| `.github/workflows/weekly-recheck.yml` | Every check and link once a week; a failure opens an issue listing the questions to quarantine | now |
| `.github/workflows/pages.yml` | On push to `main`: build the app with the verified and reviewed questions and deploy it to GitHub Pages | now |
| `.github/renovate.json5` | Renovate: weekly update PRs for every pinned version; minor and patch ones merge when CI is green | now |
| `.claude/` | Claude Code settings, hooks, the app's launch config and the `small-commits` skill | now |
| `.claude/skills/write-quiz-batch/`, `.claude/agents/` | Batch skill (gates 3-5, calibration), blind-solver, adversarial-reviewer | now |
| `calibration/` | Questions with planted faults for gate calibration; a bank root of its own (`--root calibration`), never in the pool | now |
| `app/` | Roadmap quiz app (TypeScript, Vite), deployed to `/QuizTime/` on GitHub Pages | now |
| `private/` | Git-ignored: Oleh's weekly exports, name denylist | local only |

## Commands

Needs the .NET 10 SDK, Node 26 for the app, and Docker for the database checks and the checks that start containers of their own. Once per clone, enable the pre-commit hook: `git config core.hooksPath .githooks`. It runs gate 1 on the staged files, not the working tree.

This table is the canonical command list. Other docs show a subset and link here. `tools/validate`, `tools/run-checks`, `tools/check-links`, `tools/solver-input`, `tools/recheck-report` and `tools/build-app-data` print every option with `--help`.

| Command | What it does |
| --- | --- |
| `tools/verify` | Everything CI's verify job runs: format check, build and tests (warnings are errors), validate, the app's lint, type check, tests and build, actionlint if installed. Must pass before every commit. |
| `tools/format` | Apply the formatting `tools/verify` checks |
| `tools/validate` | Gate 1 on the real bank: schemas, cross-references, then the lint rules and the denylist |
| `tools/run-checks` | Gate 2: every question's check. Starts PostgreSQL 16 in Docker for database checks. |
| `tools/run-checks --changed-since main` | Only the questions changed on your branch (all of them if the tools, build files or CI changed). Run before committing questions or checks. |
| `tools/run-checks <id>...` | Only these questions |
| `tools/check-links` | Open every source link and check its page and anchor (network). Takes ids or `--changed-since` too. |
| `tools/solver-input <id>...` | Gate 3: print what the blind solver may see of a question (no answer, explanation or sources) |
| `tools/recheck-report --checks <file> --links <file> --run-url <url>` | Turn the saved output of run-checks and check-links into the weekly re-check's issue text. `weekly-recheck.yml` runs it. |
| `tools/build-app-data` | Write the `verified` and `reviewed` questions to `app/data/` for the app. `pages.yml` runs it. |
| `npm --prefix app run dev` | The app at `localhost:5173/QuizTime/`, reloading on every edit. Run `tools/build-app-data` first. |
| `npm --prefix app run build`, then `serve` | The app as it's deployed, at `localhost:4173/QuizTime/` |
| `npm --prefix app test` | The app's tests |
| `tools/validate --root calibration` | Any tool on the calibration questions instead of the bank (run from the repo root) |
| `dotnet test --solution QuizTime.slnx` | All tool tests. Database tests skip without Docker. |
| `dotnet test --project tools/QuizBank.Tests --filter-method "*Unknown_node_is_reported"` | One test |
| `dotnet run checks/<id>/check.cs` | One C# check on its own (database checks need `QUIZTIME_PG` set to an empty PostgreSQL 16 database) |

## Hard rules

1. **The repo is public.** No client, project, company or coworker names anywhere: code, questions, commits, PRs, issues. Use neutral names (Shop, Orders, Billing). `private/denylist.txt` enforces this in `tools/validate`, locally and in the pre-commit hook; CI can't see `private/`, and without the file names aren't checked. A linked worktree has no `private/`, so the tool reads the main checkout's.
2. **`private/` never leaves the machine.** Don't commit it, copy from it into tracked files, or quote it in commits, PRs, issues or logs. Oleh's answers and ratings stay private.
3. **Only gates verify.** Only passing gates set `status: verified`; only Oleh's 4–5 rating sets `reviewed`. Never write a `verification` result you didn't observe.
4. **Never weaken a check to get green.** That includes tests, validation rules, check assertions, warnings-as-errors and CI steps. Fix the cause, or stop and ask.
5. **Question ids are never reused**, even after a question is retired.
6. **The blind solver can't look anything up.** It gets no file, search, shell or web tools, and never sees the answer, explanation or sources. It runs on a different model from the writer.
7. **Milestones go in order.** If a milestone's acceptance check fails, stop and ask Oleh before starting the next.
8. **Proof means opened and confirmed.** A search snippet, a video or a book is never proof for a question's answer.

## How to work

1. Read the PLAN.md section for the task, plus [docs/CODE_STYLE.md](docs/CODE_STYLE.md) and [docs/TESTING.md](docs/TESTING.md) for the area you touch.
2. Branch from `main`: `<type>/<topic>`, for example `feat/run-checks`, `fix/option-length-rule`, `batch/2026-11-02`.
3. For tools, write the failing test first: break one thing in a `TestRepo` and assert the exact error.
4. Run `tools/verify` (and `tools/run-checks --changed-since main` if questions or checks changed), then verify the behaviour for real (see "Verifying your change" in TESTING.md).
5. Commit following [the small-commits skill](.claude/skills/small-commits/SKILL.md): at most 15 files per commit, brief messages, no `Co-Authored-By` or other attribution trailer. Agents other than Claude Code: read that file and follow it.
6. Push and open a PR using the template. CI must be green before merge.

A change is done when:

- `tools/verify` passes locally and in CI.
- New behaviour has tests. A new tool gets a wrapper script in `tools/` and is wired into CI in the same PR: into `tools/verify` when it's offline and fast, otherwise into the `checks` job like run-checks and check-links.
- This file, README.md, CODE_STYLE.md or TESTING.md is updated if commands, layout or rules changed.
- The PR says how the change was verified, and what wasn't verified and why.

Never force-push `main`, rewrite published history, or skip hooks with `--no-verify`. Claude Code's project settings deny force-pushes on every branch; when a rewrite is really needed, the user runs the push. The settings only match the start of a command, so they're a guard rail, not a guarantee. Branch protection on `main` is what actually prevents it.

## Gotchas

- `tools/Directory.Build.props` (net10.0, nullable, warnings as errors) and `tools/Directory.Packages.props` apply to everything under `tools/`. Keep file-based apps (checks, calibration checks) out of `tools/`. There they inherit both and fail with `NU1008`, and inside a project folder such as `tools/QuizBank.Tests/` the project also compiles them (`CS9298`).
- Checks run with `dotnet run checks/<id>/check.cs`. They take `#:sdk` and `#:package Name@1.2.3` directives at the top. The first run restores packages and is slow.
- Database checks use PostgreSQL 16 in Docker, never a local server: `tools/run-checks` starts `postgres:16.15` itself, locally and in CI. `QUIZTIME_PG` overrides it, but run-checks refuses a server that isn't 16, and local installs are often newer.
- Many other checks start containers of their own, so they need Docker even when `QUIZTIME_PG` is set. Name the image version that the question is about, such as `redis:8.4-alpine`. There are two kinds:
  - Checks on a server, such as `redis-*` or `rabbitmq-*`, use the Testcontainers library, which picks random ports and removes the containers.
  - Checks on image builds and command-line tools, such as `docker-*`, `git-*` or `jenkins-*`, call `docker` themselves. They build with BuildKit, give each image a name of its own and remove it at the end.
- MongoDB 8 refuses to start on some newer Linux kernels, in Docker Desktop and on the CI runner. The `mongodb-*` checks set `GLIBC_TUNABLES=glibc.pthread.rseq=1` for the container, which gets around that; the comment in each check says why. Copy it into new MongoDB checks.
- SQL Server has an image for amd64 only. On an Arm Mac the `sql-server-*` checks run emulated, so they're slower there than in CI. On a busy machine the emulated server sometimes crashes while it starts, so each check starts another one, up to three in all. Copy `StartAsync` into new SQL Server checks.
- The bank's YAML is read with YAML 1.2 core rules: `yes` and `no` stay strings, but an unquoted `10.0` becomes a number and fails the schema. Quote versions: `dotnet: "10.0"`.
- Merging a question to `main` as `verified` puts it in the coworker-facing app right away. Quarantining it takes it out with the next push to `main`.
- `tools/QuizBank/App/AppData.cs` and `app/src/bank.ts` describe the same JSON. Change them together; `app/src/bank.test.ts` fails when they differ.
- The claude.ai daily run downloads the repo tarball from `codeload.github.com` (`github.io` is blocked there), so question files must be usable straight from the repo, without a build step.
- Package versions live in `tools/Directory.Packages.props` (central package management). Project files reference packages without a version.
