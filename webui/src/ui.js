// Small DOM helpers. Text always goes in as text, never as HTML: app and file names are not trusted input.
export function h(tag, props, ...kids) {
  const [t, ...cls] = tag.split('.'), e = document.createElement(t || 'div'); if (cls.length) e.className = cls.join(' ');
  for (const k in props || {}) { const v = props[k]; if (v == null) continue; if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (k === 'style') e.style.cssText = v; else if (k in e && k !== 'list') e[k] = v; else e.setAttribute(k, v); }
  add(e, kids); return e;
}
function add(e, kids) { for (const k of kids) { if (k == null || k === false) continue; if (Array.isArray(k)) add(e, k); else e.append(k.nodeType ? k : String(k)); } }
export const clear = (e, ...k) => { e.replaceChildren(); add(e, k); return e; };
export const pct = v => v == null ? '–' : Math.round(v) + '%';
export const gb = (b, d = 1) => b == null ? '–' : (b / 1073741824).toFixed(d) + ' GB';
export function bytes(b) { if (b == null) return '–'; const u = ['B', 'KB', 'MB', 'GB', 'TB']; let i = 0; while (b >= 1000 && i < 4) { b /= 1024; i++; } return (i && b < 10 ? b.toFixed(1) : Math.round(b)) + ' ' + u[i]; }
export const rate = b => b == null ? '–' : bytes(b) + '/s';
export const bits = b => b == null ? '–' : (b * 8 / 1e6) < 10 ? (b * 8 / 1e6).toFixed(1) + ' Mbit/s' : Math.round(b * 8 / 1e6) + ' Mbit/s';
export const when = s => new Date(s).toLocaleString([], { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
export const dur = s => { const d = Math.floor(s / 86400), H = Math.floor(s % 86400 / 3600), m = Math.floor(s % 3600 / 60); return d ? `${d} d ${H} h` : H ? `${H} h ${m} min` : `${m} min`; };
let hushUntil = 0; export const narrated = () => { hushUntil = Date.now() + 1800; };
/** Plain success notes are skipped when the assistant has just said the same thing. */
export function toast(text, bad) { if (!bad && Date.now() < hushUntil) return; const e = h('div.toast' + (bad ? '.bad' : ''), null, text); document.getElementById('toasts').append(e); setTimeout(() => e.remove(), bad ? 7000 : 3800); }
export const fail = e => { if (!e.cancelled) toast(e.message, true); };
export const loading = t => h('div.load', null, t);
export const empty = (t, s, ...x) => h('div.empty', null, h('b', null, t), s, x.length ? h('div.row', { style: 'margin-top:14px' }, ...x) : null);
export function bar(v, cls) { const i = h('i', { style: `transform:scaleX(${Math.min(1, (v || 0) / 100)})` }); const b = h('div.bar' + (cls ? '.' + cls : ''), null, i); b.set = (v, c) => { i.style.transform = `scaleX(${Math.min(1, (v || 0) / 100)})`; b.className = 'bar' + (c ? ' ' + c : ''); }; return b; }
export const lvl = (v, w = 80, b = 95) => v >= b ? 'bad' : v >= w ? 'warn' : '';
export function dialog(cls, title, sub, body, foot) { const d = h('dialog' + (cls ? '.' + cls : ''), { 'aria-label': title }, h('div.dh', null, h('h3', null, title), sub ? h('p', null, sub) : null), h('div.db', null, body), foot ? h('div.df', null, foot) : null); document.body.append(d); d.addEventListener('close', () => d.remove()); d.showModal(); return d; }
export function confirmBox({ title, text, list, yes, danger }) { return new Promise(res => { const d = dialog('small', title, null, [h('p', { style: 'padding-top:8px' }, text), list ? h('ul', { style: 'padding:8px 0 0 18px;max-height:260px;overflow:auto' }, list.map(x => h('li', null, x))) : null], [h('div.sp'), h('button.btn', { onclick: () => { d.close(); } }, 'Cancel'), h('button.btn' + (danger ? '.danger' : '.main'), { onclick: () => { res(true); d.close(); } }, yes)]); d.addEventListener('close', () => res(false)); }); }
export function toggle(on, fn, dis, label) { const i = h('input.sw', { type: 'checkbox', checked: !!on, disabled: !!dis, 'aria-label': label || '' }); i.addEventListener('change', async () => { const want = i.checked; i.disabled = true; try { const r = await fn(want); if (r && r.verified === false) toast('Windows accepted the change but reports a different value. Check again after a restart.', true); } catch (e) { i.checked = !want; fail(e); } i.disabled = false; }); return i; }
export function seg(opts, val, fn) { const e = h('div.seg'); opts.forEach(([v, t]) => e.append(h('button', { 'aria-pressed': String(v === val), onclick: ev => { [...e.children].forEach(c => c.setAttribute('aria-pressed', 'false')); ev.currentTarget.setAttribute('aria-pressed', 'true'); fn(v); } }, t))); return e; }
export async function busy(btn, label, fn) { const t = [...btn.childNodes]; btn.disabled = true; btn.replaceChildren(label); try { return await fn(); } catch (e) { fail(e); } finally { btn.disabled = false; btn.replaceChildren(...t); } }
/** Line graph. Draws only when given data. */
export function graph(small) {
  const c = h('canvas.graph' + (small ? '.s' : ''));
  c.draw = (sets, max, fmt) => { const w = c.clientWidth, H = c.clientHeight; if (!w) return; const r = Math.min(2, devicePixelRatio); if (c.width !== Math.round(w * r)) { c.width = Math.round(w * r); } c.height = Math.round(H * r); const g = c.getContext('2d'); g.scale(r, r); const pad = small ? 2 : 8, top = max || Math.max(1, ...sets.flatMap(s => s.d.filter(x => x != null))) * 1.15;
    if (!small) { g.strokeStyle = 'rgba(79,224,242,.08)'; g.beginPath(); for (let i = 1; i < 4; i++) { const y = Math.round(H * i / 4) + .5; g.moveTo(0, y); g.lineTo(w, y); } g.stroke(); g.fillStyle = '#628089'; g.font = '12px Saira'; g.textBaseline = 'top'; g.fillText(fmt ? fmt(top) : Math.round(top), 8, 6); }
    sets.forEach(s => { const n = s.n || s.d.length; if (s.d.length < 2) return; const X = i => w - (s.d.length - 1 - i) / (n - 1) * w, Y = v => H - pad - Math.min(1, v / top) * (H - pad * 2); g.beginPath(); let pen = false; s.d.forEach((v, i) => { if (v == null) { pen = false; return; } pen ? g.lineTo(X(i), Y(v)) : g.moveTo(X(i), Y(v)); pen = true; }); g.strokeStyle = s.c || '#4fe0f2'; g.lineWidth = 1.4; g.lineJoin = 'round'; g.stroke(); if (s.fill !== false) { g.lineTo(w, H); g.lineTo(X(0), H); g.fillStyle = (s.c || '#4fe0f2') + '1c'; g.fill(); } }); };
  return c;
}
