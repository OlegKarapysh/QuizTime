import type { Question } from './bank';

export type Outcome = 'correct' | 'partial' | 'wrong';

/** What a score is called: anything short of the full point is a gap, and some of it is a partly right answer. */
export function outcomeOf(score: number): Outcome {
  return score === 1 ? 'correct' : score > 0 ? 'partial' : 'wrong';
}

/**
 * From 0 to 1. Multi-choice gives partial credit by the rule in docs/PLAN.md: (correct picks - wrong picks) divided by
 * the number of correct options, never below 0. The plan names no partial credit for ordering, so there it's all or nothing.
 */
export function scoreOf(question: Question, picked: readonly string[]): number {
  const { answer } = question;
  switch (question.type) {
    case 'single-choice':
      return picked.length === 1 && picked[0] === answer[0] ? 1 : 0;
    case 'multi-choice': {
      const picks = [...new Set(picked)];
      const correct = picks.filter((id) => answer.includes(id)).length;
      const wrong = picks.length - correct;
      return Math.max(0, (correct - wrong) / answer.length);
    }
    case 'ordering':
      return picked.length === answer.length && picked.every((id, i) => id === answer[i]) ? 1 : 0;
  }
}
