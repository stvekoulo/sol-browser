// Module à part : Vite embarque un worker dès que le fichier qui le crée est chargé, même si la branche est morte.
export function warmGlass(finish: (warmed: boolean) => void) {
  const worker = new Worker(new URL('./warmGlassWorker.ts', import.meta.url), { type: 'module' });
  const end = (warmed: boolean) => {
    worker.terminate();
    finish(warmed);
  };
  worker.onmessage = event => end(!!event.data);
  worker.onerror = () => end(false);
}
