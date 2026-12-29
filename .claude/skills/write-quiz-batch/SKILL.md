---
name: write-quiz-batch
description: Write and verify the weekly batch of quiz questions for the .NET question bank, ending in one PR of questions that passed all five gates. Also runs gate calibration. Use when asked to write questions, run the weekly batch, add questions for a roadmap node, gate or re-gate existing questions, run the blind solver or adversarial reviewer on a question, or calibrate the gates after a change to this skill, a subagent prompt or a gate's model.
---

# Write a quiz batch

One run of this skill ends in one PR of questions that passed all five gates, about 50 at first. Nothing in it is verified because you wrote it carefully: it's verified because a gate you ran says so, and you record only what the gate printed or returned.

Read these first, every run. They are the rules; this file is the procedure.

- `docs/PLAN.md`: "Question and concept schema", "Question writing rules", "Sources", "Verification pipeline", "Weekly batch workflow", "Bootstrap: first batch targets".
- `docs/CODE_STYLE.md`: "Checks", "SQL checks", "YAML".
- `docs/TESTING.md`: "Verifying questions".
- `checks/middlewares-001/check.cs` (ASP.NET Core on Kestrel), `checks/csharp-001/check.cs` (console output) and `checks/postgresql-001/check.sql` as reference checks.

## Before you start

1. **You are the writer.** Gate 3 must run on a different model. The `blind-solver` subagent's `model:` is `claude-sonnet-5-5`; if you are a Sonnet model, stop and ask Oleh which model to use.
2. **Check the subagents load.** Run the isolation test in [references/gates.md](references/gates.md#isolation-test) once per session. If the `blind-solver` agent type isn't found, the session started before the file existed: ask Oleh to restart the session. Never stand in for it with another agent type or with your own answer.
3. **Branch** from `main`: `batch/<YYYY-MM-DD>` (the Monday of the batch week), or `feat/...` for tool work.
4. **Docker** must be running for `sql` questions and database checks (`docker info`). If it isn't, ask Oleh to start it; don't skip gate 2.

## The batch

### 1. Load the export

Use the newest `private/export-YYYY-MM-DD.json` (format: PLAN.md "Weekly export format"). If there is none, use the bootstrap targets in PLAN.md. Never copy anything from `private/` into a tracked file, commit, PR or log: summarize it as counts and concept ids only.

### 2. Apply ratings

- Quality 4-5 on a `verified` question: set `status: reviewed`.
- Quality 1-2: set `status: quarantined` with `quarantine: { reason, date }`. The reason is the rating reason in your own words (`wrong-answer`, `more-than-one-defensible`, ...), never Oleh's comment text. Then fix it (it goes through all gates again) or set `status: retired`.
- Value ratings never go into the repo. They only steer step 3.

### 3. Plan the batch

Follow PLAN.md "Weekly batch workflow" step 3: 35 new slots (21 weak spots, 14 roadmap gaps), one unseen question per concept falling due in the next 7 days, about 20% spare. Write the plan as a table (area, node, concept, level, type, asks, why) before writing any question, and show it to Oleh if he's present. `asks` is `predict` (what happens, what does it print), `diagnose` (what's the cause) or `fix` (which change solves it).

- Choose new concepts by following [references/topics.md](references/topics.md): interview question lists show which topics matter, but never supply wording or proof.
- At least 40% of the batch is `diagnose` or `fix`. Count it in the plan, before writing.
- New concepts go in `concepts/dotnet.yaml`: one idea, testable from at least three angles. Check the registry first; reuse beats a near-duplicate.
- A review question tests the same concept from a new angle. Never a reworded copy of a question Oleh has seen.
- Question ids: the next free `<node-id>-<3-digit seq>` in that node's folder. Ids are never reused, so look at retired questions and git history too (`git log --all --format= --name-only -- 'questions/**/<node-id>-*'`).

### 4. Write

For each question, in this order:

1. Find the behavior and prove it to yourself in a scratch file-based app (in your scratchpad, not the repo) before writing options. Write the stem only after you've seen the real output.
2. Write the question YAML under the writing rules. Wrong options come from real misconceptions; when the export has Oleh's past wrong picks, reword them so the old text isn't recognizable.
3. Write the check (`run` or `sql`) unless there is no runnable behavior (`docs`). The check reproduces the question's code unchanged between the snippet markers and decides which options match what it observed; it fails unless exactly the marked answer matches. A control (a second request, a second environment) is worth adding when it proves why the answer holds.
4. Open every source and confirm the section states the claim. Fill `look_for` with what the section says, in your words, and `checked` with today's date. A search snippet, a summary from another agent you didn't verify, a video or a book is never proof. Prefer anchors the page itself links to.

Don't fill `verification.blind_solve` or `verification.audit` yourself. The gates do.

### 5. Run gates 1-5

Follow [references/gates.md](references/gates.md) exactly, question by question, in order. A question that fails a gate doesn't go to the next one until it's fixed, and a fix sends it back through every gate from gate 1. At most two fix rounds; after that, drop it (delete its files, keep its id unused) and list it in the PR.

When every question passes: set `status: verified` only on questions whose `blind_solve.agreed` is true and `audit.verdict` is `pass`, both recorded from this run. `tools/validate` enforces that pairing.

### 6. Open the PR

Commit with the small-commits skill (a few questions with their checks per commit, at most 15 files). Then run, on the branch:

```bash
tools/verify
tools/run-checks --changed-since main
tools/check-links --changed-since main
```

The PR description, using the repo template, must have:

- Counts by area, node, level, type and what the questions ask, and the number of `docs`-method questions (listed by id: gate 4 is their only real proof).
- Every blind-solve disagreement: id, solver pick, marked answer, and how it was resolved (question fixed, or the solver was wrong and why, with the evidence).
- Every gate 4 fail and what changed.
- Dropped questions with the gate and reason.
- What wasn't verified and why.
- No content from `private/`, no names from the denylist.

## Calibration

Run calibration whenever this file, `references/gates.md`, a subagent prompt in `.claude/agents/`, or the model behind a gate changes, and put the report in the PR. Procedure: [references/calibration.md](references/calibration.md).
