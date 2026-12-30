// @vitest-environment jsdom
import { readFileSync } from 'node:fs';
import { expect, it } from 'vitest';
import type { Question, Roadmap } from './bank';
import { multi, single } from './fixtures';
import { highlight } from './highlight';
import { scoreOf } from './scoring';
import { answerReview, questionText, sourceList } from './views/parts';

/** The questions the app is built with. tools/verify writes them first. */
function realBank(): Roadmap {
  try {
    return JSON.parse(readFileSync('data/dotnet-developer.json', 'utf8'));
  } catch (error) {
    throw new Error('Run tools/build-app-data first: this test reads the real bank.', { cause: error });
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

  expect(roadmap).toEqual({ id: 'dotnet-developer', title: expect.any(String) });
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

it('colours the code of every real question without changing a character', () => {
  for (const { id, code } of realBank().nodes.flatMap((node) => node.questions)) {
    if (!code) continue;
    const box = document.createElement('div');
    box.append(...highlight(code.lang, code.text));
    expect(box.textContent, id).toBe(code.text);
    // The other languages the schema allows stay plain.
    if (['csharp', 'sql'].includes(code.lang)) expect(box.querySelectorAll('span').length, id).toBeGreaterThan(0);
  }
});

it('labels a question with the versions and tools it is about', () => {
  const labels = (targets: Question['targets']) => {
    const box = document.createElement('div');
    box.append(...questionText({ ...single, targets }));
    return [...box.querySelectorAll('.labels span')].slice(2).map((label) => label.textContent);
  };

  expect(labels({ postgres: '16', dotnet: '10.0', tools: [{ name: 'xUnit', version: '3.2' }] })).toEqual([
    '.NET 10.0',
    'PostgreSQL 16',
    'xUnit 3.2',
  ]);
  expect(labels({ tools: [{ name: 'Amazon S3' }] })).toEqual(['Amazon S3']);
});

it('puts the sources that state the answer first', () => {
  const [proof] = multi.sources;
  if (!proof) throw new Error('The fixture has a source.');
  const list = sourceList({ ...multi, sources: [{ ...proof, kind: 'further', title: 'Blog' }, proof] });

  expect([...list.querySelectorAll('a')].map((a) => a.textContent)).toEqual(['Docs for shop-002', 'Blog']);
});
