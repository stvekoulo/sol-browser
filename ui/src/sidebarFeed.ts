import { useSyncExternalStore } from 'react';
import { webview, type HostEvent, type State } from './bridge';

// La barre latérale ne s'affiche qu'après un premier message de Sol, et React la débranche tant qu'elle est masquée :
// un message reçu à ces moments-là serait perdu, or Sol n'envoie chaque icône d'onglet qu'une fois (on ne voyait alors
// que des lettres). Ce module écoute dès le chargement de la page, avant tout composant, et garde le dernier état.
type Icons = Record<string, string | null | undefined>;

let feed: { state: State | null; icons: Icons } = { state: null, icons: {} };
const listeners = new Set<() => void>();
const publish = (next: typeof feed) => { feed = next; listeners.forEach(listener => listener()); };

webview?.addEventListener('message', (e: MessageEvent) => {
  const data = e.data as (HostEvent & Partial<State>) | null;
  if (!data) return;
  if (data.event === 'favicon' && data.id) publish({ ...feed, icons: { ...feed.icons, [data.id]: data.data } });
  else if (typeof data.event !== 'string' && Array.isArray(data.tabs)) {
    // Les icônes des onglets fermés s'en vont avec eux.
    const open = new Set(data.tabs.map(tab => tab.id));
    const icons = Object.keys(feed.icons).every(id => open.has(id)) ? feed.icons
      : Object.fromEntries(Object.entries(feed.icons).filter(([id]) => open.has(id)));
    publish({ state: data as State, icons });
  }
});

const subscribe = (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener); }; };

/** Dernier état de la fenêtre et icônes des onglets, même reçus avant l'affichage de la barre. */
export const useSidebarFeed = () => useSyncExternalStore(subscribe, () => feed);
