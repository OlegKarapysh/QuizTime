/** The bank's JSON for this build's mode; the bank plugin in vite.config.ts provides it. */
declare module 'virtual:bank' {
  const roadmap: import('./bank').Roadmap;
  export default roadmap;
}
