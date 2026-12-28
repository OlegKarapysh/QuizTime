import { childrenOf, type Roadmap, type RoadmapNode } from '../bank';
import { h } from '../dom';
import { pickQuestions, quizSize, type Random } from '../quiz';
import { type ResultStore, type StoredAnswer, type StoredResult, summarize } from '../results';
import { nodeLink, roadmapLink } from '../router';
import { plural } from './parts';
import { runQuiz } from './quiz';
import { resultSection } from './result';
import { nodeList } from './roadmap';

/** One node: its quiz, the quiz while it runs, and the last result. All three share the node's address. */
export function nodePage(roadmap: Roadmap, node: RoadmapNode, store: ResultStore, random: Random): HTMLElement {
  const content = h('div', {});
  showOverview();
  return h('main', {}, breadcrumb(roadmap, node), h('h1', { tabindex: '-1' }, node.title), content);

  function showOverview(): void {
    const children = childrenOf(roadmap, node.id);
    const result = store.get(node.id);
    const summary = result && summarize(result, node.questions);
    content.replaceChildren(
      ...intro(node, start, summary !== undefined),
      ...(summary ? [resultSection(summary, false)] : []),
      ...(children.length > 0
        ? [h('h2', {}, `Part of ${node.title}`), nodeList(roadmap, children, store, 'branch panel')]
        : []),
    );
  }

  function start(): void {
    runQuiz(content, pickQuestions(node.questions, random), random, finish);
  }

  /** Keeps the result and returns the function that shows it. */
  function finish(answers: StoredAnswer[]): () => void {
    const result = { finishedAt: new Date().toISOString(), answers };
    const saved = store.save(node.id, result);
    return () => showResult(result, saved);
  }

  function showResult(result: StoredResult, saved: boolean): void {
    const summary = summarize(result, node.questions);
    if (!summary) return;

    const section = resultSection(summary, true);
    content.replaceChildren(
      ...(saved
        ? []
        : [
            h(
              'p',
              { class: 'problem', role: 'alert' },
              "Your browser couldn't save this result, so it goes away when you close or reload the page.",
            ),
          ]),
      section,
      h(
        'p',
        { class: 'actions' },
        startButton('Take the quiz again', start),
        h('a', { href: roadmapLink(roadmap) }, 'Back to the roadmap'),
      ),
    );
    section.querySelector('h2')?.focus();
  }
}

function intro(node: RoadmapNode, start: () => void, taken: boolean): HTMLElement[] {
  const size = quizSize(node.questions);
  if (size === 0) {
    return [
      h(
        'p',
        { class: 'soon' },
        h('span', {}, h('strong', {}, 'Coming soon.'), ' This quiz opens once it has at least 3 verified questions.'),
      ),
    ];
  }

  const more = node.questions.length > size ? ` out of ${node.questions.length}, picked again for each attempt` : '';
  return [
    h('p', { class: 'lead' }, `${plural(size, 'question')}${more}. Each answer is checked right away.`),
    // The result is what the page is about once there is one, so the button steps back.
    h(
      'p',
      { class: 'actions' },
      taken ? startButton('Take the quiz again', start, 'quiet') : startButton('Start quiz', start),
    ),
  ];
}

function startButton(text: string, start: () => void, className?: string): HTMLElement {
  const button = h('button', { type: 'button', class: className }, text);
  button.addEventListener('click', start);
  return button;
}

/** Links from the roadmap down to the node's parent. */
function breadcrumb(roadmap: Roadmap, node: RoadmapNode): HTMLElement {
  const parents: RoadmapNode[] = [];
  for (let id = node.parent; id !== undefined; id = parents[0]?.parent) {
    const parent = roadmap.nodes.find((candidate) => candidate.id === id);
    if (!parent) break;
    parents.unshift(parent);
  }
  return h(
    'nav',
    { 'aria-label': 'Breadcrumb' },
    h('a', { href: roadmapLink(roadmap) }, roadmap.title),
    ...parents.map((parent) => h('a', { href: nodeLink(roadmap, parent.id) }, parent.title)),
  );
}
