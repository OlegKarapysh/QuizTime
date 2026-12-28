import { h } from '../dom';
import type { ScoredAnswer, Summary } from '../results';
import { type Outcome, outcomeOf } from '../scoring';
import { inlineText, richText } from '../text';
import { answerReview, outcomesText, plural, questionText, runBar, scoreText, sourceList } from './parts';

/** What passed and what didn't, then every gap with what to read for it. A new result plays its clean run once. */
export function resultSection(summary: Summary, isNew: boolean): HTMLElement {
  const { answers, gaps, removed, total } = summary;
  const isClean = gaps.length === 0;
  const finished = summary.finishedAt.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
  return h(
    'section',
    { class: 'result panel' },
    h(
      'h2',
      { class: 'score', tabindex: '-1' },
      ...(isClean
        ? [h('span', { class: 'passed' }, 'No gaps')]
        : [
            h('span', { class: 'passed' }, `${total - gaps.length} passed`),
            ', ',
            h('span', { class: 'missed' }, plural(gaps.length, 'gap')),
          ]),
    ),
    h(
      'p',
      { class: 'finished' },
      `${isNew ? '' : 'Your last result: '}${scoreText(summary)}${isClean ? ', every answer was right' : total === 1 ? ' point' : ' points'}. Finished ${finished}`,
    ),
    resultBar(
      answers.map(({ score }) => outcomeOf(score)),
      isNew,
    ),
    removed > 0 &&
      h(
        'p',
        { class: 'removed' },
        `${plural(removed, 'question')} from this quiz ${removed === 1 ? 'has' : 'have'} left the bank since, so ${removed === 1 ? 'it no longer counts' : 'they no longer count'}.`,
      ),
    ...(isClean
      ? []
      : [h('h3', {}, `${plural(gaps.length, 'gap')} to close`), h('ol', { class: 'gaps' }, ...gaps.map(gapItem))]),
  );
}

function resultBar(outcomes: Outcome[], isNew: boolean): HTMLElement {
  const isClean = outcomes.every((outcome) => outcome === 'correct');
  const bar = runBar(outcomes, {
    class: 'run-result',
    role: 'img',
    'aria-label': outcomesText(outcomes),
    'data-clean': isClean ? (isNew ? 'new' : '') : undefined,
  });
  if (isClean && isNew) {
    // The stylesheet times the clean run by these. The policy forbids style attributes, but not setting a style.
    bar.style.setProperty('--count', String(outcomes.length));
    [...bar.querySelectorAll('i')].forEach((segment, i) => {
      segment.style.setProperty('--place', String(i));
    });
  }
  return bar;
}

function gapItem({ question, picked, score }: ScoredAnswer): HTMLElement {
  return h(
    'li',
    { class: 'gap', 'data-score': outcomeOf(score) },
    h('p', { class: 'takeaway' }, h('span', {}, ...inlineText(question.explanation.takeaway))),
    sourceList(question),
    h(
      'details',
      {},
      h('summary', {}, score > 0 ? 'The question and your partly right answer' : 'The question and your answer'),
      ...questionText(question),
      answerReview(question, picked),
      ...richText(question.explanation.details),
    ),
  );
}
