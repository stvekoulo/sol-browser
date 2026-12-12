// Populate the browser's shader cache off the UI thread. No rendering or shader changes.
import source from './components/liquid-glass/engine.ts?raw';

function warm() {
  const gl = new OffscreenCanvas(1, 1).getContext('webgl2', {
    alpha: true, premultipliedAlpha: true, antialias: false, depth: false, stencil: false,
  });
  if (!gl) return;
  const program = gl.createProgram();
  if (!program) return;
  for (const [name, type] of [['VERTEX', gl.VERTEX_SHADER], ['FRAGMENT', gl.FRAGMENT_SHADER]] as const) {
    const marker = 'const ' + name + ' = `';
    const start = source.indexOf(marker);
    if (start < 0) return;
    const offset = start + marker.length;
    const shader = gl.createShader(type);
    if (!shader) return;
    gl.shaderSource(shader, source.slice(offset, source.indexOf('`', offset)).replaceAll('\r\n', '\n'));
    gl.compileShader(shader);
    gl.attachShader(program, shader);
    gl.deleteShader(shader);
  }
  gl.linkProgram(program);
  gl.getProgramParameter(program, gl.LINK_STATUS);
  gl.deleteProgram(program);
}

try { warm(); } finally { self.postMessage('done'); }
