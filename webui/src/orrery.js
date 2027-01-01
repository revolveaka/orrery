// The System Orrery: the PC at the centre, ten live nodes around it, one draw call per kind of thing.
import { WebGLRenderer, Scene, PerspectiveCamera, Group, Points, LineSegments, LineLoop, Sprite, SpriteMaterial, BufferGeometry, BufferAttribute, ShaderMaterial, LineBasicMaterial, CanvasTexture, AdditiveBlending, Vector3, Color, MathUtils } from 'three';

export const NODES = [
  ['cpu', 'CPU'], ['gpu', 'GPU'], ['gaming', 'Gaming'], ['ram', 'RAM'], ['background', 'Background'],
  ['storage', 'Storage'], ['health', 'Health'], ['startup', 'Startup'], ['windows', 'Windows'], ['network', 'Network']
];
// hand-placed: x, y, z, size. Irregular on purpose, so it reads as a star chart and not a clock face.
const POS = { cpu: [-2.75, 1.75, .5, 1.1], gpu: [2.6, 1.95, -.3, 1.1], gaming: [-.1, 2.75, -1.1, .85], ram: [-4.05, -.15, -.7, 1], background: [-1.5, -1.3, 1, .75], storage: [-3.05, -2.4, -.9, .95], health: [.2, -2.6, .3, .75], startup: [1.75, -1.2, 1.1, .75], windows: [4, -.3, .2, 1], network: [3, -2.35, -.8, .95] };
const LINKS = [['cpu', 'ram'], ['cpu', 'gaming'], ['gpu', 'gaming'], ['gpu', 'windows'], ['ram', 'background'], ['background', 'storage'], ['storage', 'health'], ['health', 'network'], ['startup', 'windows'], ['startup', 'health'], ['windows', 'network'], ['background', 'health'], ['cpu', 'background'], ['gpu', 'startup']];
export const COLORS = { normal: '#4fe0f2', optimized: '#5fe39a', warn: '#ffb84d', critical: '#ff5a5a' };

function rng(s) { return () => (s = (s * 16807) % 2147483647) / 2147483647; }
function glow(size, stops) { const c = document.createElement('canvas'); c.width = c.height = size; const g = c.getContext('2d'), r = g.createRadialGradient(size / 2, size / 2, 0, size / 2, size / 2, size / 2); stops.forEach(([o, a]) => r.addColorStop(o, `rgba(255,255,255,${a})`)); g.fillStyle = r; g.fillRect(0, 0, size, size); return new CanvasTexture(c); }

export class Orrery {
  constructor(canvas, labels, { onSelect, onHover }) {
    this.canvas = canvas; this.labels = labels; this.onSelect = onSelect; this.onHover = onHover; this.motion = 'full'; this.active = false; this.load = {}; this.status = {}; this.sel = null; this.hov = null; this.scan = null; this.t = 0; this.px = 0; this.py = 0; this.tx = 0; this.ty = 0; this.zoom = 0; this.energy = 0;
    this.r = new WebGLRenderer({ canvas, antialias: true, alpha: true, powerPreference: 'low-power' }); this.r.setPixelRatio(Math.min(devicePixelRatio, 1.5));
    this.scene = new Scene(); this.cam = new PerspectiveCamera(38, 1, .1, 100); this.root = new Group(); this.scene.add(this.root); this.v = new Vector3();
    this.soft = glow(128, [[0, 1], [.12, .75], [.3, .22], [.6, .05], [1, 0]]); this.wide = glow(256, [[0, .5], [.25, .2], [.6, .05], [1, 0]]);
    this.build(); this.bind(); this.resize(); new ResizeObserver(() => this.resize()).observe(canvas.parentElement);
  }
  build() {
    const R = rng(4711), cyan = new Color('#4fe0f2');
    // ---- each node is a small star cluster, fused into one point cloud
    const pos = [], size = [], idx = [], phase = [], seg = [], sidx = []; this.node = {};
    const ids = NODES.map(n => n[0]);
    const cluster = (o, n, rad, k, i) => { const pts = []; for (let j = 0; j < n; j++) { const u = R() * 2 - 1, a = R() * 6.283, d = rad * (.35 + .65 * Math.cbrt(R())), q = Math.sqrt(1 - u * u); const p = [o[0] + d * q * Math.cos(a), o[1] + d * u * .85, o[2] + d * q * Math.sin(a)]; pts.push(p); pos.push(...p); size.push(.6 + R() * 1.6); idx.push(i); phase.push(R() * 6.283); } pts.forEach((p, a) => { pts.map((q, b) => [b, (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2 + (p[2] - q[2]) ** 2]).filter(x => x[0] > a).sort((x, y) => x[1] - y[1]).slice(0, k).forEach(([b]) => { seg.push(...p, ...pts[b]); sidx.push(i, i); }); }); };
    ids.forEach((id, i) => { const p = POS[id]; this.node[id] = { i, p: new Vector3(p[0], p[1], p[2]), s: p[3] }; cluster(p, 20, .42 * p[3], 2, i); pos.push(p[0], p[1], p[2]); size.push(9.5 * p[3]); idx.push(i); phase.push(i); });
    cluster([0, 0, 0], 110, 1.02, 3, 10); pos.push(0, 0, 0); size.push(22); idx.push(10); phase.push(0);
    this.cols = new Float32Array(11 * 3); this.boost = new Float32Array(11); for (let i = 0; i < 11; i++) cyan.toArray(this.cols, i * 3);
    this.u = { time: { value: 0 }, cols: { value: this.cols }, boost: { value: this.boost }, px: { value: 1 }, map: { value: this.soft } };
    const head = 'uniform float time;uniform vec3 cols[11];uniform float boost[11];uniform float px;attribute float n;';
    const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array(pos), 3)); g.setAttribute('s', new BufferAttribute(new Float32Array(size), 1)); g.setAttribute('n', new BufferAttribute(new Float32Array(idx), 1)); g.setAttribute('ph', new BufferAttribute(new Float32Array(phase), 1));
    this.root.add(new Points(g, new ShaderMaterial({ uniforms: this.u, transparent: true, depthWrite: false, blending: AdditiveBlending, vertexShader: head + 'attribute float s;attribute float ph;varying vec3 c;varying float a;void main(){int i=int(n+.5);float b=boost[i];vec4 m=modelViewMatrix*vec4(position,1.);c=mix(cols[i],vec3(1.),s>6.?.45:.3);a=(.72+.28*sin(time*1.3+ph))*(.8+b*.7);gl_PointSize=(s*62.+34.)*px*(1.+b*.4)/-m.z;gl_Position=projectionMatrix*m;}', fragmentShader: 'uniform sampler2D map;varying vec3 c;varying float a;void main(){gl_FragColor=vec4(c,texture2D(map,gl_PointCoord).a*a);}' })));
    const lg = new BufferGeometry(); lg.setAttribute('position', new BufferAttribute(new Float32Array(seg), 3)); lg.setAttribute('n', new BufferAttribute(new Float32Array(sidx), 1));
    this.root.add(new LineSegments(lg, new ShaderMaterial({ uniforms: this.u, transparent: true, depthWrite: false, blending: AdditiveBlending, vertexShader: head + 'varying vec3 c;varying float a;void main(){int i=int(n+.5);c=cols[i];a=(i==10?.15:.17)+boost[i]*.3;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}', fragmentShader: 'varying vec3 c;varying float a;void main(){gl_FragColor=vec4(c,a);}' })));

    // ---- energy lines: gentle arcs from the core, plus a sparse outer web. Pulse speed follows each node's live load.
    const ep = [], et = [], en = [], STEP = 36; this.curves = [];
    const arc = (a, b, i, lift) => { const mid = a.clone().add(b).multiplyScalar(.5), out = new Vector3(-(b.y - a.y), b.x - a.x, (R() - .5) * 2).normalize().multiplyScalar(lift * a.distanceTo(b)); mid.add(out); const at = t => a.clone().multiplyScalar((1 - t) ** 2).add(mid.clone().multiplyScalar(2 * t * (1 - t))).add(b.clone().multiplyScalar(t * t)); let p = at(0); for (let k = 1; k <= STEP; k++) { const q = at(k / STEP); ep.push(p.x, p.y, p.z, q.x, q.y, q.z); et.push((k - 1) / STEP, k / STEP); en.push(i, i); p = q; } };
    ids.forEach((id, k) => { const n = this.node[id]; arc(new Vector3(), n.p, k, (k % 2 ? 1 : -1) * (.05 + R() * .06)); if (k % 3 !== 1) arc(new Vector3(), n.p, k, (k % 2 ? -1 : 1) * (.09 + R() * .05)); });
    const coreLines = en.length; LINKS.forEach(([a, b], k) => arc(this.node[a].p, this.node[b].p, this.node[a].i, (k % 2 ? 1 : -1) * .09));
    const web = new Float32Array(en.length); for (let k = coreLines; k < web.length; k++) web[k] = 1;
    this.flow = new Float32Array(11); this.lu = { time: this.u.time, cols: this.u.cols, boost: this.u.boost, flow: { value: this.flow } };
    const eg = new BufferGeometry(); eg.setAttribute('position', new BufferAttribute(new Float32Array(ep), 3)); eg.setAttribute('t', new BufferAttribute(new Float32Array(et), 1)); eg.setAttribute('n', new BufferAttribute(new Float32Array(en), 1)); eg.setAttribute('w', new BufferAttribute(web, 1));
    this.root.add(new LineSegments(eg, new ShaderMaterial({ uniforms: this.lu, transparent: true, depthWrite: false, blending: AdditiveBlending, vertexShader: 'uniform vec3 cols[11];uniform float boost[11];uniform float flow[11];attribute float t;attribute float n;attribute float w;varying vec3 c;varying float a;varying float p;varying float f;varying float b;void main(){int i=int(n+.5);c=cols[i];p=t;f=flow[i]+n*.37;b=boost[i];a=mix(.34,.13,w)*(1.+b*1.2);gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}', fragmentShader: 'varying vec3 c;varying float a;varying float p;varying float f;varying float b;void main(){float k=fract(p-f);float pulse=smoothstep(.86,1.,k);gl_FragColor=vec4(mix(c,vec3(1.),pulse*.4),a*.7+pulse*(.55+b*.4)*min(1.,a*3.));}' })));

    // ---- orbit rings, halo, dust
    [[2.1, .18, 1.25], [3.6, .1, 1.18], [5.2, .07, 1.3]].forEach(([rad, op, tilt], k) => { const p = []; for (let i = 0; i < 160; i++) { const a = i / 160 * 6.2832; p.push(Math.cos(a) * rad, 0, Math.sin(a) * rad); } const l = new LineLoop(new BufferGeometry().setAttribute('position', new BufferAttribute(new Float32Array(p), 3)), new LineBasicMaterial({ color: '#2b8fa6', transparent: true, opacity: op, blending: AdditiveBlending, depthWrite: false })); l.rotation.set(tilt - 1.0, 0, .12 * (k - 1)); this.root.add(l); });
    const halo = (c, s, o) => { const q = new Sprite(new SpriteMaterial({ map: this.wide, color: c, transparent: true, opacity: o, blending: AdditiveBlending, depthWrite: false })); q.scale.setScalar(s); this.root.add(q); return q; };
    this.haloFar = halo('#0b5f78', 13, .5); this.haloNear = halo('#3fd4e8', 4.4, .6); this.mark = halo('#ffffff', 2, 0);
    const d = [], ds = [], dp = [], dn = []; for (let i = 0; i < 420; i++) { d.push((R() - .5) * 20, (R() - .5) * 12, (R() - .5) * 11 - 1); ds.push(.3 + R() * .9); dp.push(R() * 6.283); } this.du = { time: this.u.time, px: this.u.px, map: this.u.map };
    const dg = new BufferGeometry(); dg.setAttribute('position', new BufferAttribute(new Float32Array(d), 3)); dg.setAttribute('s', new BufferAttribute(new Float32Array(ds), 1)); dg.setAttribute('ph', new BufferAttribute(new Float32Array(dp), 1));
    this.scene.add(new Points(dg, new ShaderMaterial({ uniforms: this.du, transparent: true, depthWrite: false, blending: AdditiveBlending, vertexShader: 'uniform float time;uniform float px;attribute float s;attribute float ph;varying float a;void main(){vec3 p=position;p.x+=sin(time*.07+ph)*.5;p.y+=cos(time*.05+ph*1.7)*.4;vec4 m=modelViewMatrix*vec4(p,1.);a=.12+.2*(.5+.5*sin(time*.6+ph*3.));gl_PointSize=s*px*60./-m.z;gl_Position=projectionMatrix*m;}', fragmentShader: 'uniform sampler2D map;varying float a;void main(){gl_FragColor=vec4(.45,.8,.88,texture2D(map,gl_PointCoord).a*a);}' })));

    // ---- labels are real buttons, so keyboard and screen readers can use the chart
    this.el = {}; NODES.forEach(([id, name]) => { const b = document.createElement('button'); b.className = 'node'; b.dataset.id = id; b.innerHTML = `<span class="n">${name}</span><span class="v"></span>`; b.onclick = () => this.onSelect(id); b.onpointerenter = () => this.hover(id); b.onpointerleave = () => this.hover(null); b.onfocus = () => this.hover(id); b.onblur = () => this.hover(null); this.labels.appendChild(b); this.el[id] = b; });
  }
  bind() {
    const box = this.canvas.parentElement;
    addEventListener('pointermove', e => { this.tx = (e.clientX / innerWidth - .5) * 2; this.ty = (e.clientY / innerHeight - .5) * 2; }, { passive: true });
    box.addEventListener('pointermove', e => { if (e.target !== this.canvas) return; const h = this.pick(e); if (h !== this.hov) this.hover(h); this.canvas.style.cursor = h ? 'pointer' : ''; });
    this.canvas.addEventListener('click', e => { const h = this.pick(e); this.onSelect(h); });
    this.canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); this.lost = true; }); this.canvas.addEventListener('webglcontextrestored', () => { this.lost = false; });
  }
  pick(e) { const b = this.canvas.getBoundingClientRect(), x = e.clientX - b.left, y = e.clientY - b.top; let best = null, d = 46; for (const id in this.node) { const s = this.node[id].screen; if (!s) continue; const q = Math.hypot(s[0] - x, s[1] - y); if (q < d) { d = q; best = id; } } return best; }
  hover(id) { this.hov = id; for (const k in this.el) this.el[k].classList.toggle('hov', k === id); this.onHover && this.onHover(id); }
  select(id) { this.sel = id; for (const k in this.el) this.el[k].classList.toggle('sel', k === id); }
  resize() { const p = this.canvas.parentElement, w = p.clientWidth, h = p.clientHeight; if (!w || !h) return; this.w = w; this.h = h; this.r.setSize(w, h, false); this.cam.aspect = w / h; const chat = document.body.classList.contains('chat'), need = Math.max(7.5, (w < 1190 && !chat ? 11 : 9) / (Math.max(360, w - (chat ? 400 : 590)) / h)); this.cam.setViewOffset(w, h, chat ? -75 : 0, Math.min(40, h * .045), w, h); this.dist = need / (2 * Math.tan(MathUtils.degToRad(19))) * 1.0; this.cam.updateProjectionMatrix(); this.u.px.value = this.r.getPixelRatio() * Math.min(1.25, h / 760); this.frame(0, true); }
  set(data) { // {id:{status,load 0..1,text}}
    const c = new Color(); for (const id in data) { const n = this.node[id], d = data[id]; if (!n) continue; this.load[id] = d.load || 0; c.set(COLORS[d.status] || COLORS.normal).toArray(this.cols, n.i * 3); const e = this.el[id]; e.lastChild.textContent = d.text || ''; e.dataset.status = d.status || 'normal'; }
  }
  core(status) { new Color(COLORS[status] || COLORS.normal).toArray(this.cols, 30); }
  /** The core is her face: it swells and flickers while she talks. */
  talk(on) { this.talking = on; }
  scanStage(id) { this.scan = id; }
  start() { if (this.active) return; this.active = true; this.last = performance.now(); this.acc = 0; const loop = t => { if (!this.active) return; this.raf = requestAnimationFrame(loop); const dt = Math.min(.1, (t - this.last) / 1000), min = this.scan || this.talking ? 1 / 62 : 1 / 32; if (dt < min - .002) return; this.last = t; this.frame(dt); }; this.raf = requestAnimationFrame(loop); }
  stop() { this.active = false; cancelAnimationFrame(this.raf); }
  frame(dt, force) {
    if (this.lost || !this.w) return; const still = this.motion === 'reduced', k = 1 - Math.exp(-dt * 3.2), sp = still ? 0 : 1; this.t += dt * sp; this.u.time.value = this.t;
    this.px += (this.tx * sp - this.px) * k; this.py += (this.ty * sp - this.py) * k;
    const s = this.scan && this.node[this.scan], f = s || (this.sel && this.node[this.sel]); this.fx = (this.fx || 0) + ((f ? f.p.x * (s ? .07 : .03) : 0) - (this.fx || 0)) * k; this.fy = (this.fy || 0) + ((f ? f.p.y * (s ? .07 : .03) : 0) - (this.fy || 0)) * k; this.zoom += ((s && !still ? .55 : 0) - this.zoom) * k;
    this.root.rotation.y = Math.sin(this.t * .08) * .13 + this.px * .11; this.root.rotation.x = Math.sin(this.t * .06 + 1) * .05 + this.py * .07; this.cam.position.set(this.fx, this.fy, this.dist - this.zoom); this.cam.lookAt(this.fx, this.fy, 0);
    for (const id in this.node) { const n = this.node[id], want = this.scan === id ? 1.25 : this.sel === id ? .75 : this.hov === id ? .6 : 0; this.boost[n.i] += (want - this.boost[n.i]) * Math.min(1, k * 2); this.flow[n.i] += dt * sp * (.07 + (this.load[id] || 0) * .55 + (this.scan === id ? .9 : 0)); }
    const say = this.talking && !still ? .45 + .5 * Math.abs(Math.sin(this.t * 7.3) * Math.sin(this.t * 3.1 + 1)) + .25 * Math.abs(Math.sin(this.t * 17)) : 0; this.boost[10] += (Math.max(this.scan ? .7 : 0, say) - this.boost[10]) * (this.talking ? Math.min(1, dt * 14) : k); const br = 1 + .05 * Math.sin(this.t * .9); this.haloNear.scale.setScalar(4.4 * br * (1 + this.boost[10] * .3));
    if (f) { this.mark.position.copy(f.p); this.mark.material.color.fromArray(this.cols, f.i * 3); } this.mark.material.opacity += ((f ? .5 : 0) - this.mark.material.opacity) * k; this.mark.scale.setScalar(s ? 2.8 + Math.sin(this.t * 6) * .3 : 2.2);
    this.r.render(this.scene, this.cam);
    for (const id in this.node) { const n = this.node[id], v = this.v.copy(n.p).applyMatrix4(this.root.matrixWorld); const z = v.z; v.project(this.cam); const x = (v.x + 1) / 2 * this.w, y = (1 - v.y) / 2 * this.h; n.screen = [x, y]; const left = n.p.x < -.5; const e = this.el[id]; if (e.dataset.side !== (left ? 'l' : 'r')) e.dataset.side = left ? 'l' : 'r'; e.style.transform = `translate3d(${x.toFixed(1)}px,${y.toFixed(1)}px,0)`; e.style.opacity = (.82 + z * .12).toFixed(2); }
  }
}
