import { describe, expect, it } from 'vitest';
import { roadmap } from './fixtures';
import { nodeLink, parseRoute, roadmapLink } from './router';

describe('parseRoute', () => {
  it.each(['', '#', '#/', '#/dotnet-developer', '#/dotnet-developer/'])('shows the roadmap for "%s"', (hash) => {
    expect(parseRoute(hash, roadmap)).toEqual({ view: 'roadmap' });
  });

  it.each(['#/dotnet-developer/shop', '#/dotnet-developer/shop/'])('shows the node for "%s"', (hash) => {
    expect(parseRoute(hash, roadmap)).toEqual({ view: 'node', node: roadmap.nodes[1] });
  });

  it.each([
    '#/dotnet-developer/nope',
    '#/other-roadmap/shop',
    '#/other-roadmap',
    '#/dotnet-developer/shop/extra',
    '#shop',
    '#/dotnet-developer/%',
    '#/dotnet-developer/__proto__',
  ])('finds nothing for "%s"', (hash) => {
    expect(parseRoute(hash, roadmap)).toEqual({ view: 'not-found' });
  });
});

it('links to nodes with the stable address from docs/PLAN.md', () => {
  expect(nodeLink(roadmap, 'middlewares')).toBe('#/dotnet-developer/middlewares');
  expect(roadmapLink(roadmap)).toBe('#/dotnet-developer');
});
