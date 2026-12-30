import type { Question, Source } from '../bank';
import { h } from '../dom';
import { highlight } from '../highlight';
import type { Summary } from '../results';
import type { Outcome } from '../scoring';
import { inlineText, richText } from '../text';

/** Pieces that more than one page shows. */

const TARGET_NAMES = [
  ['dotnet', '.NET'],
  ['efcore', 'EF Core'],
  ['npgsql', 'Npgsql'],
  ['postgres', 'PostgreSQL'],
] as const;

export function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

/** Partial credit can be a third, so a score is shown rounded to one decimal. */
export function points(score: number): string {
  return String(Math.round(score * 10) / 10);
}

/** "5.5 of 8" */
export function scoreText({ score, total }: Pick<Summary, 'score' | 'total'>): string {
  return `${points(score)} of ${total}`;
}

/** What a segment of a run bar stands for: an answer, a quiz on the roadmap, or, when undefined, one not taken yet. */
export type Segment = Outcome | 'current' | 'clear' | 'gaps' | undefined;

/** The run bar: one segment per question or quiz, always in their order. Give it a role and a label, or hide it. */
export function runBar(segments: Segment[], attributes: Record<string, string | undefined>): HTMLElement {
  return h('div', { ...attributes, class: `run ${attributes.class ?? ''}`.trim() }, ...segments.map(segment));
}

function segment(state: Segment): HTMLElement {
  return h('i', { 'data-state': state });
}

/** What a run bar shows, in words, by question: "Right: 1, 2, 5. Partly right: 4. Wrong: 3." */
export function outcomesText(outcomes: Outcome[]): string {
  const names = { correct: 'Right', partial: 'Partly right', wrong: 'Wrong' };
  return (['correct', 'partial', 'wrong'] as const)
    .map((outcome) => ({ outcome, places: outcomes.flatMap((o, i) => (o === outcome ? [i + 1] : [])) }))
    .filter(({ places }) => places.length > 0)
    .map(({ outcome, places }) => `${names[outcome]}: ${places.join(', ')}.`)
    .join(' ');
}

/** Area, difficulty and versions, the stem and the code: what a question shows before its options. */
export function questionText(question: Question): HTMLElement[] {
  const versions = [
    ...TARGET_NAMES.map(([key, name]) => ({ name, version: question.targets[key] })).filter(({ version }) => version),
    ...(question.targets.tools ?? []),
  ].map(({ name, version }) => (version ? `${name} ${version}` : name));
  const level = question.level.charAt(0).toUpperCase() + question.level.slice(1);
  return [
    h('p', { class: 'labels' }, ...[question.area, level, ...versions].map((label) => h('span', {}, label))),
    h('div', { class: 'stem' }, ...richText(question.stem)),
    // Focusable, so that long lines can be scrolled with the keyboard.
    ...(question.code
      ? [
          h(
            'pre',
            { tabindex: '0', role: 'region', 'aria-label': 'Code' },
            h('code', {}, ...highlight(question.code.lang, question.code.text.trimEnd())),
          ),
        ]
      : []),
  ];
}

/** The options after answering: which are correct and which were picked, in words as well as colour. */
export function answerReview(question: Question, picked: readonly string[]): HTMLElement {
  if (question.type === 'ordering') {
    const items = question.answer.map((id, i) => {
      const place = picked.indexOf(id);
      const right = place === i;
      const note = right ? 'Right place' : place < 0 ? 'Not placed' : `You put this at ${place + 1}`;
      return reviewItem(question, id, right ? 'correct' : 'wrong', note);
    });
    return h('ol', { class: 'review numbered', 'aria-label': 'The correct order' }, ...items);
  }

  const items = question.options.map(({ id }) => {
    const isPicked = picked.includes(id);
    if (question.answer.includes(id))
      return reviewItem(question, id, 'correct', isPicked ? 'Correct, your pick' : 'Correct answer');
    return isPicked ? reviewItem(question, id, 'wrong', 'Your pick') : reviewItem(question, id, 'other');
  });
  return h('ul', { class: 'review', 'aria-label': 'Options' }, ...items);
}

function reviewItem(question: Question, id: string, state: 'correct' | 'wrong' | 'other', note?: string): HTMLElement {
  const text = question.options.find((option) => option.id === id)?.text ?? '';
  return h(
    'li',
    { 'data-state': state },
    // Explanations name options by letter. An ordering question numbers them by place instead.
    question.type !== 'ordering' && h('span', { class: 'letter' }, id),
    h('span', { class: 'text' }, ...inlineText(text)),
    note !== undefined && h('span', { class: 'note' }, note),
  );
}

/** Links to a question's sources, the ones that state its answer first. */
export function sourceList(question: Question): HTMLElement {
  const byKind = (kind: Source['kind']) => question.sources.filter((source) => source.kind === kind);
  return h(
    'ul',
    { class: 'sources' },
    ...[...byKind('proof'), ...byKind('further')].map((source) =>
      h(
        'li',
        {},
        sourceLink(source),
        source.kind === 'further' && h('span', { class: 'kind' }, ' Further reading'),
        h('p', {}, 'Look for: ', ...inlineText(source.lookFor)),
      ),
    ),
  );
}

function sourceLink({ title, url }: Source): HTMLElement {
  // The schema only allows https links. This keeps a javascript: address harmless even if one got through.
  if (!url.startsWith('https://')) return h('span', {}, ...inlineText(title));
  return h('a', { href: url, target: '_blank', rel: 'noopener noreferrer' }, ...inlineText(title));
}
