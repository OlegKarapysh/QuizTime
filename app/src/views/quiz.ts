import type { Question } from '../bank';
import { h } from '../dom';
import { type Random, startOrder } from '../quiz';
import type { StoredAnswer } from '../results';
import { type Outcome, outcomeOf, scoreOf } from '../scoring';
import { inlineText, plainText, richText } from '../text';
import { answerReview, outcomesText, questionText, runBar, sourceList } from './parts';

/**
 * Asks the questions one by one inside `container`, checking each answer right away. It hands over the picks as soon as
 * the last answer is checked, because not everyone opens the result. `onFinish` returns the function that does.
 */
export function runQuiz(
  container: HTMLElement,
  questions: readonly Question[],
  random: Random,
  onFinish: (answers: StoredAnswer[]) => () => void,
): void {
  const answers: StoredAnswer[] = [];
  const outcomes: Outcome[] = [];

  function ask(question: Question): void {
    const { fields, picked } = answerFields(question, random);
    const bar = progress(true);
    const problem = h('p', { class: 'problem', role: 'alert' });
    const heading = h('h2', { tabindex: '-1' }, `Question ${answers.length + 1} of ${questions.length}`);
    const form = h('form', {}, fields, problem, h('button', { type: 'submit' }, 'Check answer'));
    form.addEventListener('input', () => problem.replaceChildren());
    form.addEventListener('submit', (event) => {
      event.preventDefault();
      const picks = picked();
      if (picks.length === 0)
        problem.textContent =
          question.type === 'multi-choice' ? 'Pick at least one option first.' : 'Pick an option first.';
      else {
        form.replaceWith(...check(question, picks));
        bar.replaceWith(progress(false));
      }
      // Focus alone may scroll the outcome to the middle of the screen, which takes the options away from the pointer.
      const outcome = document.getElementById('outcome');
      outcome?.focus({ preventScroll: true });
      outcome?.scrollIntoView({ block: 'nearest' });
    });

    container.replaceChildren(
      h(
        'section',
        { class: 'quiz panel' },
        bar,
        h('div', { class: 'inner' }, heading, ...questionText(question), form),
      ),
    );
    heading.focus();
  }

  /** One segment per question. The one on screen stands out until its answer is checked. */
  function progress(isAsking: boolean): HTMLElement {
    const segments = questions.map(
      (_, i) => outcomes[i] ?? (isAsking && i === outcomes.length ? 'current' : undefined),
    );
    return runBar(segments, {
      role: 'progressbar',
      'aria-label': 'Questions answered',
      'aria-valuemin': '0',
      'aria-valuemax': String(questions.length),
      'aria-valuenow': String(outcomes.length),
      'aria-valuetext': `${outcomes.length} of ${questions.length}. ${outcomesText(outcomes)}`.trim(),
    });
  }

  function check(question: Question, picks: string[]): HTMLElement[] {
    answers.push({ id: question.id, picked: picks });
    const next = questions[answers.length];
    const button = h('button', { type: 'button' }, next ? 'Next question' : 'See your result');
    button.addEventListener('click', next ? () => ask(next) : onFinish(answers));

    const score = scoreOf(question, picks);
    const outcome = outcomeOf(score);
    outcomes.push(outcome);
    const titles = {
      correct: 'Correct',
      partial: `Partly right: ${Math.round(score * 100)}% of the point`,
      wrong: 'Not correct',
    };
    return [
      // Takes the place of the legend, so that the options stay where they were.
      h(
        'p',
        { class: 'asked' },
        question.type === 'ordering' ? 'The correct order, first at the top.' : instructionOf(question),
      ),
      answerReview(question, picks),
      h(
        'section',
        { class: 'feedback', 'data-outcome': outcome },
        h('h3', { id: 'outcome', tabindex: '-1' }, titles[outcome]),
        h('p', { class: 'takeaway' }, ...inlineText(question.explanation.takeaway)),
        h('details', {}, h('summary', {}, 'More'), ...richText(question.explanation.details), sourceList(question)),
      ),
      button,
    ];
  }

  const [first] = questions;
  if (first) ask(first);
}

function instructionOf({ type }: Question): string {
  if (type === 'ordering') return 'Put these in order, first at the top.';
  return type === 'multi-choice' ? 'Pick every correct option. A wrong pick costs a right one.' : 'Pick one option.';
}

interface AnswerFields {
  fields: HTMLElement;
  picked: () => string[];
}

function answerFields(question: Question, random: Random): AnswerFields {
  return question.type === 'ordering' ? orderingFields(question, random) : choiceFields(question);
}

/** Radio buttons or checkboxes. Options keep the bank's order, because explanations name them by letter. */
function choiceFields(question: Question): AnswerFields {
  const isMulti = question.type === 'multi-choice';
  const inputs = question.options.map(({ id }) =>
    h('input', { type: isMulti ? 'checkbox' : 'radio', name: 'answer', value: id }),
  );
  const fields = h(
    'fieldset',
    { class: 'choices' },
    h('legend', {}, instructionOf(question)),
    ...question.options.map((option, i) =>
      h(
        'label',
        {},
        inputs[i],
        h('span', { class: 'letter' }, option.id),
        h('span', { class: 'text' }, ...inlineText(option.text)),
      ),
    ),
  );
  return { fields, picked: () => inputs.filter((input) => input.checked).map((input) => input.value) };
}

/** A list whose items move with buttons, so ordering works by mouse, touch and keyboard alike. */
function orderingFields(question: Question, random: Random): AnswerFields {
  const list = h('ol', { class: 'ordering' });
  const status = h('p', { class: 'visually-hidden', role: 'status' });

  for (const id of startOrder(question, random)) {
    const text = question.options.find((option) => option.id === id)?.text ?? '';
    const name = plainText(text);
    const up = h('button', { class: 'move', type: 'button', 'aria-label': `Move up: ${name}` }, '↑');
    const down = h('button', { class: 'move', type: 'button', 'aria-label': `Move down: ${name}` }, '↓');
    const item = h('li', { 'data-id': id }, h('span', { class: 'text' }, ...inlineText(text)), up, down);
    up.addEventListener('click', () => move(item, up, down, () => item.previousElementSibling?.before(item)));
    down.addEventListener('click', () => move(item, down, up, () => item.nextElementSibling?.after(item)));
    list.append(item);
  }
  updateEnds();

  function move(item: HTMLElement, pressed: HTMLButtonElement, other: HTMLButtonElement, change: () => void): void {
    change();
    updateEnds();
    // Moving an element in the page takes its focus away, and a disabled button can't have it.
    (pressed.disabled ? other : pressed).focus();
    status.textContent = `Now at ${[...list.children].indexOf(item) + 1} of ${list.children.length}`;
  }

  /** The first item can't move up and the last can't move down. */
  function updateEnds(): void {
    [...list.children].forEach((item, i, items) => {
      const [up, down] = item.querySelectorAll('button');
      if (up) up.disabled = i === 0;
      if (down) down.disabled = i === items.length - 1;
    });
  }

  return {
    fields: h('fieldset', {}, h('legend', {}, instructionOf(question)), list, status),
    picked: () => [...list.children].map((item) => item.getAttribute('data-id') ?? ''),
  };
}
