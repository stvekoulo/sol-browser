import { lazy, Suspense, type ComponentProps } from 'react';
import { useChromeGlass } from './useChromeGlass';

const Layer = lazy(() => import('@/components/liquid-glass/glass-layer').then(m => ({ default: m.GlassLayer })));
// La lentille des onglets de réglages reste un essai (`npm run preview:glass`) : chaque menu a son propre moteur web, et
// y charger le verre coûterait une surface graphique de plus par menu.
const Lens = import.meta.env.MODE === 'glass'
  ? lazy(() => import('@/components/liquid-glass/glass-lens').then(m => ({ default: m.GlassLens }))) : null;

// Un verre léger mais visible : bord net, reflet doux, ombre posée. Tout le dosage est ici (1 = l'effet d'origine).
const OPTICS = {
  light: 0.85, rim: 0.8, rimWidth: 0.85, bevel: 0.75, fresnel: 0.6, inner: 0.35, reflection: 0.65, caustic: 0.3,
  refraction: 0.8, dispersion: 0.06, mirror: 0.7, shadow: 0.55, saturation: 1.15,
  dark: { tint: 0.45 },
};

// Derrière le verre il n'y a que le fond de la coque : ne pas repeindre onglets et boutons à chaque image de l'animation.
const CONTENT = '.workspace-sidebar-content,.topbar,.workspace-page';

/** Verre d'un élément de la coque : premier enfant d'un hôte [data-glass-host], qui garde son aspect CSS en attendant. */
export function ChromeGlass({ tint = 0.42 }: { tint?: number }) {
  return useChromeGlass() && (
    <Suspense fallback={null}><Layer tint={tint} blur={3.5} pull={false} swell={false} except={CONTENT} optics={OPTICS} /></Suspense>
  );
}

export function GlassLens(props: ComponentProps<NonNullable<typeof Lens>>) {
  return Lens && <Suspense fallback={null}><Lens {...props} /></Suspense>;
}
