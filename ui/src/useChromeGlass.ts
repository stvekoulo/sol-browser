import { useSyncExternalStore } from 'react';

let ready = false;
let started = false;
const listeners = new Set<() => void>();

function subscribe(listener: () => void) {
  listeners.add(listener);
  if (!started && import.meta.env.MODE === 'glass') {
    started = true;
    // Leave the first two frames to the shell and its native layout handshake.
    requestAnimationFrame(() => requestAnimationFrame(() => {
      const finish = () => {
        ready = true;
        listeners.forEach(notify => notify());
      };
      try {
        const worker = new Worker(new URL('./warmGlassWorker.ts', import.meta.url), { type: 'module' });
        worker.onmessage = worker.onerror = () => {
          worker.terminate();
          finish();
        };
      } catch { finish(); }
    }));
  }
  return () => { listeners.delete(listener); };
}

export function useChromeGlass() {
  return useSyncExternalStore(subscribe, () => ready);
}
