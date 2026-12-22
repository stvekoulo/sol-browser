(() => {
  const post = chrome.webview.postMessage.bind(chrome.webview);
  const PAUSE = 250;
  // Un défilement continue sur sa lancée : si Ctrl arrive entre-temps (Ctrl+R, Ctrl+Tab…), ce n'est pas un zoom. Jusqu'à une
  // vraie pause, la molette reste celle du défilement ; une page qui vient d'arriver ou de réapparaître part aussi de là.
  let rolling, turned = 0, last = 0;
  const arrive = () => { rolling = performance.now() + 450; };
  arrive();
  addEventListener('visibilitychange', arrive, true);
  addEventListener('wheel', event => {
    if (!event.isTrusted) return;
    const now = event.timeStamp;
    if (!event.ctrlKey || now - rolling < PAUSE) { rolling = Math.max(rolling, now); return; }
    if (!event.deltaY || Math.abs(event.deltaX) > Math.abs(event.deltaY)) return;
    // Pincement du pavé tactile : le moteur l'annonce comme « Ctrl + molette » (des crans entiers pour quelques pixels) et agrandit déjà la vue.
    if (Math.abs(event.deltaY) < Math.abs(event.wheelDeltaY) * .2) return;
    // Wait for canvas/editor handlers, including handlers registered on window, to cancel the gesture.
    setTimeout(() => {
      if (event.defaultPrevented) return;
      if (now - last > PAUSE || turned * event.wheelDeltaY < 0) turned = 0;
      last = now;
      turned += event.wheelDeltaY;
      if (Math.abs(turned) < 59) return; // un cran de souris vaut 120, divisé par le zoom (2 au plus) ; un pavé tactile l'atteint peu à peu
      post('sol.wheel:__SOL_WHEEL_KEY__:' + (turned > 0 ? 'in' : 'out'));
      turned = 0;
    }, 0);
  }, { capture: true, passive: true });
})();
