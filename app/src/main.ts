import roadmap from 'virtual:bank';
import { startApp } from './app';
import { ResultStore } from './results';

const root = document.getElementById('app');
if (root) startApp({ roadmap, root, store: new ResultStore(roadmap.id, () => localStorage) });
