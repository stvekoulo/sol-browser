import { startAura } from './aura';
import swellUrl from '../assets/opening-swell.ogg';
import bloomUrl from '../assets/opening-bloom.ogg';

// Premier lancement : sur le bureau assombri par l'hôte, une goutte de couleur vit au centre pendant que Sol se prépare dessous,
// puis elle s'ouvre à la taille exacte de la fenêtre et lui laisse la place.
type Order = { opening: 'place'; x: number; y: number; width: number; height: number; radius: number } | { opening: 'open' | 'leave' };
type Host = { postMessage(word: string): void; addEventListener(type: 'message', heard: (event: MessageEvent<Order>) => void): void };
const host = (window as unknown as { chrome?: { webview?: Host } }).chrome?.webview;
const say = (word: string) => host?.postMessage(word);
const root = document.documentElement;
const drop = .18, wide = 2.1; // rayon de la goutte, puis rayon qui couvre toute la fenêtre
let shortest = 3400, begun = 0, asked = false, opening = false;

const swell = new Audio(swellUrl), bloom = new Audio(bloomUrl);
swell.volume = bloom.volume = .45;
bloom.onended = () => say('silent');
// L'hôte lance le son lui-même : le moteur refuse sinon tout son avant un premier clic.
Object.assign(window, { solSound: () => void swell.play().catch(() => {}) });

const aura = startAura(document.querySelector<HTMLCanvasElement>('#aura')!, { open: 0, radius: drop });

function hush() {
  const fade = setInterval(() => { swell.volume = Math.max(0, swell.volume - .03); if (!swell.volume) { clearInterval(fade); swell.pause(); } }, 50);
}

function open() {
  if (opening || !aura) return;
  const wait = begun + shortest - performance.now();
  if (!begun || wait > 0) { setTimeout(open, begun ? wait : 50); return; }
  opening = true;
  root.classList.add('opening');
  void bloom.play().then(hush, () => say('silent'));
  const start = performance.now();
  const step = (now: number) => {
    const grown = Math.min(1, Math.max(0, now - start) / 460), settled = Math.min(1, Math.max(0, now - start) / 680);
    aura.radius = drop + (wide - drop) * grown ** 3;
    aura.open = settled * settled * (3 - 2 * settled);
    if (settled < 1) { requestAnimationFrame(step); return; }
    say('opened');
  };
  requestAnimationFrame(step);
}

host?.addEventListener('message', ({ data: order }) => {
  if (order.opening === 'place') {
    // L'hôte compte en pixels de l'écran ; les coins, eux, suivent déjà l'échelle de Windows.
    for (const [name, value] of [['--x', order.x], ['--y', order.y], ['--w', order.width], ['--h', order.height]] as const)
      root.style.setProperty(name, `${value / devicePixelRatio}px`);
    root.style.setProperty('--r', `${order.radius}px`);
    requestAnimationFrame(() => requestAnimationFrame(() => { begun = performance.now(); root.classList.add('live'); say('live'); }));
  } else if (order.opening === 'open') { asked = true; open(); }
  else aura?.stop();
});

// Un clic ou Échap : l'attente s'arrête dès que Sol est prêt.
const hurry = () => { shortest = 0; if (asked) open(); };
addEventListener('pointerdown', hurry);
addEventListener('keydown', event => { if (event.key === 'Escape') hurry(); });
say(aura ? 'ready' : 'failed');
