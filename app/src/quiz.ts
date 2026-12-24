import type { Question } from './bank';

const MIN_QUESTIONS = 3;
const MAX_QUESTIONS = 15;

/** Returns a number from 0 up to, but not including, 1, like Math.random. */
export type Random = () => number;

/**
 * How many questions a node's quiz asks; 0 means the node is coming soon. A node's depth is how much the bank covers
 * of it, so the quiz grows with its questions, from 3 up to 15.
 */
export function quizSize(questions: readonly Question[]): number {
  return questions.length < MIN_QUESTIONS ? 0 : Math.min(questions.length, MAX_QUESTIONS);
}

/**
 * The questions for one attempt, in the order to ask them. It takes one question per concept, then a second one per
 * concept, and so on, so that a short quiz still covers the node and questions on one concept aren't asked in a row.
 */
export function pickQuestions(questions: readonly Question[], random: Random): Question[] {
  const byConcept = [...Map.groupBy(shuffle(questions, random), (question) => question.concept).values()];
  // Every round starts with the concept that has the most questions. In any other order a round could end with the
  // concept that the next one starts with.
  byConcept.sort((a, b) => b.length - a.length);
  const rounds: Question[] = [];
  for (let round = 0; rounds.length < questions.length; round++) {
    for (const group of byConcept) rounds.push(...group.slice(round, round + 1));
  }
  return rounds.slice(0, quizSize(questions));
}

/** The order an ordering question starts in: shuffled, and never the answer. */
export function startOrder(question: Question, random: Random): string[] {
  const order = shuffle(
    question.options.map((option) => option.id),
    random,
  );
  const isAnswer = order.every((id, i) => id === question.answer[i]);
  return isAnswer ? [...order.slice(1), ...order.slice(0, 1)] : order;
}

function shuffle<T>(items: readonly T[], random: Random): T[] {
  const left = [...items];
  const shuffled: T[] = [];
  while (left.length > 0) shuffled.unshift(...left.splice(Math.floor(random() * left.length), 1));
  return shuffled;
}
