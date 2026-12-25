import { childrenOf, type Roadmap, type RoadmapNode } from '../bank';
import { h } from '../dom';
import { quizSize } from '../quiz';
import { type ResultStore, summarize } from '../results';
import { nodeLink } from '../router';
import { plural, scoreText } from './parts';

/** The front page: every node of the roadmap, with what its quiz holds or how the last one went. */
export function roadmapPage(roadmap: Roadmap, store: ResultStore): HTMLElement {
  return h(
    'main',
    {},
    h('h1', { tabindex: '-1' }, roadmap.title),
    h(
      'p',
      { class: 'lead' },
      'Check what you know, one quiz at a time. Each one ends with your gaps and what to read for them.',
    ),
    h('p', { class: 'count' }, openCount(roadmap)),
    nodeList(roadmap, childrenOf(roadmap), store, 'map'),
  );
}

function openCount({ nodes }: Roadmap): string {
  const open = nodes.filter((node) => quizSize(node.questions) > 0).length;
  if (open === 0) return 'No quiz is open yet. A quiz opens once it has at least 3 verified questions.';
  if (open === nodes.length) return `All ${open} quizzes are open.`;
  return `${open} of ${nodes.length} quizzes ${open === 1 ? 'is' : 'are'} open. The others open once they have at least 3 verified questions.`;
}

/** Links to these nodes, each with the nodes under it. */
export function nodeList(roadmap: Roadmap, nodes: RoadmapNode[], store: ResultStore, className: string): HTMLElement {
  return h(
    'ul',
    { class: className },
    ...nodes.map((node) => {
      const children = childrenOf(roadmap, node.id);
      const { state, text } = statusOf(node, store);
      return h(
        'li',
        {},
        h(
          'a',
          { href: nodeLink(roadmap, node.id), 'data-state': state },
          h('span', { class: 'name' }, node.title),
          ' ',
          h('span', { class: 'status' }, text),
        ),
        children.length > 0 && nodeList(roadmap, children, store, 'branch'),
      );
    }),
  );
}

function statusOf(node: RoadmapNode, store: ResultStore): { state: 'soon' | 'open' | 'gaps' | 'clear'; text: string } {
  const result = store.get(node.id);
  const summary = result && summarize(result, node.questions);
  if (summary) {
    return summary.gaps.length === 0
      ? { state: 'clear', text: `${scoreText(summary)}, no gaps` }
      : { state: 'gaps', text: `${scoreText(summary)}, ${plural(summary.gaps.length, 'gap')}` };
  }

  const size = quizSize(node.questions);
  return size === 0 ? { state: 'soon', text: 'Coming soon' } : { state: 'open', text: plural(size, 'question') };
}
