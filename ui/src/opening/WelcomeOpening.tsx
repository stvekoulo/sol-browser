import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/motion/button/base';
import { send } from '../bridge';
import { t } from '../i18n';
import { Icon } from '../Icons';
import logo from '../assets/logo.png';
import { startAura } from './aura';
import './opening.css';

/** Le dégradé vivant : toute la fenêtre pendant l'ouverture, puis le panneau gauche des étapes. */
export function OpeningWash() {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const aura = startAura(canvas.current!, { still: matchMedia('(prefers-reduced-motion: reduce)').matches, radius: 9 });
    return () => aura?.stop();
  }, []);
  return <div className="opening-wash" aria-hidden><canvas ref={canvas} /></div>;
}

/** Le logo passe, la phrase s'écrit lettre par lettre, la flèche arrive. Un clic mène tout de suite à la fin. */
export function WelcomeOpening({ held, onStart }: { held: boolean; onStart: () => void }) {
  const [settled, setSettled] = useState(false);
  const [leaving, setLeaving] = useState(false);
  const line = t('Un navigateur pour vous.', 'A browser for you.');
  // L'image est prête : la scène du bureau peut s'ouvrir sur elle.
  useEffect(() => {
    if (held) requestAnimationFrame(() => requestAnimationFrame(() => send({ type: 'welcome.opening' })));
  }, [held]);
  const start = () => {
    if (leaving) return;
    setLeaving(true);
    setTimeout(onStart, matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 260);
  };
  let letter = 0;
  return (
    <section className={`opening${held ? ' held' : ''}${settled ? ' settled' : ''}${leaving ? ' leaving' : ''}`} onPointerDown={() => setSettled(true)}>
      <img className="opening-logo" src={logo} alt="" draggable={false} />
      <h1 aria-label={line}>
        {line.split(' ').map((word, i) => (
          <span key={i} className="opening-word" aria-hidden>
            {[...word].map((char, j) => <span key={j} className="opening-letter" style={{ animationDelay: `${2050 + 40 * letter++}ms` }}>{char}</span>)}
          </span>
        ))}
      </h1>
      <Button variant="ghost" size="sm" pressScale={0.96} className="opening-go" autoFocus aria-label={t('Commencer la configuration', 'Start setup')} onClick={start}>
        <Icon d="M3 8h10M9 4l4 4-4 4" size={16} />
      </Button>
    </section>
  );
}
