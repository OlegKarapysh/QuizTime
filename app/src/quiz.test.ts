import { describe, expect, it } from 'vitest';
import type { Question } from './bank';
import { fixedRandom, question } from './fixtures';
import { pickQuestions, quizSize, startOrder } from './quiz';

const questions = (count: number, changes: Partial<Question> = {}) =>
  Array.from({ length: count }, (_, i) => question(`shop-${String(i + 1).padStart(3, '0')}`, changes));

describe('quizSize', () => {
  it.each([
    { available: 0, size: 0 },
    { available: 2, size: 0 },
    { available: 3, size: 3 },
    { available: 8, size: 8 },
    { available: 15, size: 15 },
    { available: 16, size: 15 },
  ])('makes a quiz of $size from $available questions', ({ available, size }) => {
    expect(quizSize(questions(available))).toBe(size);
  });
});

describe('pickQuestions', () => {
  it('picks nothing for a node that is coming soon', () => {
    expect(pickQuestions(questions(2), fixedRandom())).toEqual([]);
  });

  it('asks each question once', () => {
    const picked = pickQuestions(questions(20), fixedRandom());

    expect(picked).toHaveLength(15);
    expect(new Set(picked.map((q) => q.id)).size).toBe(15);
  });

  it('covers every concept before asking a second question on one', () => {
    const many = questions(20, { concept: 'asked-often' });
    const rare = [question('shop-101', { concept: 'rare-1' }), question('shop-102', { concept: 'rare-2' })];

    const picked = pickQuestions([...many, ...rare], fixedRandom());

    expect(new Set(picked.slice(0, 3).map((q) => q.concept))).toEqual(new Set(['asked-often', 'rare-1', 'rare-2']));
  });

  it('never asks two questions on one concept in a row while another concept has one left', () => {
    const bank = [
      question('shop-001', { concept: 'big' }),
      question('shop-002', { concept: 'big' }),
      question('shop-003', { concept: 'small-1' }),
      question('shop-004', { concept: 'small-2' }),
    ];
    const random = fixedRandom();

    for (let attempt = 0; attempt < 200; attempt++) {
      const concepts = pickQuestions(bank, random).map((q) => q.concept);
      expect(concepts.filter((concept, i) => concept === concepts[i + 1])).toEqual([]);
    }
  });

  it('changes the order between attempts and leaves the bank alone', () => {
    const bank = questions(8);
    const before = bank.map((q) => q.id);
    const random = fixedRandom();

    const first = pickQuestions(bank, random).map((q) => q.id);
    const second = pickQuestions(bank, random).map((q) => q.id);

    expect(first).not.toEqual(second);
    expect(bank.map((q) => q.id)).toEqual(before);
  });
});

describe('startOrder', () => {
  const ordering = question('shop-003', { type: 'ordering', answer: ['a', 'b', 'c', 'd'] });

  it('holds every option', () => {
    expect(startOrder(ordering, fixedRandom()).sort()).toEqual(['a', 'b', 'c', 'd']);
  });

  it('never starts on the answer', () => {
    // Always 0.99 makes the shuffle keep the order it was given, which here is the answer.
    expect(startOrder(ordering, () => 0.99)).not.toEqual(ordering.answer);

    const random = fixedRandom();
    for (let i = 0; i < 200; i++) expect(startOrder(ordering, random)).not.toEqual(ordering.answer);
  });
});
