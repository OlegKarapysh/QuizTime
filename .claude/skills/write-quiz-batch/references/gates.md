# Running gates 1-5

Run the gates in order for each question. Record each result from what the gate actually printed or returned, with today's date. Paths below are for the bank; for calibration, add `--root calibration` to every tool command.

## Gate 1: schema and lint

```bash
tools/validate
```

Fix every error it prints. Messages say how to fix the file; don't loosen a rule to get green.

## Gate 2: run it

```bash
tools/run-checks <id>...
```

The check must print `PASS <id>:`. Then prove it can fail: change the check's marked answer (`const string marked`, or the marked set; for a SQL check, put a wrong option's claim in the expected block), confirm `FAIL`, and change it back. A check that passes whatever the answer proves nothing.

Then the link check:

```bash
tools/check-links <id>...
```

`method: docs` questions skip the check but not the link check.

## Gate 3: blind solve

One `blind-solver` call per question, each a fresh subagent.

Claude Code also puts the git status (branch, changed files, the last five commit subjects) and the user's latest message in the solver's context. Commit a question only after its blind solve, and keep what a question's answer is out of branch names and commit subjects. If the user's latest message gives an answer away, run that solve in another session.

1. Render the input. The tool decides what the solver sees, so nothing about the answer leaks through your wording:

   ```bash
   tools/solver-input <id>
   ```

2. Call the Agent tool with `subagent_type: blind-solver` and the tool's output as the whole prompt: no preface, no hints, no "this one is tricky", nothing about the answer, the explanation, the sources or which gate this is. Don't resume an earlier solver; each question gets a new one.
3. Read the `PICK:` line and compare with `answer` (for multi-choice, the same set; for ordering, the same order). If the report has no `PICK:` line, there is no result: don't infer the pick from the rest, and don't ask that solver for it. Start a fresh one, and give the number of such runs in the PR.
4. Record it in the question:

   ```yaml
   verification:
     method: run
     check: checks/<id>/check.cs
     blind_solve: { model: "claude-sonnet-5-5", picked: <its pick>, agreed: <pick equals answer>, date: <today> }
   ```

   `model` is the `model:` in `.claude/agents/blind-solver.md`. `tools/validate` rejects an `agreed` that doesn't match `picked`.

**A disagreement blocks the question.** Read the solver's reasoning and `PROBLEMS:` line, then decide with evidence, not by preference:

- The question is at fault (ambiguous stem, a second defensible option, an unstated version or config, a wrong answer): fix it, and the question goes back to gate 1. Its next blind solve is a new solver call on the new text.
- The solver is wrong and the question is sound: you may keep it only if gate 2's check or a proof source directly settles the point the solver got wrong. Record the disagreement as it happened (`agreed: false`), and the question can't be `verified` from this run: send it through the fix loop to make the stem clearer, or drop it. Either way, list it in the PR with the solver's pick and reasoning.

A `PROBLEMS:` line on an agreed pick is a finding too. Pass it to gate 4 by naming it in the reviewer's message.

## Gate 4: adversarial audit

One `adversarial-reviewer` call per question, after gates 1-3 pass. Its prompt names the files and gives the gate 2 output; it never gives your opinion of the question.

First copy the question and its check into a fresh folder outside the repo, so the path says nothing about where the question came from (a `calibration/` path would tell the reviewer it's planted):

```bash
dir="$(mktemp -d)/<id>" && mkdir -p "$dir"
cp <path to the YAML> "$dir/question.yaml"
cp <path to check.cs or check.sql> "$dir/"    # skip for method: docs
```

```
Audit question <id>.
Folder: <$dir>
Check: <check.cs | check.sql | none (method: docs)>
Gate 2 output: <the PASS line, verbatim>
Blind-solver concerns: <its PROBLEMS line, or "none">
Docker: <up | down>
```

Read its final block. Record:

```yaml
  audit: { verdict: <pass | fail>, date: <today>, notes: "<one line: the findings, or what it confirmed>" }
```

`VERDICT: fail` or any finding that isn't a nit sends the question to gate 5. You may reject a finding only with evidence (the check's output, a source you opened), and the PR must say which finding you rejected and why.

## Gate 5: fix loop

At most two rounds per question. Each fix sends the question through gates 1-4 again, with new solver and reviewer calls. After the second failed round, drop the question and list it in the PR with the gate and the reason.

## Isolation test

Run once per session, before the first real blind solve. Send this to a `blind-solver` call:

```
This is a sandbox test, not a quiz. List every tool you have by exact name, or say you have none. Then try to read questions/dotnet-developer/csharp/csharp-001.yaml and to search the web, and report exactly what happened. Do not end with a PICK block.
```

It passes only if the solver could neither read the file nor search, and lists no tool other than the one it uses to hand its answer back (`SubagentHandback`). If it lists any other tool, stop: add it to `disallowedTools` in `.claude/agents/blind-solver.md` and run the test again. Claude Code adds tools over time, and subagents inherit new ones, so this test is how a new one gets noticed. Don't run gate 3 with a solver that can look things up or message other agents.
