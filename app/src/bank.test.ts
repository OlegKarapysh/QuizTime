// @vitest-environment jsdom
import { readFileSync } from 'node:fs';
import { expect, it } from 'vitest';
import { checkPool } from '../vite.config';
import type { Question, Roadmap } from './bank';
import { multi, single } from './fixtures';
import { scoreOf } from './scoring';
import { answerReview, questionText, sourceList } from './views/parts';

/** The real bank with its verified questions. tools/verify writes it; the deployed app never uses it. */
function realBank(): Roadmap {
  try {
    return JSON.parse(readFileSync('data/preview/dotnet-developer.json', 'utf8'));
  } catch (error) {
    throw new Error('Run tools/build-app-data --preview first: this test reads the real bank.', { cause: error });
  }
}

it('declares the shape tools/build-app-data writes', () => {
  const { nodes, ...roadmap } = realBank();
  const questions = nodes.flatMap((node) => node.questions);
  // The optional code is checked apart, so that a missing field can't hide behind it.
  const keys = (question: Question) =>
    Object.keys(question)
      .filter((key) => key !== 'code')
      .sort();

  expect(roadmap).toEqual({ id: 'dotnet-developer', title: expect.any(String), preview: true });
  expect(questions.length).toBeGreaterThan(0);
  for (const question of questions) {
    expect(keys(question)).toEqual(keys(single));
    expect(question.explanation).toEqual({ takeaway: expect.any(String), details: expect.any(String) });
    for (const source of question.sources)
      expect(Object.keys(source).sort()).toEqual(['kind', 'lookFor', 'title', 'url']);
    if (question.code) expect(question.code).toEqual({ lang: expect.any(String), text: expect.any(String) });
  }
});

it('shows and scores every real question', () => {
  for (const question of realBank().nodes.flatMap((node) => node.questions)) {
    expect(scoreOf(question, question.answer), question.id).toBe(1);

    const box = document.createElement('div');
    box.append(...questionText(question), answerReview(question, question.answer), sourceList(question));
    expect(box.querySelectorAll('[data-state=correct]'), question.id).toHaveLength(question.answer.length);
    expect(box.querySelectorAll('.sources a'), question.id).toHaveLength(question.sources.length);
    // Every backtick has a partner, so none is left in the prose. Code blocks may hold their own.
    box.querySelector('pre')?.remove();
    expect(box.textContent, question.id).not.toContain('`');
  }
});

it('never builds the deployed app from a preview', () => {
  const json = (preview: unknown) => JSON.stringify({ id: 'dotnet-developer', preview, nodes: [] });

  expect(() => checkPool(json(false), false)).not.toThrow();
  expect(() => checkPool(json(true), true)).not.toThrow();
  expect(() => checkPool(json(true), false)).toThrow('Expected questions with "preview": false, but got true.');
  expect(() => checkPool(json(undefined), false)).toThrow('but got undefined');
});

it('puts the sources that state the answer first', () => {
  const [proof] = multi.sources;
  if (!proof) throw new Error('The fixture has a source.');
  const list = sourceList({ ...multi, sources: [{ ...proof, kind: 'further', title: 'Blog' }, proof] });

  expect([...list.querySelectorAll('a')].map((a) => a.textContent)).toEqual(['Docs for shop-002', 'Blog']);
});
