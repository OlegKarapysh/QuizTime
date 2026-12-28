import { readFileSync } from 'node:fs';
import { defineConfig, type Plugin } from 'vite';

/** The project's address on GitHub Pages: https://<owner>.github.io/QuizTime/. */
const BASE = '/QuizTime/';

export default defineConfig({ base: BASE, plugins: [bank(), contentSecurityPolicy()] });

/**
 * Provides `virtual:bank`: the JSON from tools/build-app-data, built into the bundle, so the page and its questions
 * always come from the same deploy.
 */
function bank(): Plugin {
  return {
    name: 'bank',
    resolveId: (id) => (id === 'virtual:bank' ? '\0virtual:bank' : undefined),
    load(id) {
      if (id !== '\0virtual:bank') return undefined;
      try {
        const json = readFileSync(new URL('./data/dotnet-developer.json', import.meta.url), 'utf8');
        return `export default JSON.parse(${JSON.stringify(json)});`;
      } catch {
        return this.error('The app has no questions to build with. Run tools/build-app-data first.');
      }
    },
  };
}

/**
 * Makes the browser enforce what the app promises: it talks to no other site (nor to its own, once loaded), and text is
 * never parsed as HTML. The fonts and the icon come from its own address. Builds only, because Vite's dev server needs
 * inline styles and a socket.
 */
function contentSecurityPolicy(): Plugin {
  const policy = [
    "default-src 'none'",
    "script-src 'self'",
    "style-src 'self'",
    "img-src 'self'",
    "font-src 'self'",
    "base-uri 'none'",
    "form-action 'none'",
    "require-trusted-types-for 'script'",
  ].join('; ');
  return {
    name: 'content-security-policy',
    apply: 'build',
    transformIndexHtml: () => [
      { tag: 'meta', attrs: { 'http-equiv': 'Content-Security-Policy', content: policy }, injectTo: 'head-prepend' },
    ],
  };
}
