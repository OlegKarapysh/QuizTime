import type { Roadmap } from './bank';
import { h } from './dom';
import type { Random } from './quiz';
import type { ResultStore } from './results';
import { nodeLink, parseRoute, type Route, roadmapLink } from './router';
import { nodePage } from './views/node';
import { roadmapPage } from './views/roadmap';

export interface AppOptions {
  roadmap: Roadmap;
  root: HTMLElement;
  store: ResultStore;
  random?: Random;
}

/** Shows the page for the current address and follows it as it changes. Returns a function that stops that. */
export function startApp({ roadmap, root, store, random = Math.random }: AppOptions): () => void {
  let route = parseRoute(location.hash, roadmap);
  show();

  function onHashChange(): void {
    const previous = route;
    route = parseRoute(location.hash, roadmap);
    show();

    // A new page starts at its heading, as after a page load. Going back to the roadmap returns to the node left behind.
    const left = previous.view === 'node' && route.view === 'roadmap' ? previous.node : undefined;
    const link = left && root.querySelector<HTMLElement>(`main a[href="${nodeLink(roadmap, left.id)}"]`);
    if (!link) scrollTo(0, 0);
    (link ?? root.querySelector<HTMLElement>('h1'))?.focus();
  }

  function show(): void {
    document.title = titleOf(route, roadmap);
    root.replaceChildren(
      h('header', {}, h('a', { href: roadmapLink(roadmap) }, 'QuizTime')),
      ...(roadmap.preview
        ? [
            h(
              'p',
              { class: 'preview' },
              h('strong', {}, 'Local preview.'),
              ' It includes questions that are not reviewed yet.',
            ),
          ]
        : []),
      pageOf(route),
      h('footer', {}, h('p', {}, 'Your results stay in this browser. Nothing is sent anywhere.')),
    );
  }

  function pageOf(route: Route): HTMLElement {
    switch (route.view) {
      case 'roadmap':
        return roadmapPage(roadmap, store);
      case 'node':
        return nodePage(roadmap, route.node, store, random);
      case 'not-found':
        return h(
          'main',
          {},
          h('h1', { tabindex: '-1' }, 'Nothing here'),
          h(
            'p',
            {},
            'This address is not on the roadmap. ',
            h('a', { href: roadmapLink(roadmap) }, 'Go to the roadmap'),
          ),
        );
    }
  }

  addEventListener('hashchange', onHashChange);
  return () => removeEventListener('hashchange', onHashChange);
}

function titleOf(route: Route, roadmap: Roadmap): string {
  switch (route.view) {
    case 'roadmap':
      return `${roadmap.title} · QuizTime`;
    case 'node':
      return `${route.node.title} · QuizTime`;
    case 'not-found':
      return 'Nothing here · QuizTime';
  }
}
