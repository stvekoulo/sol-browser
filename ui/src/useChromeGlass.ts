import { useSyncExternalStore } from 'react';

let ready = false;
let started = false;
let moving = false;
const listeners = new Set<() => void>();

function subscribe(listener: () => void) {
  listeners.add(listener);
  if (!started && wanted()) {
    started = true;
    // Leave the first two frames to the shell and its native layout handshake.
    requestAnimationFrame(() => requestAnimationFrame(() => {
      const finish = (built: boolean) => {
        ready = built; // sinon la coque garde son aspect CSS
        listeners.forEach(notify => notify());
      };
      import('./components/liquid-glass/engine').then(m => m.prepareGlassEngine()).then(finish, () => finish(false));
    }));
  }
  return () => { listeners.delete(listener); };
}

// La coque seulement, et jamais contre un réglage d'accessibilité de Windows.
const wanted = () => import.meta.env.MODE === 'glass'
  || (document.body.classList.contains('shell-body') && !matchMedia('(forced-colors:active),(prefers-reduced-transparency:reduce)').matches);

// Le verre se redessinerait à chaque image du volet latéral et le ferait saccader : son aspect CSS prend le relais.
let settle = 0;
export function chromeMoving(on: boolean) {
  clearTimeout(settle);
  const set = () => {
    if (moving === on) return;
    moving = on;
    if (ready) listeners.forEach(notify => notify());
  };
  if (on) set();
  else settle = window.setTimeout(set, 90);
}

export function useChromeGlass() {
  return useSyncExternalStore(subscribe, () => ready && !moving);
}
