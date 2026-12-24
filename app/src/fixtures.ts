import type { Question, Roadmap } from './bank';

/** A small made-up roadmap for the tests. None of it comes from the bank. */

export function question(id: string, changes: Partial<Question> = {}): Question {
  return {
    id,
    concept: `concept-of-${id}`,
    area: 'C# language features',
    level: 'intermediate',
    type: 'single-choice',
    targets: { dotnet: '10.0' },
    stem: `Stem of ${id}`,
    options: [
      { id: 'a', text: `First option of ${id}` },
      { id: 'b', text: `Second option of ${id}` },
      { id: 'c', text: `Third option of ${id}` },
      { id: 'd', text: `Fourth option of ${id}` },
    ],
    answer: ['b'],
    explanation: { takeaway: `Takeaway of ${id}`, details: `Details of ${id}` },
    sources: [
      { kind: 'proof', title: `Docs for ${id}`, url: `https://docs.example/${id}`, lookFor: `Section on ${id}` },
    ],
    ...changes,
  };
}

export const single = question('shop-001');
export const multi = question('shop-002', { type: 'multi-choice', answer: ['a', 'c'] });
export const ordering = question('shop-003', { type: 'ordering', answer: ['c', 'a', 'd', 'b'] });

export const roadmap: Roadmap = {
  id: 'dotnet-developer',
  title: 'Sample roadmap',
  preview: false,
  nodes: [
    { id: 'store', title: 'Store', questions: [] },
    { id: 'shop', title: 'Shop', parent: 'store', questions: [single, multi, ordering] },
    { id: 'orders', title: 'Orders', parent: 'store', questions: [question('orders-001'), question('orders-002')] },
    { id: 'refunds', title: 'Refunds', parent: 'orders', questions: [] },
    { id: 'billing', title: 'Billing', questions: [] },
  ],
};

/** A random source that isn't: the same sequence in every run. */
export function fixedRandom(seed = 1): () => number {
  let state = seed;
  return () => {
    state = (state * 16807) % 2147483647;
    return state / 2147483647;
  };
}
