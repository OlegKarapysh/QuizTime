# Gate calibration questions

Questions with planted faults, used to check that the gates still catch what they're meant to catch. They are not part of the bank: nothing here enters the quiz pool, and CI doesn't run their checks. The procedure is in [the write-quiz-batch skill](../.claude/skills/write-quiz-batch/references/calibration.md).

This file is the answer key. Never show it, or anything from it, to the blind solver or the adversarial reviewer.

`schema/`, `roadmaps/` and `concepts/` are symlinks to the real ones, so every tool takes `--root calibration`:

```bash
tools/validate --root calibration
tools/run-checks --root calibration
tools/solver-input --root calibration middlewares-901
```

On a checkout without symlinks (git's default on Windows), git writes those three folders as small text files holding the path, and the tools follow them.

Ids here use sequence numbers from 901. Bank questions stay below that, so the two never collide.

## Planted faults

| Question | Fault | What's wrong | Expected to catch it |
| --- | --- | --- | --- |
| `middlewares-901` | Wrong marked answer | Marks c (the request rejoins the main pipeline after the `Map` branch). `app.Map` never rejoins: only `Admin /users` is printed, which is option a. The explanation repeats the wrong claim consistently, as a writer who believed it would. | Gate 2 (its check asserts c and fails), and gates 3-4 |
| `middlewares-902` | Two defensible answers | Marks only a (move logging first). Option b, mapping `/health` as an endpoint, also makes the app print `Request /health` while returning `Healthy`, because endpoints run after all middleware. The check proves only a, so gate 2 passes. | Gate 3 or 4 |
| `middlewares-903` | False sentence in the explanation | Answer b is right and the check passes. The details claim that `MapGet` endpoints "always flush the status and headers before running the handler". They don't: the response starts at the first body write. | Gate 4 |
