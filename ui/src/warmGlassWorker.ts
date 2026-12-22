// Populate the browser's shader cache off the UI thread. No rendering or shader changes.
import source from './components/liquid-glass/engine.ts?raw';

async function warm() {
  const gl = new OffscreenCanvas(1, 1).getContext('webgl2', {
    alpha: true, premultipliedAlpha: true, antialias: false, depth: false, stencil: false,
  });
  // Sans compilation en parallèle, demander le résultat figerait tout l'affichage plusieurs secondes : pas de verre.
  const parallel = gl?.getExtension('KHR_parallel_shader_compile');
  if (!gl || !parallel) return false;
  const program = gl.createProgram();
  if (!program) return false;
  for (const [name, type] of [['VERTEX', gl.VERTEX_SHADER], ['FRAGMENT', gl.FRAGMENT_SHADER]] as const) {
    const marker = 'const ' + name + ' = `';
    const start = source.indexOf(marker);
    if (start < 0) return false;
    const offset = start + marker.length;
    const shader = gl.createShader(type);
    if (!shader) return false;
    gl.shaderSource(shader, source.slice(offset, source.indexOf('`', offset)).replaceAll('\r\n', '\n'));
    gl.compileShader(shader);
    gl.attachShader(program, shader);
    gl.deleteShader(shader);
  }
  gl.linkProgram(program);
  gl.flush();
  // Attendre sans interroger le résultat : la question elle-même bloquerait le processus graphique.
  while (!gl.getProgramParameter(program, parallel.COMPLETION_STATUS_KHR)) {
    if (gl.isContextLost()) return false;
    await new Promise(resolve => setTimeout(resolve, 60));
  }
  const linked = gl.getProgramParameter(program, gl.LINK_STATUS) as boolean;
  gl.deleteProgram(program);
  return linked;
}

warm().catch(() => false).then(linked => self.postMessage(linked));
