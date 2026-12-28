// @vitest-environment jsdom
import { describe, expect, it } from 'vitest';
import { highlight } from './highlight';

/** What each coloured piece became, as "kind:text". */
function colours(lang: string, code: string): string[] {
  const box = document.createElement('div');
  box.append(...highlight(lang, code));
  expect(box.textContent).toBe(code);
  return [...box.querySelectorAll('span')].map((span) => `${span.className.replace('tok-', '')}:${span.textContent}`);
}

describe('C#', () => {
  const csharp = (code: string) => colours('csharp', code);

  it('tells types, methods and names apart by what stands around them', () => {
    expect(csharp('Order order = Orders.Find(id).Latest;')).toEqual(['type:Order', 'type:Orders', 'method:Find']);
    expect(csharp('var all = new List<Order>(10);')).toEqual([
      'keyword:var',
      'keyword:new',
      'type:List',
      'type:Order',
      'number:10',
    ]);
    expect(csharp('await http.GetAsync<Rate>(url)')).toEqual(['keyword:await', 'method:GetAsync', 'type:Rate']);
  });

  it('leaves declared members plain, also where they are used', () => {
    expect(
      csharp('class Cart { public Money Total { get; set; } void Clear() { Total = 0m; Total.Reset(); } }'),
    ).toEqual([
      'keyword:class',
      'type:Cart',
      'keyword:public',
      'type:Money',
      'keyword:get',
      'keyword:set',
      'keyword:void',
      'method:Clear',
      'number:0m',
      'method:Reset',
    ]);
    expect(csharp('enum Status { New, Paid }')).toEqual(['keyword:enum', 'type:Status']);
  });

  it('takes a constructor and an attribute for types, and a method without a call for a method', () => {
    expect(csharp('public View(Feed feed) { feed.Changed += OnChange; }\nvoid OnChange() { }')).toEqual([
      'keyword:public',
      'type:View',
      'type:Feed',
      'method:OnChange',
      'keyword:void',
      'method:OnChange',
    ]);
    expect(csharp('[Route("orders")]')).toEqual(['type:Route', 'string:"orders"']);
  });

  it('tells an attribute from an array before a name', () => {
    expect(csharp('IResult Create([FromBody] Order order) { Order saved = order; }')).toEqual([
      'type:IResult',
      'method:Create',
      'type:FromBody',
      'type:Order',
      'type:Order',
    ]);
    expect(csharp('int[] Ids; Order[,] Grid;')).toEqual(['keyword:int', 'type:Order']);
  });

  it('colours a type also where a member has the same name', () => {
    expect(csharp('static readonly Meter Meter = new("Shop"); void Add() { Meter.Reset(); }')).toEqual([
      'keyword:static',
      'keyword:readonly',
      'type:Meter',
      'keyword:new',
      'string:"Shop"',
      'keyword:void',
      'method:Add',
      'method:Reset',
    ]);
  });

  it('knows the words of a query, but only in a query', () => {
    expect(csharp('from o in orders orderby o.Id descending select o')).toEqual([
      'keyword:from',
      'keyword:in',
      'keyword:orderby',
      'keyword:descending',
      'keyword:select',
    ]);
    expect(csharp('var from = group.By(on);')).toEqual(['keyword:var', 'method:By']);
  });

  it('tells a nullable type from a condition', () => {
    expect(csharp('Order? Draft;')).toEqual(['type:Order']);
    expect(csharp('ok ? Results.Ok() : Results.Empty')).toEqual(['type:Results', 'method:Ok', 'type:Results']);
  });

  it('uses contextual keywords as names where they are names', () => {
    expect(csharp('var record = set.Count;')).toEqual(['keyword:var']);
    expect(csharp('order with { }')).toEqual(['keyword:with']);
    expect(csharp('x is not null')).toEqual(['keyword:is', 'keyword:not', 'keyword:null']);
  });

  it('reads the code inside an interpolated string, and its format as text', () => {
    expect(csharp('$"Total: {await Sum(a, "x"):N2} {{kept}} {b}!"')).toEqual([
      'string:$"Total: {',
      'keyword:await',
      'method:Sum',
      'string:"x"',
      'string::N2} {{kept}} {',
      'string:}!"',
    ]);
  });

  it.each([['"a \\" // b"'], ['@"C:\\"'], ['"""\n  a "quoted" // word\n  """'], ["'\\''"], ['$""']])(
    'keeps the string %s in one piece',
    (text) => {
      expect(csharp(`${text};`)).toEqual([`string:${text}`]);
    },
  );

  it('reads comments and numbers', () => {
    expect(csharp('1_000 0xFF 1.5e3 10m // "no string" 1\n/* 2\n3 */ 4')).toEqual([
      'number:1_000',
      'number:0xFF',
      'number:1.5e3',
      'number:10m',
      'comment:// "no string" 1',
      'comment:/* 2\n3 */',
      'number:4',
    ]);
  });

  it.each(['"never closed', '$"never {closed', '$"{', '/* never closed', "'", '}', ''])(
    'keeps every character of broken code: %s',
    (code) => {
      csharp(code);
    },
  );
});

it('reads SQL, whatever the case', () => {
  expect(colours('sql', "select count(*) FROM orders -- all\nWHERE at > '2026-01-01' LIMIT 10")).toEqual([
    'keyword:select',
    'method:count',
    'keyword:FROM',
    'comment:-- all',
    'keyword:WHERE',
    "string:'2026-01-01'",
    'keyword:LIMIT',
    'number:10',
  ]);
  expect(colours('sql', 'CREATE TABLE orders (id bigint)')).toEqual(['keyword:CREATE', 'keyword:TABLE', 'type:bigint']);
});

it('reads the parts of SQL that only PostgreSQL has', () => {
  expect(colours('sql', "SELECT E'it\\'s' AS note")).toEqual(['keyword:SELECT', "string:E'it\\'s'", 'keyword:AS']);
  expect(colours('sql', 'BEGIN ISOLATION LEVEL REPEATABLE READ')).toEqual([
    'keyword:BEGIN',
    'keyword:ISOLATION',
    'keyword:LEVEL',
    'keyword:REPEATABLE',
    'keyword:READ',
  ]);
});

it('leaves other languages as they are', () => {
  expect(colours('json', '{ "id": 1 }')).toEqual([]);
});
