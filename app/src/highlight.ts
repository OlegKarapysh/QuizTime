import { h } from './dom';

/**
 * Colours the code of a question. It reads tokens, not grammar, so it guesses types and methods from their neighbours,
 * the way C# is usually written. A wrong guess costs a colour, never a character: the pieces always add up to the text.
 */
export function highlight(lang: string, code: string): (Node | string)[] {
  return tokensOf(lang, code).map(({ kind, text }) => (kind ? h('span', { class: `tok-${kind}` }, text) : text));
}

type Kind = 'keyword' | 'type' | 'method' | 'string' | 'number' | 'comment';

interface Token {
  text: string;
  /** Words get theirs after the split, because it depends on what stands around them. */
  kind?: Kind | undefined;
  isWord?: boolean;
}

function tokensOf(lang: string, code: string): Token[] {
  switch (lang) {
    case 'csharp':
      return withCSharpWords(splitCSharp(code).tokens);
    case 'sql':
      return withSqlWords(split(code, SQL));
    default:
      return [{ text: code }];
  }
}

const words = (list: string) => new Set(list.split(' '));

// C#

const BUILT_IN_TYPES = words(
  'bool byte char decimal double dynamic float int long nint nuint object sbyte short string uint ulong ushort var void',
);
const KEYWORDS = words(
  'abstract as async await base break case catch checked class const continue default delegate do else enum event ' +
    'explicit extern false finally fixed for foreach goto if implicit in interface internal is lock nameof namespace ' +
    'new null operator out override params private protected public readonly ref return sealed sizeof stackalloc static ' +
    'struct switch this throw true try typeof unchecked unsafe using virtual volatile while yield',
);
/** Keywords only in some places. Elsewhere they are ordinary names, as in `record.Id` or `var set`. */
const CONTEXTUAL_KEYWORDS = words('and get init not or partial record required set when where with');
/** Keywords only in a query, `from x in y …`. */
const QUERY_KEYWORDS = words('ascending by descending equals from group into join let on orderby select');
const TYPE_COMES_NEXT = words('as class enum interface is new record struct where');
const ACCESS = words('internal private protected public static');

const CSHARP = new RegExp(
  [
    /(?<comment>\/\/.*|\/\*[\s\S]*?\*\/)/u,
    // Raw, verbatim, plain and character literals. Interpolated ones have code inside, so splitCSharp reads those.
    /(?<string>\$*"{3,}[\s\S]*?"{3,}|@"(?:[^"]|"")*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+')/u,
    /(?<number>\b(?:0[xXbB][\da-fA-F_]+|\d[\d_]*(?:\.\d[\d_]*)?(?:[eE][+-]?\d+)?)[a-zA-Z]*)/u,
    /(?<word>@?[\p{L}_][\p{L}\d_]*)/u,
    /(?<other>\s+|=>|\?\.|\?\?=?|[=!<>+\-*/%&|^]=|[\s\S])/u,
  ]
    .map((part) => part.source)
    .join('|'),
  'uy',
);

/** Splits C#. Inside a hole of an interpolated string it stops at the end of the hole. */
function splitCSharp(code: string, start = 0, isHole = false): { tokens: Token[]; end: number } {
  const tokens: Token[] = [];
  let depth = 0;
  let at = start;
  while (at < code.length) {
    const opening = /(?:\$@|@\$|\$)"(?!"")/y;
    opening.lastIndex = at;
    const quote = opening.exec(code)?.[0];
    if (quote) {
      const string = splitInterpolated(code, at, quote);
      tokens.push(...string.tokens);
      at = string.end;
      continue;
    }

    CSHARP.lastIndex = at;
    const token = toToken(CSHARP.exec(code));
    if (isHole && depth === 0 && (token.text === '}' || token.text === ':')) break;
    if ('([{'.includes(token.text)) depth++;
    if (')]}'.includes(token.text)) depth--;
    tokens.push(token);
    at += token.text.length;
  }
  return { tokens, end: at };
}

/** Splits `$"text {code:format} text"`: the text and the format are string, the code is code. */
function splitInterpolated(code: string, start: number, quote: string): { tokens: Token[]; end: number } {
  const tokens: Token[] = [];
  const text = quote.includes('@') ? /(?:[^"{]|""|\{\{)*/y : /(?:\\.|[^"\\{\n]|\{\{)*/y;
  let from = start;
  let at = start + quote.length;
  for (;;) {
    text.lastIndex = at;
    at += text.exec(code)?.[0].length ?? 0;
    if (code[at] !== '{') {
      // The closing quote, or a string that never closes.
      at += code[at] === '"' ? 1 : 0;
      tokens.push({ kind: 'string', text: code.slice(from, at) });
      return { tokens, end: at };
    }

    at++;
    tokens.push({ kind: 'string', text: code.slice(from, at) });
    const hole = splitCSharp(code, at, true);
    tokens.push(...hole.tokens);
    from = at = hole.end;
  }
}

function withCSharpWords(tokens: Token[]): Token[] {
  const near = neighbours(tokens);
  /** `Order order`, `List<int> ids`, `string? name`, `int[] ids`: a name that follows its type. */
  const isDeclared = (i: number) => {
    const { before, isAttached, beforeThat } = near(i);
    if (before?.isWord) return BUILT_IN_TYPES.has(before.text) || !isKeyword(before.text);
    // `[]` and `[,]` end a type, but `[FromBody]` is an attribute with the type still to come.
    if (before?.text === ']') return beforeThat === '[' || beforeThat === ',';
    return before !== undefined && isAttached && '>?'.includes(before.text);
  };

  const isQuery = /\bfrom\s+\w+\s+in\b/.test(tokens.map((token) => token.text).join(''));
  const types = new Set<string>();
  const methods = new Set<string>();
  const members = new Set<string>();
  tokens.forEach(({ text, isWord }, i) => {
    if (!isWord) return;
    const { before, after } = near(i);
    if (before && TYPE_COMES_NEXT.has(before.text)) types.add(text);
    else if (isDeclared(i)) (after?.text === '(' ? methods : members).add(text);
  });

  return tokens.map((token, i) => (token.isWord ? { ...token, kind: kindOf(token.text, i) } : token));

  function kindOf(text: string, i: number): Kind | undefined {
    const { before, after, isCall, startsLine } = near(i);
    const isMember = before?.text === '.' || before?.text === '?.';
    if (!isMember && (KEYWORDS.has(text) || BUILT_IN_TYPES.has(text))) return 'keyword';
    const isName = BUILT_IN_TYPES.has(before?.text ?? '') || ['.', '=', ',', ')'].includes(after?.text ?? '');
    const isContextual = CONTEXTUAL_KEYWORDS.has(text) || (isQuery && QUERY_KEYWORDS.has(text));
    if (!isMember && isContextual && !isName) return 'keyword';

    const isPascal = /^\p{Lu}/u.test(text);
    if (!isMember && isPascal && before && TYPE_COMES_NEXT.has(before.text)) return 'type';
    if (isCall) {
      const isConstructor = before !== undefined && ACCESS.has(before.text);
      const isAttribute = before?.text === '[' && startsLine;
      return isPascal && !isMember && (isConstructor || isAttribute) ? 'type' : 'method';
    }
    if (isMember || !isPascal) return undefined;
    if (before?.text === 'using' || before?.text === 'namespace') return undefined;
    if (isDeclared(i)) return undefined;
    // `Meter Meter`: the first is the type, whatever the member is called.
    if (after?.isWord && !isKeyword(after.text)) return 'type';
    if (methods.has(text)) return 'method';
    if (members.has(text) && !types.has(text)) return undefined;
    // `Total = 5m`, `Count += 1` and `{ Count: > 1 }` set or read a member.
    if (after && (after.text === ':' || /^[^=!<>]?=$/.test(after.text))) return undefined;
    // `enum Status { New, Paid }`
    if (before && after && '{,'.includes(before.text) && ',}'.includes(after.text)) return undefined;
    return 'type';
  }
}

const isKeyword = (text: string) => KEYWORDS.has(text) || CONTEXTUAL_KEYWORDS.has(text);

/** Finds what stands around a token, leaving out spaces and comments. */
function neighbours(tokens: Token[]) {
  const isCode = (token: Token | undefined) => token?.kind !== 'comment' && token?.text.trim() !== '';
  return (i: number) => {
    const at = tokens.slice(0, i).findLastIndex(isCode);
    const rest = tokens
      .slice(i + 1, i + 40)
      .map((token) => token.text)
      .join('');
    return {
      before: tokens[at],
      after: tokens.slice(i + 1).find(isCode),
      /** Whether the token before `before` touches it, as in `string?` but not in `a ? b`. */
      isAttached: at > 0 && isCode(tokens[at - 1]),
      beforeThat: tokens[at - 1]?.text,
      startsLine: at === 0 || tokens[at - 1]?.text.includes('\n') === true,
      isCall: /^\s*\(|^<[\w\s,.<>?[\]]*>\(/.test(rest),
    };
  };
}

// SQL

const SQL_KEYWORDS = words(
  'all alter always and any as asc begin between by cascade case check commit committed concurrently conflict ' +
    'constraint create cross current default delete desc distinct do drop else end except exists explain false filter ' +
    'first following for foreign from full generated group having identity if in include index inner insert intersect ' +
    'into is isolation join key last lateral left level like limit lock materialized not nothing null nulls offset on ' +
    'only or order outer over partition preceding primary read recursive references repeatable returning right rollback ' +
    'row rows select serializable set share skip start table then transaction true truncate uncommitted union unique ' +
    'update using values view when where window with write',
);
const SQL_TYPES = words(
  'bigint bigserial boolean bytea char date decimal double int integer interval json jsonb numeric precision real serial ' +
    'smallint text time timestamp timestamptz uuid varchar',
);

const SQL =
  /(?<comment>--.*|\/\*[\s\S]*?\*\/)|(?<string>[eE]'(?:\\[\s\S]|[^'\\]|'')*'|'(?:[^']|'')*')|(?<number>\b\d+(?:\.\d+)?\b)|(?<word>[\p{L}_][\p{L}\d_]*)|(?<other>\s+|[\s\S])/uy;

function withSqlWords(tokens: Token[]): Token[] {
  return tokens.map((token, i) => {
    if (!token.isWord) return token;
    const text = token.text.toLowerCase();
    if (SQL_KEYWORDS.has(text)) return { ...token, kind: 'keyword' };
    if (SQL_TYPES.has(text)) return { ...token, kind: 'type' };
    return tokens[i + 1]?.text === '(' ? { ...token, kind: 'method' } : token;
  });
}

// Both

function split(code: string, pattern: RegExp): Token[] {
  const tokens: Token[] = [];
  for (let at = 0; at < code.length; ) {
    pattern.lastIndex = at;
    const token = toToken(pattern.exec(code));
    tokens.push(token);
    at += token.text.length;
  }
  return tokens;
}

function toToken(match: RegExpExecArray | null): Token {
  // The last alternative takes any character, so there is always a match.
  if (!match) throw new Error('The pattern left a character out.');
  const { comment, string, number, word } = match.groups ?? {};
  const [text] = match;
  if (word) return { text, isWord: true };
  return { text, kind: comment ? 'comment' : string ? 'string' : number ? 'number' : undefined };
}
