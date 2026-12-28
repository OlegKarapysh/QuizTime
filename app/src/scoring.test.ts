import { describe, expect, it } from 'vitest';
import { question } from './fixtures';
import { outcomeOf, scoreOf } from './scoring';

describe('scoreOf', () => {
  it('gives a single-choice question 1 for the marked answer and 0 for any other', () => {
    const single = question('shop-001', { answer: ['b'] });

    expect(scoreOf(single, ['b'])).toBe(1);
    expect(scoreOf(single, ['a'])).toBe(0);
    expect(scoreOf(single, [])).toBe(0);
  });

  // (correct picks - wrong picks) / number of correct options, never below 0: docs/PLAN.md, "Decisions locked in".
  it.each([
    { picked: ['a', 'c'], score: 1 },
    { picked: ['c', 'a'], score: 1 },
    { picked: ['a'], score: 0.5 },
    { picked: ['a', 'c', 'd'], score: 0.5 },
    { picked: ['a', 'b'], score: 0 },
    { picked: ['b', 'd'], score: 0 },
    { picked: ['a', 'b', 'c', 'd'], score: 0 },
    { picked: [], score: 0 },
  ])('scores multi-choice picks $picked of a, c as $score', ({ picked, score }) => {
    expect(scoreOf(question('shop-002', { type: 'multi-choice', answer: ['a', 'c'] }), picked)).toBe(score);
  });

  it('counts a pick once, even if it was stored twice', () => {
    expect(scoreOf(question('shop-002', { type: 'multi-choice', answer: ['a', 'c'] }), ['a', 'a'])).toBe(0.5);
  });

  it('gives an ordering question 1 only for the whole order', () => {
    const ordering = question('shop-003', { type: 'ordering', answer: ['c', 'a', 'd', 'b'] });

    expect(scoreOf(ordering, ['c', 'a', 'd', 'b'])).toBe(1);
    expect(scoreOf(ordering, ['a', 'c', 'd', 'b'])).toBe(0);
    expect(scoreOf(ordering, ['c', 'a', 'd'])).toBe(0);
  });
});

describe('outcomeOf', () => {
  it.each([
    [1, 'correct'],
    [2 / 3, 'partial'],
    [0, 'wrong'],
  ])('calls %d %s', (score, outcome) => {
    expect(outcomeOf(score)).toBe(outcome);
  });
});
