// @vitest-environment jsdom
import { beforeEach, describe, expect, it } from 'vitest';
import { multi, ordering, question, single } from './fixtures';
import { ResultStore, type StoredResult, summarize } from './results';

const result: StoredResult = {
  finishedAt: '2026-12-25T10:00:00.000Z',
  answers: [
    { id: 'shop-001', picked: ['a'] },
    { id: 'shop-002', picked: ['a'] },
    { id: 'shop-003', picked: ['c', 'a', 'd', 'b'] },
  ],
};
const key = 'quiztime:v1:dotnet-developer:shop';

beforeEach(() => localStorage.clear());

describe('ResultStore', () => {
  it('reads back a result after a reload', () => {
    expect(new ResultStore('dotnet-developer', () => localStorage).save('shop', result)).toBe(true);

    expect(new ResultStore('dotnet-developer', () => localStorage).get('shop')).toEqual(result);
  });

  it('keeps nodes apart, under keys that say whose they are', () => {
    const store = new ResultStore('dotnet-developer', () => localStorage);
    store.save('shop', result);

    expect(store.get('orders')).toBeUndefined();
    expect(Object.keys(localStorage)).toEqual([key]);
  });

  it('replaces the result when a quiz is taken again', () => {
    const store = new ResultStore('dotnet-developer', () => localStorage);
    store.save('shop', result);
    const second = { finishedAt: '2026-12-26T10:00:00.000Z', answers: [{ id: 'shop-001', picked: ['b'] }] };
    store.save('shop', second);

    expect(store.get('shop')).toEqual(second);
  });

  // Other sites on the same github.io host share this storage, and older versions of the app may have written to it.
  it.each([
    'not json',
    'null',
    '[]',
    '{}',
    '{"finishedAt":1,"answers":[]}',
    '{"finishedAt":"yesterday","answers":[]}',
    '{"finishedAt":"2026-12-25T10:00:00.000Z","answers":[{"id":"shop-001"}]}',
    '{"finishedAt":"2026-12-25T10:00:00.000Z","answers":[{"id":"shop-001","picked":[1]}]}',
    '{"finishedAt":"2026-12-25T10:00:00.000Z","answers":[null]}',
  ])('ignores a stored value it cannot read: %s', (value) => {
    localStorage.setItem(key, value);

    expect(new ResultStore('dotnet-developer', () => localStorage).get('shop')).toBeUndefined();
  });

  it('keeps results for the visit when the browser blocks storage', () => {
    const store = new ResultStore('dotnet-developer', () => {
      throw new DOMException('Denied', 'SecurityError');
    });

    expect(store.get('shop')).toBeUndefined();
    expect(store.save('shop', result)).toBe(false);
    expect(store.get('shop')).toEqual(result);
  });

  it('shows the new result, not the stored one, when storage is full', () => {
    localStorage.setItem(key, JSON.stringify({ ...result, answers: [] }));
    const full = {
      getItem: (name: string) => localStorage.getItem(name),
      setItem: () => {
        throw new DOMException('Full', 'QuotaExceededError');
      },
    };
    const store = new ResultStore('dotnet-developer', () => full);

    expect(store.save('shop', result)).toBe(false);
    expect(store.get('shop')).toEqual(result);
  });
});

describe('summarize', () => {
  it('adds up the scores and lists misses and partly right answers as gaps', () => {
    const summary = summarize(result, [single, multi, ordering]);

    expect(summary).toMatchObject({ score: 1.5, total: 3, removed: 0 });
    expect(summary?.answers.map((answer) => answer.score)).toEqual([0, 0.5, 1]);
    expect(summary?.gaps.map((gap) => [gap.question.id, gap.picked, gap.score])).toEqual([
      ['shop-001', ['a'], 0],
      ['shop-002', ['a'], 0.5],
    ]);
  });

  it('leaves out questions that are no longer in the bank', () => {
    expect(summarize(result, [multi, ordering])).toMatchObject({ score: 1.5, total: 2, removed: 1 });
  });

  it('follows the bank when a marked answer was corrected', () => {
    const corrected = question('shop-001', { answer: ['a'] });

    expect(summarize(result, [corrected, multi, ordering])).toMatchObject({ score: 2.5, total: 3 });
  });

  it('is nothing when none of the questions are left', () => {
    expect(summarize(result, [])).toBeUndefined();
  });
});
