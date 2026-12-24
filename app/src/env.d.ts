/** The bank's JSON; the bank plugin in vite.config.ts provides it. */
declare module 'virtual:bank' {
  const roadmap: import('./bank').Roadmap;
  export default roadmap;
}
