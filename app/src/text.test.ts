// @vitest-environment jsdom
import { describe, expect, it } from 'vitest';
import { inlineText, richText } from './text';

const html = (nodes: (Node | string)[]) => {
  const box = document.createElement('div');
  box.append(...nodes);
  return box.innerHTML;
};

describe('inlineText', () => {
  it('turns backticks into code', () => {
    expect(html(inlineText('Call `Use` before `Run`.'))).toBe('Call <code>Use</code> before <code>Run</code>.');
  });

  it('never reads text as HTML', () => {
    const hostile = 'A <img src=x onerror=alert(1)> and `List<string>` & `</code><script>`';

    const box = document.createElement('div');
    box.append(...inlineText(hostile));

    expect(box.querySelectorAll('img, script')).toHaveLength(0);
    expect([...box.children].map((e) => e.tagName)).toEqual(['CODE', 'CODE']);
    expect(box.textContent).toBe('A <img src=x onerror=alert(1)> and List<string> & </code><script>');
  });

  it('leaves a backtick without a partner as it is', () => {
    expect(html(inlineText('`a` and `b'))).toBe('<code>a</code> and `b');
  });
});

describe('richText', () => {
  it('splits paragraphs on blank lines and joins wrapped lines', () => {
    expect(html(richText('First line\nwraps here.\n\nSecond `code\nwraps` too.\n'))).toBe(
      '<p>First line wraps here.</p><p>Second <code>code wraps</code> too.</p>',
    );
  });

  it('keeps lists as lists', () => {
    expect(html(richText('Two URLs:\n\n1. `/a`\n2. `/b`, which\n   wraps\n\n- one\n- two'))).toBe(
      '<p>Two URLs:</p><ol><li><code>/a</code></li><li><code>/b</code>, which wraps</li></ol><ul><li>one</li><li>two</li></ul>',
    );
  });

  it('does not take a wrapped version number for a list', () => {
    expect(html(richText('It runs on PostgreSQL\n16. The fragment follows.'))).toBe(
      '<p>It runs on PostgreSQL 16. The fragment follows.</p>',
    );
    expect(html(richText('1. On PostgreSQL\n16. Two\n2. Next'))).toBe(
      '<ol><li>On PostgreSQL 16. Two</li><li>Next</li></ol>',
    );
  });
});
