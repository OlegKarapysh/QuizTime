import { readFileSync } from 'node:fs';
import { defineConfig, type Plugin } from 'vite';

/** The project's address on GitHub Pages: https://<owner>.github.io/QuizTime/. */
const BASE = '/QuizTime/';

export default defineConfig(({ mode }) => {
  const isPreview = mode === 'preview';
  return {
    base: BASE,
    plugins: [bank(isPreview), contentSecurityPolicy()],
    // Apart from dist/, the only folder pages.yml deploys.
    build: { outDir: isPreview ? 'dist-preview' : 'dist' },
  };
});

/**
 * Provides `virtual:bank`: the JSON from tools/build-app-data, built into the bundle, so the page and its questions
 * always come from the same deploy. A production build refuses a preview's questions.
 */
function bank(isPreview: boolean): Plugin {
  const file = new URL(`./data/${isPreview ? 'preview' : 'reviewed'}/dotnet-developer.json`, import.meta.url);
  const command = `tools/build-app-data${isPreview ? ' --preview' : ''}`;
  return {
    name: 'bank',
    resolveId: (id) => (id === 'virtual:bank' ? '\0virtual:bank' : undefined),
    load(id) {
      if (id !== '\0virtual:bank') return undefined;
      let json: string;
      try {
        json = readFileSync(file, 'utf8');
      } catch {
        return this.error(`The app has no questions to build with. Run ${command} first.`);
      }
      checkPool(json, isPreview);
      return `export default JSON.parse(${JSON.stringify(json)});`;
    },
  };
}

/** Throws unless the file says it was built for this kind of build: only reviewed questions may be deployed. */
export function checkPool(json: string, isPreview: boolean): void {
  const { preview } = JSON.parse(json) as { preview?: unknown };
  if (preview !== isPreview) throw new Error(`Expected questions with "preview": ${isPreview}, but got ${preview}.`);
}

/**
 * Makes the browser enforce what the app promises: it talks to no other site (nor to its own, once loaded), and text is
 * never parsed as HTML. Builds only, because Vite's dev server needs inline styles and a socket.
 */
function contentSecurityPolicy(): Plugin {
  const policy = [
    "default-src 'none'",
    "script-src 'self'",
    "style-src 'self'",
    "img-src 'self'",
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
