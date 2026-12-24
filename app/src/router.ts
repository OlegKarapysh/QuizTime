import type { Roadmap, RoadmapNode } from './bank';

export type Route = { view: 'roadmap' } | { view: 'node'; node: RoadmapNode } | { view: 'not-found' };

/** Other sites link to these addresses (docs/PLAN.md), so they must never change. */
export function nodeLink(roadmap: Roadmap, nodeId: string): string {
  return `${roadmapLink(roadmap)}/${nodeId}`;
}

export function roadmapLink(roadmap: Roadmap): string {
  return `#/${roadmap.id}`;
}

export function parseRoute(hash: string, roadmap: Roadmap): Route {
  const path = hash.replace(/\/$/, '');
  if (path === '' || path === '#' || path === roadmapLink(roadmap)) return { view: 'roadmap' };

  // Ids are lowercase kebab-case, so a link never needs decoding.
  const node = roadmap.nodes.find(({ id }) => path === nodeLink(roadmap, id));
  return node ? { view: 'node', node } : { view: 'not-found' };
}
