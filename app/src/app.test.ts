// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { startApp } from './app';
import type { Question, Roadmap } from './bank';
import { fixedRandom, multi, ordering, question, roadmap, single } from './fixtures';
import { ResultStore } from './results';

let stop = () => {};

/** Opens the page as a browser would: a new document at this address, with whatever localStorage already holds. */
function open(hash: string, data: Roadmap = roadmap, storage: () => Storage = () => localStorage) {
  stop();
  document.body.innerHTML = '<div id="app"></div>';
  history.replaceState(null, '', `/QuizTime/${hash}`);
  stop = startApp({
    roadmap: data,
    root: element('#app'),
    store: new ResultStore(data.id, storage),
    random: fixedRandom(),
  });
}

/** Follows a link the way a click does. jsdom fires hashchange in a later task, so the tests send it themselves. */
function follow(link: HTMLAnchorElement) {
  history.pushState(null, '', link.href);
  dispatchEvent(new HashChangeEvent('hashchange'));
}

function element<T extends HTMLElement = HTMLElement>(selector: string, within: ParentNode = document): T {
  const found = within.querySelector<T>(selector);
  if (!found) throw new Error(`No ${selector} in: ${document.body.textContent}`);
  return found;
}

function byText<T extends HTMLElement = HTMLElement>(selector: string, text: string): T {
  const found = [...document.querySelectorAll<T>(selector)].find((e) => e.textContent.includes(text));
  if (!found) throw new Error(`No ${selector} with "${text}" in: ${document.body.textContent}`);
  return found;
}

const click = (text: string) => byText<HTMLButtonElement>('button', text).click();
const pick = (text: string) => element<HTMLInputElement>('input', byText('label', text)).click();
const pageText = () => element('main').textContent;

/** The question on screen, found by its stem. */
const current = (questions = [single, multi, ordering]) => {
  const shown = questions.find((q) => pageText().includes(q.stem));
  if (!shown) throw new Error(`No known question in: ${pageText()}`);
  return shown;
};

/** Moves options up until the order on screen is the answer. */
function putInOrder(answer: string[]) {
  answer.forEach((id, target) => {
    const text = ordering.options.find((option) => option.id === id)?.text ?? '';
    const position = () =>
      [...document.querySelectorAll('.ordering li')].findIndex((li) => li.textContent.includes(text));
    while (position() > target) element<HTMLButtonElement>(`button[aria-label="Move up: ${text}"]`).click();
  });
}

/** Fills in the right answer of the question on screen. */
function answerRight() {
  const shown = current();
  if (shown === ordering) putInOrder(ordering.answer);
  else for (const id of shown.answer) pick(shown.options.find((option) => option.id === id)?.text ?? '');
}

/** Answers the Shop quiz: the single-choice question wrong, the multi-choice one half right, the ordering one right. */
function answerQuiz() {
  click('Start quiz');
  for (let i = 0; i < 3; i++) {
    const shown = current();
    if (shown === single) pick('First option of shop-001');
    if (shown === multi) pick('First option of shop-002');
    if (shown === ordering) putInOrder(ordering.answer);
    click('Check answer');
    if (i < 2) click('Next question');
  }
}

/** Starts a quiz that asks this question first: a quiz needs three, and all of them are copies of it. */
function openQuizOf(shown: Question) {
  const questions = [shown, { ...shown, id: `${shown.id}-copy` }, { ...shown, id: `${shown.id}-copy-2` }];
  open('#/dotnet-developer/shop', { ...roadmap, nodes: [{ id: 'shop', title: 'Shop', questions }] });
  click('Start quiz');
}

/** Takes the quiz without a miss. */
function takeRightQuiz() {
  click('Start quiz');
  for (let i = 0; i < 3; i++) {
    answerRight();
    click('Check answer');
    click(i < 2 ? 'Next question' : 'See your result');
  }
}

function takeQuiz() {
  answerQuiz();
  click('See your result');
}

beforeEach(() => {
  localStorage.clear();
  // jsdom has no layout, so nothing to scroll.
  vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  stop();
  stop = () => {};
  vi.restoreAllMocks();
});

describe('roadmap', () => {
  it('links every node, nested under its parent', () => {
    open('');

    const links = [...document.querySelectorAll<HTMLAnchorElement>('main a')].map((a) => a.getAttribute('href'));
    expect(links).toEqual(roadmap.nodes.map((node) => `#/dotnet-developer/${node.id}`));
    const orders = byText('main a', 'Orders').parentElement ?? document;
    expect(element(':scope > ul a', orders).getAttribute('href')).toBe('#/dotnet-developer/refunds');
  });

  it('says which quizzes are open and which are coming soon', () => {
    open('');

    expect(byText('main a', 'Shop').textContent).toContain('3 questions');
    // Two questions are one too few.
    expect(byText('main a', 'Orders').textContent).toContain('Coming soon');
    expect(byText('main a', 'Billing').textContent).toContain('Coming soon');
    expect(pageText()).toContain('1 of 5 quizzes is open');
  });

  it('does not speak of other quizzes when all of them are open', () => {
    const questions = [single, multi, ordering];
    open('', { ...roadmap, nodes: roadmap.nodes.map((node) => ({ ...node, questions })) });

    expect(element('.count').textContent).toBe('All 5 quizzes are open.');
  });

  it('says so when no quiz is open yet', () => {
    open('', { ...roadmap, nodes: roadmap.nodes.map((node) => ({ ...node, questions: [] })) });

    expect(pageText()).toContain('No quiz is open yet');
    expect(document.querySelectorAll('main a')).toHaveLength(5);
  });
});

describe('progress on the roadmap', () => {
  const states = (selector: string) =>
    [...element(selector).querySelectorAll('i')].map((segment) => segment.getAttribute('data-state'));

  it('shows how many questions wait in an open quiz', () => {
    open('');

    expect(element('.tally').textContent).toBe('1 not started');
    expect(states('.overview .run')).toEqual([null]);
    expect(states('a[href$="/shop"] .run')).toEqual([null, null, null]);
    expect(element('a[href$="/shop"] .status').textContent).toBe('3');
    expect(byText('main a', 'Store').textContent).toContain('0 of 1 clear');
  });

  it('shows each answer of the last quiz, in the order they were given', () => {
    open('#/dotnet-developer/shop');
    takeQuiz();
    const given = states('.run-result');
    open('');

    expect([...given].sort()).toEqual(['correct', 'partial', 'wrong']);
    expect(states('a[href$="/shop"] .run')).toEqual(given);
    expect(element('a[href$="/shop"] .status').textContent).toBe('1.5/3');
    expect(element('.tally').textContent).toBe('1 with gaps');
    expect(states('.overview .run')).toEqual(['gaps']);
  });

  it('counts the clear quizzes of a section at any depth', () => {
    const questions = [single, multi, ordering];
    const nodes = roadmap.nodes.map((node) => (node.id === 'refunds' ? { ...node, questions } : node));
    open('#/dotnet-developer/refunds', { ...roadmap, nodes });
    takeRightQuiz();
    open('', { ...roadmap, nodes });

    expect(byText('main a', 'Store').textContent).toContain('1 of 2 clear');
    expect(element('.tally').textContent).toBe('1 clear, 1 not started');
    // A section with nothing to take stays coming soon.
    expect(byText('main a', 'Billing').textContent).toContain('Coming soon');
  });

  it('counts only open quizzes, also when a closed one still has a result', () => {
    open('#/dotnet-developer/shop');
    takeRightQuiz();
    const questions = [question('billing-001'), question('billing-002'), question('billing-003')];
    const nodes = roadmap.nodes.map((node) =>
      node.id === 'shop' ? { ...node, questions: [single] } : node.id === 'billing' ? { ...node, questions } : node,
    );
    open('', { ...roadmap, nodes });

    expect(element('.count').textContent).toContain('1 of 5 quizzes is open');
    expect(element('.tally').textContent).toBe('1 not started');
    expect(states('.overview .run')).toEqual([null]);
    // The quiz keeps its own result, but its section has nothing open to count.
    expect(byText('main a', 'Shop').textContent).toContain('1 of 1, no gaps');
    expect(byText('main a', 'Store').textContent).toContain('Coming soon');
  });

  it('joins the bar once every quiz is clear', () => {
    open('#/dotnet-developer/shop');
    expect(document.querySelector('[data-clean]')).toBeNull();
    takeRightQuiz();
    open('');

    expect(element('.overview .run').getAttribute('data-clean')).toBe('');
  });
});

describe('addresses', () => {
  it('opens a node from its deep link', () => {
    open('#/dotnet-developer/shop');

    expect(element('h1').textContent).toBe('Shop');
    expect(document.title).toBe('Shop · QuizTime');
    expect(byText('button', 'Start quiz')).toBeTruthy();
  });

  it('shows a coming soon node without a quiz to start', () => {
    open('#/dotnet-developer/orders');

    expect(element('h1').textContent).toBe('Orders');
    expect(pageText()).toContain('Coming soon');
    expect(document.querySelectorAll('button')).toHaveLength(0);
    // The nodes under it are still reachable.
    expect(byText('main a', 'Refunds')).toBeTruthy();
  });

  it('leads back to the roadmap from an address that does not exist', () => {
    open('#/dotnet-developer/nope');

    expect(element('h1').textContent).toBe('Nothing here');
    follow(element<HTMLAnchorElement>('main a'));
    expect(element('h1').textContent).toBe('Sample roadmap');
  });

  it('moves focus with the page', () => {
    open('');
    follow(byText<HTMLAnchorElement>('main a', 'Shop'));
    expect(document.activeElement).toBe(element('h1'));

    follow(element<HTMLAnchorElement>('nav a'));
    expect(document.activeElement).toBe(byText('main a', 'Shop'));
  });
});

describe('quiz', () => {
  beforeEach(() => open('#/dotnet-developer/shop'));

  it('shows what a question is about before it is answered, and nothing of the answer', () => {
    click('Start quiz');
    const shown = current();

    expect(pageText()).toContain('Question 1 of 3');
    expect(pageText()).toContain('C# language features');
    expect(pageText()).toContain('Intermediate');
    expect(pageText()).toContain('.NET 10.0');
    expect(pageText()).not.toContain(shown.explanation.takeaway);
    expect(pageText()).not.toContain(shown.explanation.details);
    expect(document.querySelectorAll('a[href^="https://docs.example"]')).toHaveLength(0);
  });

  it('fills a segment of the run bar with each answer', () => {
    const segments = () =>
      [...document.querySelectorAll('.run i')].map((segment) => segment.getAttribute('data-state'));
    const outcomeOf = (shown: Question) => (shown === single ? 'wrong' : shown === multi ? 'partial' : 'correct');
    click('Start quiz');
    expect(segments()).toEqual(['current', null, null]);

    const first = outcomeOf(current());
    if (current() === single) pick('First option of shop-001');
    if (current() === multi) pick('First option of shop-002');
    if (current() === ordering) putInOrder(ordering.answer);
    click('Check answer');
    expect(segments()).toEqual([first, null, null]);
    expect(element('[role=progressbar]').getAttribute('aria-valuenow')).toBe('1');
    expect(element('[role=progressbar]').getAttribute('aria-valuetext')).toMatch(
      /^1 of 3\. (Right|Partly right|Wrong): 1\.$/,
    );

    click('Next question');
    expect(segments()).toEqual([first, 'current', null]);
  });

  it('asks for an answer before it checks one', () => {
    click('Start quiz');
    while (current() === ordering) {
      click('Check answer');
      click('Next question');
    }
    click('Check answer');

    expect(element('[role=alert]').textContent).toContain('Pick');
    expect(pageText()).not.toContain('Takeaway');

    pick('First option');
    expect(element('[role=alert]').textContent).toBe('');
  });

  it('says how many questions it picks when the node has more', () => {
    const questions = Array.from({ length: 20 }, (_, i) => question(`shop-${i + 1}`));
    open('#/dotnet-developer/shop', { ...roadmap, nodes: [{ id: 'shop', title: 'Shop', questions }] });

    expect(pageText()).toContain('15 questions out of 20, picked again for each attempt');
    click('Start quiz');
    expect(pageText()).toContain('Question 1 of 15');
  });

  it('asks for at least one option of a multi-choice question', () => {
    openQuizOf(multi);
    click('Check answer');

    expect(element('[role=alert]').textContent).toBe('Pick at least one option first.');
  });

  it('shows where you put each option of an ordering question, and where it belongs', () => {
    openQuizOf(ordering);
    putInOrder(['c', 'a', 'd', 'b']);
    // From c, a, d, b to c, d, a, b.
    element<HTMLButtonElement>('button[aria-label="Move down: First option of shop-003"]').click();
    expect(element('[role=status]').textContent).toBe('Now at 3 of 4');
    click('Check answer');

    const rows = [...document.querySelectorAll('.review li')].map((row) => row.textContent);
    expect(rows).toHaveLength(4);
    expect(rows[0]).toContain('Third option of shop-003');
    expect(rows[0]).toContain('Right place');
    expect(rows[1]).toContain('First option of shop-003');
    expect(rows[1]).toContain('You put this at 3');
    expect(rows[2]).toContain('You put this at 2');
    expect(rows[3]).toContain('Right place');
  });

  it('shows the marked answer, your pick, the takeaway and the sources after a wrong answer', () => {
    click('Start quiz');
    while (current() !== single) {
      if (current() === multi) pick('First option of shop-002');
      click('Check answer');
      click('Next question');
    }
    pick('First option of shop-001');
    click('Check answer');

    expect(document.activeElement?.textContent).toBe('Not correct');
    expect(byText('li', 'First option of shop-001').textContent).toContain('Your pick');
    expect(byText('li', 'Second option of shop-001').textContent).toContain('Correct answer');
    expect(pageText()).toContain('Takeaway of shop-001');
    expect(byText<HTMLAnchorElement>('a', 'Docs for shop-001').href).toBe('https://docs.example/shop-001');
    expect(document.querySelectorAll('input')).toHaveLength(0);
  });

  it('keeps the instruction above the options once the answer is checked, so that the list stays in place', () => {
    for (const shown of [single, multi, ordering]) {
      openQuizOf(shown);
      const instruction = element('legend').textContent;
      answerRight();
      click('Check answer');

      const line = element('.review').previousElementSibling;
      expect(line?.textContent).toBe(instruction);
      expect(line?.getAttribute('aria-hidden')).toBe('true');
    }
  });

  it('scrolls no further than the outcome needs, so that the options stay in view', () => {
    openQuizOf(single);
    pick('First option');
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');
    const scroll = vi.spyOn(Element.prototype, 'scrollIntoView');
    click('Check answer');

    expect(document.activeElement?.id).toBe('outcome');
    expect(focus).toHaveBeenCalledExactlyOnceWith({ preventScroll: true });
    expect(scroll).toHaveBeenCalledExactlyOnceWith({ block: 'nearest' });
  });

  it('ends with the score and each gap with its sources', () => {
    takeQuiz();

    expect(pageText()).toContain('1.5 of 3');
    expect(element('h2').textContent).toBe('1 passed, 2 gaps');
    expect(document.activeElement).toBe(element('h2'));
    const gaps = [...document.querySelectorAll('.gap')];
    expect(gaps.map((gap) => gap.querySelector('.takeaway')?.textContent).sort()).toEqual([
      'Takeaway of shop-001',
      'Takeaway of shop-002',
    ]);
    const links = gaps.map((gap) => gap.querySelector('a')?.getAttribute('href')).sort();
    expect(links).toEqual(['https://docs.example/shop-001', 'https://docs.example/shop-002']);
    expect(pageText()).not.toContain('Takeaway of shop-003');
  });

  it('says so when there are no gaps', () => {
    click('Start quiz');
    for (let i = 0; i < 3; i++) {
      answerRight();
      click('Check answer');
      expect(document.activeElement?.textContent).toBe('Correct');
      click(i < 2 ? 'Next question' : 'See your result');
    }

    expect(pageText()).toContain('3 of 3');
    expect(element('h2').textContent).toBe('No gaps');
    expect(element('.run').getAttribute('aria-label')).toBe('Right: 1, 2, 3.');
    // It locks in once, when it's new. Later it's simply one solid bar.
    expect(element('.run').getAttribute('data-clean')).toBe('new');
    open('#/dotnet-developer/shop');
    expect(element('.run').getAttribute('data-clean')).toBe('');
  });

  it('names the option to move without the backticks around its code', () => {
    const options = ['a', 'b', 'c', 'd'].map((id) => ({ id, text: `Run \`step-${id}\`` }));
    const steps = { ...ordering, options };
    open('#/dotnet-developer/shop', {
      ...roadmap,
      nodes: [
        { id: 'shop', title: 'Shop', questions: [steps, { ...steps, id: 'shop-004' }, { ...steps, id: 'shop-005' }] },
      ],
    });
    click('Start quiz');

    const labels = [...document.querySelectorAll('.ordering button')].map((button) =>
      button.getAttribute('aria-label'),
    );
    expect(labels).toHaveLength(8);
    for (const label of labels) expect(label).toMatch(/^Move (up|down): Run step-[abcd]$/);
  });

  it('keeps focus on the option that moves', () => {
    click('Start quiz');
    while (current() !== ordering) {
      pick('First option');
      click('Check answer');
      click('Next question');
    }
    const last = element('.ordering li:last-child');
    const up = element<HTMLButtonElement>('button[aria-label^="Move up"]', last);
    up.focus();
    up.click();

    expect(document.activeElement).toBe(up);
    expect(document.querySelector('.ordering li:nth-child(3)')).toBe(last);

    // At the top it can't move up any more, so focus goes to the button that still works.
    up.click();
    up.click();
    expect(document.activeElement).toBe(element('button[aria-label^="Move down"]', last));
  });
});

describe('results', () => {
  it('survive a reload, on the roadmap and on the node', () => {
    open('#/dotnet-developer/shop');
    takeQuiz();

    open('');
    expect(byText('main a', 'Shop').textContent).toContain('1.5 of 3');
    expect(byText('main a', 'Shop').textContent).toContain('2 gaps');

    open('#/dotnet-developer/shop');
    expect(pageText()).toContain('Your last result');
    expect(document.querySelectorAll('.gap')).toHaveLength(2);
    expect(byText('button', 'Take the quiz again')).toBeTruthy();
  });

  it('are kept once the last answer is checked, also if you leave before you open them', () => {
    open('#/dotnet-developer/shop');
    answerQuiz();

    open('');

    expect(byText('main a', 'Shop').textContent).toContain('1.5 of 3');
  });

  it('stay visible after a node goes back to coming soon, without removed questions', () => {
    open('#/dotnet-developer/shop');
    takeQuiz();
    const smaller = {
      ...roadmap,
      nodes: roadmap.nodes.map((n) => (n.id === 'shop' ? { ...n, questions: [single] } : n)),
    };

    open('#/dotnet-developer/shop', smaller);

    expect(pageText()).toContain('Coming soon');
    expect(pageText()).toContain('0 of 1 point.');
    expect(pageText()).toContain('2 questions from this quiz have left the bank');
  });

  it('are replaced when you take the quiz again', () => {
    open('#/dotnet-developer/shop');
    takeQuiz();

    click('Take the quiz again');
    for (let i = 0; i < 3; i++) {
      answerRight();
      click('Check answer');
      if (i < 2) click('Next question');
    }

    open('');
    expect(byText('main a', 'Shop').textContent).toContain('3 of 3, no gaps');
  });

  it('say so when one question has left the bank', () => {
    open('#/dotnet-developer/shop');
    takeQuiz();
    open('#/dotnet-developer/shop', {
      ...roadmap,
      nodes: roadmap.nodes.map((n) => (n.id === 'shop' ? { ...n, questions: [single, multi] } : n)),
    });

    expect(pageText()).toContain('1 question from this quiz has left the bank since, so it no longer counts.');
  });

  it('are shown with a warning when the browser blocks storage', () => {
    open('#/dotnet-developer/shop', roadmap, () => {
      throw new DOMException('Denied', 'SecurityError');
    });
    takeQuiz();

    expect(pageText()).toContain('1.5 of 3');
    expect(element('[role=alert]').textContent).toContain("couldn't save");
  });
});

it('shows hostile text from the bank as text', () => {
  const hostile = '<img src=x onerror="alert(1)">';
  const bad = question('shop-009', {
    stem: hostile,
    code: { lang: 'csharp', text: `var html = "${hostile}";` },
    options: ['a', 'b', 'c', 'd'].map((id) => ({ id, text: `${id} ${hostile}` })),
    explanation: { takeaway: hostile, details: hostile },
    sources: [
      { kind: 'proof', title: hostile, url: 'https://docs.example/x', lookFor: hostile },
      { kind: 'further', title: 'Not a web page', url: 'javascript:alert(1)', lookFor: 'x' },
    ],
  });
  const nodes = [
    { id: 'shop', title: hostile, questions: [bad, { ...bad, id: 'shop-010' }, { ...bad, id: 'shop-011' }] },
  ];
  open('#/dotnet-developer/shop', { ...roadmap, title: hostile, nodes });

  click('Start quiz');
  for (let i = 0; i < 3; i++) {
    pick(`a ${hostile}`);
    click('Check answer');
    // The app's own icon is the only image.
    expect([...document.querySelectorAll('img')]).toEqual([element('header img')]);
    click(i < 2 ? 'Next question' : 'See your result');
  }

  expect([...document.querySelectorAll('img')]).toEqual([element('header img')]);
  expect(pageText()).toContain(hostile);
  expect(document.querySelectorAll('a[href^="javascript"]')).toHaveLength(0);
});
