// Talks to the C# engine. Nothing in the interface invents data: no reply means no number.
const host = window.chrome && window.chrome.webview;
let seq = 0; const wait = new Map(), subs = new Map();
export function on(ev, fn) { if (!subs.has(ev)) subs.set(ev, new Set()); subs.get(ev).add(fn); return () => subs.get(ev).delete(fn); }
function fire(ev, d) { (subs.get(ev) || []).forEach(f => { try { f(d); } catch (e) { console.error(ev, e); } }); }
export function call(m, a) {
  if (!host) return Promise.reject(new Error('Open this page inside Orrery.'));
  return new Promise((res, rej) => { const id = ++seq; wait.set(id, { res, rej }); host.postMessage({ id, m, a: a || {} }); });
}
if (host) host.addEventListener('message', e => {
  const d = e.data; if (d.ev) return fire(d.ev, d.data);
  const w = wait.get(d.id); if (!w) return; wait.delete(d.id);
  if (d.ok) w.res(d.result); else { const x = new Error(d.error || 'Something went wrong.'); x.cancelled = !!d.cancelled; w.rej(x); }
});
