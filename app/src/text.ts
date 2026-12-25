import { h } from './dom';

/**
 * Question text is plain text with a few conventions: blank lines between paragraphs, lines wrapped at about 80
 * characters, `code` in backticks, and lists of `1.` or `-` lines. Everything becomes text nodes, never parsed HTML.
 */
export function richText(text: string): HTMLElement[] {
  return text
    .trim()
    .split(/\n\s*\n/)
    .map((block) => {
      const lines = block.split('\n').map((line) => line.trim());
      const isNumbered = lines[0]?.startsWith('1. ');
      if (!isNumbered && !lines[0]?.startsWith('- ')) return h('p', {}, ...inlineText(lines.join(' ')));

      // A line starts an item only with the marker that comes next, so a wrapped "16. The" stays in its sentence.
      const items: string[] = [];
      for (const line of lines) {
        const marker = isNumbered ? `${items.length + 1}. ` : '- ';
        if (line.startsWith(marker)) items.push(line.slice(marker.length));
        else items.push(`${items.pop()} ${line}`);
      }
      return h(isNumbered ? 'ol' : 'ul', {}, ...items.map((item) => h('li', {}, ...inlineText(item))));
    });
}

/** One line of text without markup, for the labels that only assistive technology reads. */
export function plainText(text: string): string {
  return inlineText(text)
    .map((part) => (typeof part === 'string' ? part : part.textContent))
    .join('');
}

/** One line of text, with `code` in backticks. */
export function inlineText(text: string): (Node | string)[] {
  // Splitting on a captured group puts what was between backticks at the odd positions.
  return text
    .replace(/\s*\n\s*/g, ' ')
    .split(/`([^`]+)`/)
    .map((part, i) => (i % 2 === 1 ? h('code', {}, part) : part))
    .filter((part) => part !== '');
}
