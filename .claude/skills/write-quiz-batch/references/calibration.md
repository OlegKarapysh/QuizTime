# Gate calibration

The gates are prompts and code, and both drift. Calibration runs a set of questions with known, planted faults through the gates and checks that each fault is still caught. Run it whenever `SKILL.md`, `references/gates.md`, a prompt in `.claude/agents/`, or the model behind a gate changes, and put the report in the PR.

## The planted questions

They live in `calibration/`, laid out like the bank: `calibration/questions/` and `calibration/checks/`. `calibration/schema`, `calibration/roadmaps` and `calibration/concepts` are symlinks to the real ones, so `--root calibration` makes it a bank of its own for every tool, and the planted questions never enter the pool. `tools/verify` runs gate 1 on it, so they stay valid as the schemas change.

`calibration/README.md` is the answer key: which fault each question carries and the gate expected to catch it. Don't show it, or anything from it, to a subagent.

## Procedure

Run every gate on every planted question, even after an earlier gate has caught its fault: the point is to measure each gate, not to fix the questions. Use exactly the prompts and steps of [gates.md](gates.md). Nothing in a subagent's prompt may say the question is a calibration question or hint at its fault.

Before you start, make sure the subagents run the version you're calibrating: a running session can keep using the old prompt for a while after its file changes. Ask a fresh one to quote a sentence you changed, and if it can't, restart the session.

1. Gate 1: `tools/validate --root calibration`. Every planted question must pass. Their faults are semantic; if gate 1 catches one, the question is planted badly, so fix the question.
2. Gate 2: `tools/run-checks --root calibration`, and `tools/check-links --root calibration`.
3. Gate 3: `tools/solver-input --root calibration <id>`, one fresh `blind-solver` per question.
4. Gate 4: one fresh `adversarial-reviewer` per question, from a temp copy of its files as in gates.md.
5. Don't record results in the planted questions' `verification` blocks. They stay as planted.

## Report

One row per planted question, plus the overall result:

| Question | Planted fault | Gate 1 | Gate 2 | Gate 3 | Gate 4 | Caught by |
| --- | --- | --- | --- | --- | --- | --- |
| `<id>` | `<fault>` | pass | FAIL: `<line>` | picked `<x>`, marked `<y>` | fail: `[<category>] <finding>` | gate N |

- A gate catches a fault when it fails the question for that fault: gate 2 prints `FAIL`, gate 3 picks another answer or names the fault under `PROBLEMS`, gate 4 returns `fail` with a finding about it. A gate that fails the question for an unrelated reason didn't catch the fault; say so.
- "Caught by" names the first gate that caught it, in gate order.
- Calibration passes only when every planted fault is caught. If one isn't, stop: the change that triggered calibration made a gate weaker. Report it to Oleh with the gate's full output; don't edit the planted question to make it easier.
