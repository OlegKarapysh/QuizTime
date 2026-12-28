import { childrenOf, type Roadmap, type RoadmapNode } from '../bank';
import { h } from '../dom';
import { quizSize } from '../quiz';
import { type ResultStore, summarize } from '../results';
import { nodeLink } from '../router';
import { outcomeOf } from '../scoring';
import { plural, points, runBar, type Segment, scoreText } from './parts';

/** The front page: how far you are, then every node with what its quiz holds or how the last one went. */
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
    overview(roadmap, store),
    nodeList(roadmap, childrenOf(roadmap), store, 'map'),
  );
}

/** A run bar with one segment per open quiz. */
function overview(roadmap: Roadmap, store: ResultStore): HTMLElement {
  const states = roadmap.nodes.filter(isOpen).map((node) => statusOf(node, store).state);
  const count = (state: State) => states.filter((s) => s === state).length;
  const tally = [
    { count: count('clear'), text: 'clear', class: 'passed' },
    { count: count('gaps'), text: 'with gaps', class: 'missed' },
    { count: count('open'), text: 'not started' },
  ].filter((part) => part.count > 0);
  return h(
    'section',
    { class: 'overview', 'aria-label': 'Your progress' },
    states.length > 0 &&
      h(
        'p',
        { class: 'tally' },
        ...tally.flatMap((part, i) => [i > 0 && ', ', h('span', { class: part.class }, `${part.count} ${part.text}`)]),
      ),
    // The line above it says the same in words.
    states.length > 0 &&
      runBar(
        states.map((state) => (state === 'clear' || state === 'gaps' ? state : undefined)),
        {
          class: 'run-result',
          'aria-hidden': 'true',
          'data-clean': count('clear') === states.length ? '' : undefined,
        },
      ),
    h('p', { class: 'count' }, openCount(roadmap)),
  );
}

/** A quiz that closed again keeps its last result, but it can't be retaken, so it counts nowhere. */
const isOpen = (node: RoadmapNode) => quizSize(node.questions) > 0;

function openCount({ nodes }: Roadmap): string {
  const open = nodes.filter(isOpen).length;
  if (open === 0) return 'No quiz is open yet. A quiz opens once it has at least 3 verified questions.';
  if (open === nodes.length) return `All ${open} quizzes are open.`;
  return `${open} of ${nodes.length} quizzes ${open === 1 ? 'is' : 'are'} open. The others open once they have at least 3 verified questions.`;
}

/** Links to these nodes, each with the nodes under it. */
export function nodeList(
  roadmap: Roadmap,
  nodes: RoadmapNode[],
  store: ResultStore,
  className: 'map' | 'branch' | 'branch panel',
): HTMLElement {
  return h(
    'ul',
    { class: className },
    ...nodes.map((node) => {
      const children = childrenOf(roadmap, node.id);
      const status = statusOf(node, store);
      // A section without a quiz of its own says how its topics are going instead.
      const progress = className === 'map' && status.state === 'soon' && sectionProgress(roadmap, node, store);
      const { state, segments } = status;
      const text = progress || status.text;
      return h(
        'li',
        {},
        h(
          'a',
          { href: nodeLink(roadmap, node.id), 'data-state': state },
          h('span', { class: 'name' }, node.title),
          h('span', { class: 'visually-hidden' }, ` ${text}`),
          segments.length > 0 && runBar(segments, { class: 'run-mini', 'aria-hidden': 'true' }),
          h('span', { class: 'status', 'aria-hidden': 'true' }, progress || status.short),
        ),
        children.length > 0 && nodeList(roadmap, children, store, 'branch'),
      );
    }),
  );
}

/** "1 of 3 clear", counting the open quizzes at any depth under the node. Undefined when there are none. */
function sectionProgress(roadmap: Roadmap, node: RoadmapNode, store: ResultStore): string | undefined {
  const under = (parent: RoadmapNode): RoadmapNode[] =>
    childrenOf(roadmap, parent.id).flatMap((child) => [child, ...under(child)]);
  const states = under(node)
    .filter(isOpen)
    .map((child) => statusOf(child, store).state);
  if (states.length === 0) return undefined;
  return `${states.filter((state) => state === 'clear').length} of ${states.length} clear`;
}

type State = 'soon' | 'open' | 'gaps' | 'clear';

interface Status {
  state: State;
  /** What screen readers say, and what `short` and the bar show to everyone else. */
  text: string;
  short: string;
  segments: Segment[];
}

function statusOf(node: RoadmapNode, store: ResultStore): Status {
  const result = store.get(node.id);
  const summary = result && summarize(result, node.questions);
  if (summary) {
    const { answers, gaps, score, total } = summary;
    const isClear = gaps.length === 0;
    return {
      state: isClear ? 'clear' : 'gaps',
      text: `${scoreText(summary)}, ${isClear ? 'no gaps' : plural(gaps.length, 'gap')}`,
      short: `${points(score)}/${total}`,
      segments: answers.map((answer) => outcomeOf(answer.score)),
    };
  }

  const size = quizSize(node.questions);
  if (size === 0) return { state: 'soon', text: 'Coming soon', short: 'Soon', segments: [] };
  return { state: 'open', text: plural(size, 'question'), short: String(size), segments: Array(size).fill(undefined) };
}
