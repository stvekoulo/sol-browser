// Dégradé vivant de l'ouverture : des taches de couleur qui dérivent sur un indigo. Les positions ne dépendent que de
// l'heure : la scène posée sur le bureau et l'accueil dans la fenêtre dessinent donc la même image au même instant.

type Rgb = [number, number, number];
const rgb = (hex: number): Rgb => [(hex >> 16) / 255, ((hex >> 8) & 255) / 255, (hex & 255) / 255];

// Pour chaque tache : sa couleur dans la goutte puis dans la fenêtre, sa taille, et sa dérive (vitesse et départ en x puis en y).
const spots = [
  { drop: rgb(0x6fa8f2), open: rgb(0x68a2f2), size: .5, drift: [.21, 0, .16, 1.1] },
  { drop: rgb(0xb4d9e8), open: rgb(0x5f92ee), size: .42, drift: [.13, 2.4, .23, 4.2] },
  { drop: rgb(0x3a30cf), open: rgb(0x2a1fd0), size: .46, drift: [.17, 4.4, .12, 2.9] },
  { drop: rgb(0x5b86f2), open: rgb(0x3125cb), size: .4, drift: [.11, 1.3, .19, .4] },
  { drop: rgb(0x84bdf0), open: rgb(0x8583f3), size: .34, drift: [.15, 5.3, .14, 3.6] },
  { drop: rgb(0x4a6cee), open: rgb(0x4f4aea), size: .5, drift: [.1, 3.1, .17, 5.6] },
];
const dropBase = rgb(0x5a82f0), openBase = rgb(0x4d47e8);
const mix = (from: number, to: number, share: number) => from + (to - from) * share;

const vertex = 'attribute vec2 p; void main() { gl_Position = vec4(p, 0., 1.); }';
const fragment = `precision highp float;
uniform vec2 area, at[6];
uniform vec3 tint[6], base;
uniform float size[6], radius, turn;
void main() {
  vec2 p = (gl_FragCoord.xy - .5 * area) / area.y;
  vec3 sum = base * .3;
  float total = .3;
  for (int i = 0; i < 6; i++) {
    vec2 d = (p - at[i]) / size[i];
    float weight = exp(-2.4 * dot(d, d));
    sum += tint[i] * weight;
    total += weight;
  }
  float angle = atan(p.y, p.x);
  float edge = radius * (1. + .09 * sin(2. * angle + turn) + .07 * sin(3. * angle - 1.4 * turn));
  float cover = 1. - smoothstep(edge * .58, edge * 1.16, length(p));
  float grain = fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453) - .5;
  gl_FragColor = vec4((sum / total + grain * .012) * cover, cover);
}`;

function program(gl: WebGLRenderingContext) {
  const linked = gl.createProgram();
  for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]] as const) {
    const shader = gl.createShader(type)!;
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    gl.attachShader(linked, shader);
  }
  gl.linkProgram(linked);
  if (!gl.getProgramParameter(linked, gl.LINK_STATUS)) return null;
  gl.useProgram(linked);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  const corner = gl.getAttribLocation(linked, 'p');
  gl.enableVertexAttribArray(corner);
  gl.vertexAttribPointer(corner, 2, gl.FLOAT, false, 0, 0);
  return linked;
}

/** Rayon de la goutte et part d'ouverture, de 0 (la goutte) à 1 (toute la surface). Unité : la hauteur de la surface. */
export type Aura = { radius: number; open: number; stop: () => void };

/** Peint la surface jusqu'à l'arrêt. Null sans WebGL : le fond CSS de la surface reste alors visible. */
export function startAura(canvas: HTMLCanvasElement, { open = 1, radius = .2, still = false } = {}): Aura | null {
  const gl = canvas.getContext('webgl', { alpha: true, antialias: false, powerPreference: 'low-power' });
  const linked = gl && program(gl);
  if (!gl || !linked) return null;
  const place = (name: string) => gl.getUniformLocation(linked, name);
  const at = place('at'), tint = place('tint'), base = place('base'), size = place('size');
  const area = place('area'), edge = place('radius'), turn = place('turn');
  const state: Aura = { radius, open, stop: () => { stopped = true; cancelAnimationFrame(frame); watcher.disconnect(); } };
  let frame = 0, stopped = false;

  const paint = () => {
    // Demi-résolution : l'image n'a aucun détail fin, et une petite carte graphique la garde fluide.
    const width = Math.max(1, Math.round(canvas.clientWidth / 2)), height = Math.max(1, Math.round(canvas.clientHeight / 2));
    if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; }
    gl.viewport(0, 0, width, height);
    const seconds = still ? 0 : Date.now() / 1000, half = width / height / 2, share = state.open, r = state.radius;
    gl.uniform2f(area, width, height);
    gl.uniform1f(turn, seconds * 1.7 % (Math.PI * 20));
    gl.uniform1f(edge, r);
    gl.uniform3fv(base, dropBase.map((c, i) => mix(c, openBase[i], share)));
    gl.uniform3fv(tint, spots.flatMap(s => s.drop.map((c, i) => mix(c, s.open[i], share))));
    gl.uniform1fv(size, spots.map(s => mix(r * 1.05, s.size, share)));
    gl.uniform2fv(at, spots.flatMap(({ drift: [fx, px, fy, py] }) => [
      mix(r * .72 * Math.sin(seconds * fx * 9 + px), half * 1.05 * Math.sin(seconds * fx + px), share),
      mix(r * .72 * Math.cos(seconds * fy * 9 + py), .56 * Math.cos(seconds * fy + py), share),
    ]));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  };
  const loop = () => { if (stopped) return; paint(); frame = requestAnimationFrame(loop); };
  const watcher = new ResizeObserver(() => { if (still) paint(); });
  watcher.observe(canvas);
  if (still) paint(); else loop();
  return state;
}
