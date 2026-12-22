// Le repère de sélection (fields.css) n'apparaît qu'après une touche de déplacement, et disparaît au premier clic.
const moves = new Set(['Tab', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'PageUp', 'PageDown']);
const root = document.documentElement;
const hide = () => delete root.dataset.keyboard;

window.addEventListener('keydown', event => { if (moves.has(event.key)) root.dataset.keyboard = ''; }, true);
window.addEventListener('pointerdown', hide, true);
// Sans capture : seule la fenêtre qui perd la main compte, pas chaque champ quitté.
window.addEventListener('blur', hide);
