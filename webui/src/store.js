import { call, on } from './bridge.js';
// One place for live values. History is what was actually sampled since the window opened.
export const S = { tick: null, hw: null, health: null, cfg: {}, scan: null, admin: false, game: null, changes: 0, mode: null, power: null, hist: {}, visible: true };
const N = 120, subs = new Set();
export const watch = f => { subs.add(f); return () => subs.delete(f); };
export const notify = k => subs.forEach(f => f(k));
function put(k, v) { const a = S.hist[k] || (S.hist[k] = []); a.push(v == null ? null : v); if (a.length > N) a.shift(); }
export const H = k => S.hist[k] || [];
on('tick', t => { S.tick = t; put('cpu', t.cpu.usage); put('mhz', t.cpu.mhz); put('gpu', t.gpu.usage); put('gtemp', t.gpu.temp); put('vram', t.gpu.vramUsed != null && t.gpu.vramTotal ? t.gpu.vramUsed / t.gpu.vramTotal * 100 : null); put('ram', t.ram.usage); put('commit', t.ram.commit); put('dr', t.disk.read); put('dw', t.disk.write); put('down', t.net.down); put('up', t.net.up); put('lat', t.net.latency); notify('tick'); });
on('health', h => { S.health = h; notify('health'); }); on('hardware', h => { S.hw = h; notify('hw'); }); on('admin', a => { S.admin = a; notify('admin'); }); on('changes', n => { S.changes = n; notify('changes'); });
on('game.start', g => { S.game = { id: g.id, name: g.name, profile: g.profile }; refreshMode(); notify('game'); }); on('game.end', () => { S.game = null; refreshMode(); notify('game'); }); on('game.live', g => { S.game = g; notify('game'); }); on('scan.auto', r => { S.scan = r; notify('scan'); });
on('cfg', c => { Object.assign(S.cfg, c); notify('cfg'); });
on('visible', v => { S.visible = v; notify('visible'); });
export const refreshMode = async () => { [S.mode, S.power] = await Promise.all([call('mode').catch(() => null), call('power').catch(() => null)]); notify('mode'); };
export const setCfg = async (k, v) => { await call('config.set', { key: k, value: v }); S.cfg[k] = v; notify('cfg'); };
export async function boot() { const b = await call('boot'); Object.assign(S, { hw: b.hardware, tick: b.tick, cfg: b.config, scan: b.scan, admin: b.admin, game: b.game, changes: b.changes, update: b.update, version: b.version }); refreshMode(); }

const GAMING = ['setting:gamemode', 'setting:bgrecord', 'setting:gamedvr', 'setting:windowedopt', 'setting:vrr', 'setting:hags'];
export const nodeOf = r => GAMING.includes(r.id) ? 'gaming' : r.id === 'setting:edgeboost' || r.id === 'setting:bgapps' || r.id === 'setting:widgets' ? 'background' : r.stage;
export const openRecs = id => S.scan ? S.scan.recs.filter(r => r.pick && nodeOf(r) === id) : null;
/** critical and warn come from measurements; green means a scan found nothing left to do there. */
export function statusOf(id) {
  if (id === 'health') { const v = S.health ? S.health.score : 90; return v >= 95 ? 'optimized' : v >= 85 ? 'normal' : v >= 50 ? 'warn' : 'critical'; }
  const iss = (S.health ? S.health.issues : []).filter(i => i.node === id); if (iss.some(i => i.level === 'critical')) return 'critical'; if (iss.length) return 'warn';
  const t = S.tick; if (t) { if (id === 'cpu' && avg('cpu', 15) > 92) return 'warn'; if (id === 'gpu' && t.gpu.temp >= 84) return 'warn'; }
  const o = openRecs(id); return o && !o.length ? 'optimized' : 'normal';
}
export const avg = (k, n) => { const a = H(k).slice(-n).filter(x => x != null); return a.length ? a.reduce((x, y) => x + y, 0) / a.length : 0; };
export const STATUS = { normal: 'Normal', optimized: 'Optimized', warn: 'Needs attention', critical: 'Critical' };
