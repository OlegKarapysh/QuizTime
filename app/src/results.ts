import type { Question } from './bank';
import { scoreOf } from './scoring';

/** What is stored of a finished quiz: only the picks. Scores come from the bank, so a corrected question counts right. */
export interface StoredResult {
  finishedAt: string;
  answers: StoredAnswer[];
}

export interface StoredAnswer {
  id: string;
  picked: string[];
}

export interface ScoredAnswer {
  question: Question;
  picked: string[];
  score: number;
}

export interface Summary {
  finishedAt: Date;
  score: number;
  total: number;
  /** In the order they were given. */
  answers: ScoredAnswer[];
  /** Every answer that didn't earn the full point, in the same order. */
  gaps: ScoredAnswer[];
  /** How many answered questions have left the bank since; they no longer count. */
  removed: number;
}

/** Scores a stored result against the bank as it is now. Undefined when none of its questions are left. */
export function summarize(result: StoredResult, questions: readonly Question[]): Summary | undefined {
  const byId = new Map(questions.map((question) => [question.id, question]));
  const answers = result.answers.flatMap(({ id, picked }) => {
    const question = byId.get(id);
    return question ? [{ question, picked, score: scoreOf(question, picked) }] : [];
  });
  if (answers.length === 0) return undefined;

  return {
    finishedAt: new Date(result.finishedAt),
    score: answers.reduce((sum, answer) => sum + answer.score, 0),
    total: answers.length,
    answers,
    gaps: answers.filter((answer) => answer.score < 1),
    removed: result.answers.length - answers.length,
  };
}

/** The latest result per node, in localStorage and nowhere else. */
export class ResultStore {
  // Results the browser refused to store. They last until the page is closed.
  readonly #unsaved = new Map<string, StoredResult>();
  readonly #prefix: string;
  readonly #storage: () => Pick<Storage, 'getItem' | 'setItem'>;

  /** @param storage A function, because a browser that blocks storage throws on reading `window.localStorage` itself. */
  constructor(roadmapId: string, storage: () => Pick<Storage, 'getItem' | 'setItem'>) {
    // The github.io origin is shared with other sites, so the keys say whose they are.
    this.#prefix = `quiztime:v1:${roadmapId}:`;
    this.#storage = storage;
  }

  get(nodeId: string): StoredResult | undefined {
    const unsaved = this.#unsaved.get(nodeId);
    if (unsaved) return unsaved;
    try {
      const value: unknown = JSON.parse(this.#storage().getItem(this.#prefix + nodeId) ?? 'null');
      return isStoredResult(value) ? value : undefined;
    } catch {
      return undefined;
    }
  }

  /** Returns false when the browser didn't store the result, so the page can say that it won't last. */
  save(nodeId: string, result: StoredResult): boolean {
    try {
      this.#storage().setItem(this.#prefix + nodeId, JSON.stringify(result));
      this.#unsaved.delete(nodeId);
      return true;
    } catch {
      this.#unsaved.set(nodeId, result);
      return false;
    }
  }
}

function isStoredResult(value: unknown): value is StoredResult {
  return (
    isRecord(value) &&
    typeof value.finishedAt === 'string' &&
    !Number.isNaN(Date.parse(value.finishedAt)) &&
    Array.isArray(value.answers) &&
    value.answers.every(isStoredAnswer)
  );
}

function isStoredAnswer(value: unknown): value is StoredAnswer {
  return (
    isRecord(value) &&
    typeof value.id === 'string' &&
    Array.isArray(value.picked) &&
    value.picked.every((id) => typeof id === 'string')
  );
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}
