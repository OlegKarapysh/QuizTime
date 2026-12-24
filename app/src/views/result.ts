import { h } from '../dom';
import type { ScoredAnswer, Summary } from '../results';
import { inlineText, richText } from '../text';
import { answerReview, plural, questionText, scoreText, sourceList } from './parts';

/** The score, then every gap with what to read for it. */
export function resultSection(summary: Summary, title: string): HTMLElement {
  const { gaps, removed } = summary;
  const percent = Math.round((summary.score / summary.total) * 100);
  return h(
    'section',
    { class: 'result' },
    h('h2', { tabindex: '-1' }, title),
    h('p', { class: 'score' }, h('strong', {}, scoreText(summary)), ` ${percent}%`),
    h(
      'p',
      { class: 'finished' },
      `Finished ${summary.finishedAt.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })}`,
    ),
    removed > 0 &&
      h(
        'p',
        {},
        `${plural(removed, 'question')} from this quiz ${removed === 1 ? 'has' : 'have'} left the bank since, so ${removed === 1 ? 'it no longer counts' : 'they no longer count'}.`,
      ),
    ...(gaps.length === 0
      ? [h('p', { class: 'no-gaps' }, 'No gaps: every answer was right.')]
      : [h('h3', {}, `${plural(gaps.length, 'gap')} to close`), h('ol', { class: 'gaps' }, ...gaps.map(gapItem))]),
  );
}

function gapItem({ question, picked, score }: ScoredAnswer): HTMLElement {
  return h(
    'li',
    { class: 'gap' },
    h('p', { class: 'takeaway' }, ...inlineText(question.explanation.takeaway)),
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
