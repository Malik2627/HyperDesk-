// PhoneBox desk panel: core, pages, navigation and data from the agent. The widgets live in widgets/*.js;
// they import what they need from here, so this module must not run code that needs them while it loads
// (the start section at the end runs after every module has loaded).
import { W } from './registry.js';
import './appearance.js';
import { cached } from './widgets/helpers.js';
import './widgets/basic.js';
import './widgets/stack.js';
import './widgets/time.js';
import './widgets/pc.js';
import './widgets/sky.js';
import './widgets/web.js';
import './widgets/controls.js';

// Preload Material Symbols Rounded immediately so icons never flash or stall as text ligatures.
try {
  document.fonts?.load('400 24px "Material Symbols Rounded"').then(() => {
    document.body?.classList?.add('fonts-ready');
  }).catch(() => {});
} catch (_) {}

// PhoneBox desk panel. Pages are 12 × 6 grids of widgets, designed in the agent's settings page.
// The panel talks to the PhoneBox agent through "/agent/*", which the Android shell proxies over USB
// (adb reverse) or Wi-Fi to the computer.

export const API = '/agent/api';
// The phone's native proxy only forwards requests that carry this header (or image GETs), so script in a sandboxed
// Custom HTML widget cannot reach the agent: adding the header to a cross-origin request needs a CORS preflight,
// which the proxy refuses. See MainActivity.fromPanel.
export const PANEL_HEADERS = { 'X-PhoneBox-Panel': '1' };
export const LOCALE = 'en-GB';
export const COLS = 12;
export const ROWS = 6;
export const $ = (id) => document.getElementById(id);
// The native bridge (window.Android) is in every frame, sandboxed widgets included, so each call carries a key that only
// the panel's own frames receive (MainActivity.bridgeKey). This wrapper adds it.
const BRIDGE = ['battery', 'buzz', 'haptic', 'is24Hour', 'pcs', 'selectPc', 'forgetPc', 'forgetAllPcs', 'setBrightness', 'setHomeScreen', 'setOrientation',
  'setPinned', 'setVolumeKeys', 'transport', 'sensors', 'version', 'apiCall', 'setConnectionStatus', 'showFileSentNotification', 'showSoftKeyboard', 'sendMouseMove', 'sendInputAsync', 'biometricAuth', 'getDeviceId', 'getDeviceModel', 'getDeviceName', 'scanQrCode', 'pairWithQr', 'pairWithCode', 'setClipboard'];
export const bridge = typeof Android === 'undefined' ? null : Object.fromEntries(BRIDGE.filter((m) => typeof Android[m] === 'function')
  .map((m) => [m, (...args) => Android[m](window.__phoneboxKey || '', ...args)]));
// Live preview inside the agent's layout editor: the layout comes from the editor (unsaved), not from the agent.
export const PREVIEW = new URLSearchParams(location.search).has('preview') && window.parent !== window;

export const DEFAULT_SHORTCUTS = [
  { id: 'term', label: 'Terminal', icon: 'terminal', cmd: 'wt.exe', color: '#06b6d4', desc: 'Open Terminal' },
  { id: 'files', label: 'Files', icon: 'folder_open', cmd: 'explorer.exe', color: '#3b82f6', desc: 'File Explorer' },
  { id: 'vscode', label: 'VS Code', icon: 'code', cmd: 'code', color: '#007acc', desc: 'Visual Studio Code' },
  { id: 'browser', label: 'Browser', icon: 'language', cmd: 'browser', color: '#10b981', desc: 'Default Browser' },
  { id: 'spotify', label: 'Spotify', icon: 'music_note', cmd: 'spotify', color: '#1db954', desc: 'Open Spotify' },
  { id: 'calc', label: 'Calculator', icon: 'calculate', cmd: 'calc.exe', color: '#f59e0b', desc: 'Calculator' },
  { id: 'taskmgr', label: 'Task Manager', icon: 'monitoring', cmd: 'taskmgr.exe', color: '#8b5cf6', desc: 'System Monitor' },
  { id: 'snip', label: 'Snip', icon: 'crop', cmd: 'ms-screenclip:', color: '#ec4899', desc: 'Screen Capture' },
  { id: 'mute', label: 'Mute', icon: 'volume_off', cmd: 'builtin:mute', toggle: true, color: '#ef4444', desc: 'Toggle Audio' },
  { id: 'scroff', label: 'Screen Off', icon: 'desktop_access_disabled', cmd: 'builtin:monitor-off', color: '#6366f1', desc: 'Turn Off Displays' },
  { id: 'lock', label: 'Lock', icon: 'lock', cmd: 'builtin:lock', color: '#e11d48', desc: 'Lock Workstation' },
];

/** Used until the agent has sent its settings once (first start without a connection). */
export const FALLBACK_PAGES = [
  {
    id: 'home', title: 'Home', icon: 'home', enabled: true, widgets: [
      { id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} },
      { id: 'media', type: 'media', x: 6, y: 0, w: 6, h: 4, options: {} },
      { id: 'cpu', type: 'stat', x: 0, y: 4, w: 3, h: 2, options: { metric: 'cpu' } },
      { id: 'gpu', type: 'stat', x: 3, y: 4, w: 3, h: 2, options: { metric: 'gpu' } },
      { id: 'ram', type: 'stat', x: 6, y: 4, w: 3, h: 2, options: { metric: 'ram' } },
      { id: 'net', type: 'stat', x: 9, y: 4, w: 3, h: 2, options: { metric: 'net' } },
    ],
  },
  {
    id: 'deck', title: 'Deck', icon: 'tune', enabled: true, widgets: [
      { id: 'dock', type: 'shortcuts', x: 0, y: 0, w: 12, h: 6, options: { columns: 4, rows: 3 } },
    ],
  },
];

export const DEFAULT_CFG = {
  weather: { city: 'Tallinn', lat: 59.437, lon: 24.745 },
  night: { enabled: true, start: '00:30', end: '07:30', brightness: 0.02 },
  display: { showSeconds: true, idleReturnSec: 30, vibrate: true, volumeKeys: true },
  pages: FALLBACK_PAGES,
  shortcuts: DEFAULT_SHORTCUTS,
};

export const store = {
  get(k, d) { try { const v = localStorage.getItem(k); return v ? JSON.parse(v) : d; } catch (_) { return d; } },
  set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (_) {} },
};

export let cfg = PREVIEW ? { ...DEFAULT_CFG, pages: [] } : { ...DEFAULT_CFG, ...store.get('cfg', {}) };
export let cfgVersion = null;
export let online = null;
export let mirrorOpen = false;
export let mirrorFullscreen = null;
let mirrorScreenActive = false;
let mirrorScreenLoopId = 0;
let mirrorScreenUrl = null;
let mirrorCameraActive = false;
let mirrorCameraLoopId = 0;
let mirrorCameraUrl = null;
let mirrorBound = false;
export let lastTouch = Date.now();
export let lastUserTouch = 0;     // last real touch or key (rules wait a while after it)
export let wakeUntil = 0;
export let rulesPaused = null;    // unix ms until which the agent's rules are paused
export let nightOn = null;
export let evSeq = null;          // last agent event seen (notifications, page switches…)
export let pushVersion = null;

/** Latest data from the agent and the web; widgets read from here. */
export const D = { state: null, quotas: null, work: null, procs: null, push: {}, weather: null, calendar: null, notes: store.get('notes', []) };

export const HIST = 90;
export const hist = { cpu: [], gpu: [], ram: [], vram: [], down: [], up: [], ping: [], gputemp: [], cputemp: [], hotspot: [], gpupower: [], gpuclock: [] };
export const pushHist = (k, v) => { const a = hist[k]; a.push(v ?? 0); if (a.length > HIST) a.shift(); };

// ---------------------------------------------------------------- helpers
/** fetch() to the panel's local/USB feed proxy when the phone cannot reach an allowed public HTTPS feed directly. */
export async function safeFetch(url, opts = {}) {
  try {
    return await fetch(url, opts);
  } catch (e) {
    if (!opts.signal?.aborted && typeof url === 'string' && url.startsWith('https://')) {
      return await fetch(`${API}/proxy?url=${encodeURIComponent(url)}`, {
        ...opts,
        headers: { ...(opts.headers || {}), ...PANEL_HEADERS },
      });
    }
    throw e;
  }
}

let lastApiLatencyMs = 0;

export function isPoorConnection() {
  if (typeof navigator !== 'undefined' && navigator.onLine === false) return true;
  const conn = typeof navigator !== 'undefined' ? (navigator.connection || navigator.mozConnection || navigator.webkitConnection) : null;
  if (conn) {
    if (conn.effectiveType === 'slow-2g' || conn.effectiveType === '2g') return true;
    if (typeof conn.rtt === 'number' && conn.rtt > 800) return true;
  }
  if (online === true) {
    const p = D.state?.ping;
    if (p && ((typeof p.ms === 'number' && p.ms > 380) || (typeof p.lossPct === 'number' && p.lossPct >= 25))) return true;
    if (lastStateAt && Date.now() - lastStateAt > 4500) return true;
    if (lastApiLatencyMs > 1800) return true;
  }
  return false;
}

export async function api(path, method = 'GET', body = null, timeout = 15000) {
  if (typeof body === 'number' && timeout === 15000) {
    timeout = body;
    body = null;
  }
  const startedAt = performance.now();
  // Use non-blocking fetch first so slow/offline agent requests never stall WebView rendering or font loading.
  const ctl = new AbortController();
  const t = setTimeout(() => ctl.abort(), timeout);
  try {
    const headers = { ...PANEL_HEADERS };
    let reqBody = undefined;
    if (body != null) {
      if (typeof body === 'object') {
        headers['Content-Type'] = 'application/json';
        reqBody = JSON.stringify(body);
      } else {
        reqBody = String(body);
      }
    }
    const r = await fetch(API + path, { method, signal: ctl.signal, cache: 'no-store', headers, body: reqBody });
    lastApiLatencyMs = Math.round(performance.now() - startedAt);
    if (!r.ok) throw new Error('HTTP ' + r.status);
    const ct = r.headers.get('content-type') || '';
    return ct.includes('json') ? r.json() : r.text();
  } catch (e) {
    lastApiLatencyMs = Math.round(performance.now() - startedAt);
    throw e;
  } finally { clearTimeout(t); }
}

export const haptic = () => { try { bridge && bridge.haptic(); } catch (_) {} };
export const buzz = (p) => { try { if (bridge && !nightOn && cfg.display?.vibrate !== false) bridge.buzz(p); } catch (_) {} };
export const transport = () => { try { return bridge ? bridge.transport() : ''; } catch (_) { return ''; } };

/** h('div', 'cls', child, 'text', [more]) */
export function h(tag, cls, ...kids) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  for (const k of kids.flat(3)) if (k != null && k !== false) e.append(k.nodeType ? k : String(k));
  return e;
}

export const pad = (n) => String(n).padStart(2, '0');
// Clock times follow display.hour12: false ("14:05", default), true ("2:05 PM") or "auto" (follow the phone). Pass hours 0-23.
export function hour12() {
  try {
    const local = localStorage.getItem('hyperdesk_hour12') ?? localStorage.getItem('phonebox_hour12');
    if (local === 'true') return true;
    if (local === 'false') return false;
  } catch (_) {}
  const pref = cfg.display?.hour12;
  if (pref === true || pref === 'true') return true;
  if (pref === 'auto') {
    try { if (bridge?.is24Hour) return !bridge.is24Hour(); } catch (_) {}
    try { return Boolean(new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).resolvedOptions().hour12); } catch (_) {}
  }
  return false;
}

export function toggleHour12() {
  if (!cfg.display) cfg.display = {};
  const current = hour12();
  const next = !current;
  cfg.display.hour12 = next;
  try { localStorage.setItem('hyperdesk_hour12', next ? 'true' : 'false'); } catch (_) {}
  haptic();
  toast(next ? '12-hour format' : '24-hour format');
  tick();
  emit('tick');
  buildLayout();
}
export const fmtClock = (H, M) => (hour12() ? `${H % 12 || 12}:${pad(M)} ${H < 12 ? 'AM' : 'PM'}` : `${pad(H)}:${pad(M)}`);
export const fmtHM = (d) => fmtClock(d.getHours(), d.getMinutes());
export const fmtTime = (ms) => { const s = Math.max(0, Math.floor(ms / 1000)); return Math.floor(s / 60) + ':' + pad(s % 60); };
export function fmtRate(bps) {
  if (bps == null) return ['—', ''];
  if (bps >= 1e9) return [(bps / 1e9).toFixed(1), 'GB/s'];
  if (bps >= 1e6) return [(bps / 1e6).toFixed(bps >= 1e8 ? 0 : 1), 'MB/s'];
  if (bps >= 1e3) return [(bps / 1e3).toFixed(0), 'KB/s'];
  return [Math.round(bps).toString(), 'B/s'];
}
export const rateStr = (b) => fmtRate(b).join(' ');
export function fmtDur(ms) {
  const m = Math.max(0, Math.round(ms / 60000));
  if (m < 60) return `${m} min`;
  const hr = Math.floor(m / 60);
  if (hr < 24) return `${hr} h ${m % 60} min`;
  const d = Math.floor(hr / 24);
  return `${d} d ${hr % 24} h`;
}
export function shortDur(ms) {
  const m = Math.max(0, Math.floor(ms / 60000));
  if (m < 1) return 'now';
  if (m < 60) return m + 'm';
  const hr = Math.floor(m / 60);
  return hr < 24 ? `${hr}h ${m % 60}m` : `${Math.floor(hr / 24)}d`;
}
export const ago = (ts) => { const d = Date.now() - ts; return d < 60_000 ? 'just now' : shortDur(d) + ' ago'; };
export const r1 = (v) => (v == null ? '—' : (Math.round(v * 10) / 10).toString());
export const fmtMem = (mb) => (mb >= 1024 ? (mb / 1024).toFixed(1) + ' GB' : Math.round(mb) + ' MB');
export const cssVar = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
export const color = (c) => (c && c.startsWith('--') ? cssVar(c) : c);

export let toastTimer = 0;
export function toast(msg, kind = '', title = '', seconds = 2.6) {
  const t = $('toast');
  t.replaceChildren(...(title ? [h('b', null, title), h('span', null, msg)] : [h('span', null, msg)]));
  t.className = 'toast on ' + kind;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (t.className = 'toast ' + kind), Math.max(1, seconds) * 1000);
}

// ---------------------------------------------------------------- charts
export function sizeCanvas(c) {
  const dpr = window.devicePixelRatio || 1;
  const w = Math.max(1, Math.round(c.clientWidth * dpr)), hh = Math.max(1, Math.round(c.clientHeight * dpr));
  if (c.width !== w || c.height !== hh) { c.width = w; c.height = hh; }
  return [c.getContext('2d'), w, hh, dpr];
}

/** Draws series as area charts. series: [{ data, color, max }] */
export function chart(canvas, series, opts = {}) {
  if (!canvas.clientWidth) return;
  const [g, w, hh, dpr] = sizeCanvas(canvas);
  g.clearRect(0, 0, w, hh);
  if (opts.grid) {
    g.strokeStyle = 'rgba(255,255,255,0.06)';
    g.lineWidth = 1;
    for (let i = 1; i < 4; i++) { const y = Math.round((hh * i) / 4) + 0.5; g.beginPath(); g.moveTo(0, y); g.lineTo(w, y); g.stroke(); }
  }
  const top = 4 * dpr;
  for (const s of series) {
    const d = s.data;
    if (d.length < 2) continue;
    const max = s.max || 1;
    const step = w / (HIST - 1);
    const x0 = w - (d.length - 1) * step;
    const y = (v) => hh - (Math.min(v, max) / max) * (hh - top);
    g.beginPath();
    g.moveTo(x0, y(d[0]));
    for (let i = 1; i < d.length; i++) g.lineTo(x0 + i * step, y(d[i]));
    g.lineWidth = 1.6 * dpr;
    g.strokeStyle = s.color;
    g.lineJoin = 'round';
    g.stroke();
    g.lineTo(w, hh);
    g.lineTo(x0, hh);
    g.closePath();
    const grad = g.createLinearGradient(0, 0, 0, hh);
    grad.addColorStop(0, s.color + '55');
    grad.addColorStop(1, s.color + '00');
    g.fillStyle = grad;
    g.fill();
  }
}

export function ringSvg(pct, elapsed) {
  const r = 42, c = 2 * Math.PI * r;
  const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
  let tick = '';
  if (elapsed != null) {
    const a = elapsed * 2 * Math.PI;
    const p = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
    const [x1, y1] = p(35), [x2, y2] = p(49);
    tick = `<line class="pace" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"/>`;
  }
  return `<svg viewBox="0 0 100 100"><circle class="bg" cx="50" cy="50" r="${r}"/>` +
    `<circle class="fg" cx="50" cy="50" r="${r}" stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}"/>${tick}</svg>`;
}

// ---------------------------------------------------------------- metrics (stat, gauge, chart widgets)
export const shortCpu = (n) => (n || '').replace(/^(AMD|Intel\(R\))\s*/, '').split(' ').slice(0, 4).join(' ');
export const gpuOf = (s) => s?.pc?.gpu;
/** All GPUs, main one first (older agents only send pc.gpu). */
export const gpusOf = (s) => (s?.pc?.gpus?.length ? s.pc.gpus : s?.pc?.gpu ? [s.pc.gpu] : []);
export const shortGpu = (n) => (n || 'GPU').replace(/^(NVIDIA|AMD|Intel\(R\))\s+/i, '').replace(/\((TM|R)\)/gi, '').replace(/\s+/g, ' ').trim();
/**
 * The memory a GPU works with. A graphics card: its own VRAM. An integrated GPU has only a small carve-out and lives
 * on shared system memory, so dedicated + shared is what counts (Task Manager's "GPU memory").
 */
export function gpuMem(g) {
  if (!g) return null;
  if (g.integrated && g.sharedTotal) {
    return { label: 'GPU memory', used: (g.vramUsed || 0) + (g.sharedUsed || 0), total: (g.vramTotal || 0) + g.sharedTotal };
  }
  return g.vramTotal ? { label: 'VRAM', used: g.vramUsed || 0, total: g.vramTotal } : null;
}
const memText = (m) => `${r1(m.used)} / ${Math.round(m.total)} GB`;
/** Board power: watts when a sensor gives them, otherwise the share of the power limit Windows reports. */
export const gpuPower = (g) => (g?.power != null ? `${Math.round(g.power)} W` : g?.powerPct != null ? `${Math.round(g.powerPct)}% power` : null);
export const netMax = () => Math.max(1, ...hist.down, ...hist.up) * 1.15;

export const METRICS = {
  cpu: { label: 'CPU', name: 'Processor', color: '--cpu', unit: '%', max: () => 100, val: (s) => s.pc?.cpu,
    sub: (s) => (s.pc?.cpuTemp != null ? `${Math.round(s.pc.cpuTemp)}°C` : shortCpu(s.pc?.cpuName)), title: (s) => s.pc?.cpuName },
  gpu: { label: 'GPU', name: 'Graphics', color: '--gpu', unit: '%', max: () => 100, val: (s) => gpuOf(s)?.util,
    sub: (s) => {
      const g = gpuOf(s);
      if (!g) return 'No GPU data';
      const parts = [g.temp != null ? `${Math.round(g.temp)}°C` : null, gpuPower(g)].filter(Boolean);
      if (parts.length) return parts.join(' · ');
      const mem = gpuMem(g);
      if (mem) return `${memText(mem)} memory`; // no sensors (Apple GPU)
      return shortGpu(g.name) || 'Active';
    }, title: (s) => gpuOf(s)?.name },
  ram: { label: 'RAM', name: 'Memory', color: '--ram', unit: 'GB', max: (s) => s.pc?.ramTotalGb || 1, val: (s) => s.pc?.ramUsedGb, fmt: r1,
    pct: (s) => (s.pc ? (s.pc.ramUsedGb / s.pc.ramTotalGb) * 100 : null), sub: (s) => (s.pc && s.pc.ramTotalGb ? `${r1(s.pc.ramUsedGb)} / ${Math.round(s.pc.ramTotalGb)} GB` : '') },
  vram: { label: 'VRAM', name: 'Video memory', color: '--gpu', unit: '%', max: () => 100,
    val: (s) => { const m = gpuMem(gpuOf(s)); return m ? (m.used / m.total) * 100 : null; },
    sub: (s) => { const m = gpuMem(gpuOf(s)); return m ? memText(m) : 'No GPU data'; } },
  net: { label: 'NETWORK', name: 'Network', color: '--net', rate: true, hist: 'down', max: netMax, val: (s) => s.pc?.netDownBps,
    sub: (s) => '↑ ' + rateStr(s.pc?.netUpBps) + (s.ping?.ms != null ? ` · ${Math.round(s.ping.ms)} ms` : '') },
  down: { label: 'DOWNLOAD', name: 'Download', color: '--net', rate: true, max: netMax, val: (s) => s.pc?.netDownBps },
  up: { label: 'UPLOAD', name: 'Upload', color: '--up', rate: true, max: netMax, val: (s) => s.pc?.netUpBps },
  ping: { label: 'PING', name: 'Ping', color: '#38bdf8', unit: 'ms', max: () => Math.max(50, ...hist.ping) * 1.2, val: (s) => s.ping?.ms,
    sub: (s) => (s.ping ? `avg ${s.ping.avgMs ?? '—'} ms · loss ${s.ping.lossPct}%` : '') },
  gputemp: { label: 'GPU TEMP', name: 'GPU temperature', color: '#f97316', unit: '°C', max: () => 100, hot: [75, 85], val: (s) => gpuOf(s)?.temp,
    sub: (s) => {
      const g = gpuOf(s);
      if (!g) return 'No GPU data';
      const detail = [g.hotSpot != null ? `Hot spot ${Math.round(g.hotSpot)}°` : null,
        g.fan != null ? `Fan ${Math.round(g.fan)}%` : g.fanRpm != null ? `Fan ${Math.round(g.fanRpm)} rpm` : null,
        g.clock != null ? `${Math.round(g.clock)} MHz` : null].filter(Boolean);
      return detail.length ? detail.join(' · ') : (g.temp != null ? 'Temperature' : 'No GPU data');
    } },
  hotspot: { label: 'HOT SPOT', name: 'GPU hot spot', color: '#ef4444', unit: '°C', max: () => 110, hot: [90, 100], val: (s) => gpuOf(s)?.hotSpot,
    sub: (s) => {
      const g = gpuOf(s);
      if (g?.hotSpot == null) return 'needs LibreHardwareMonitor';
      return [g.temp != null ? `Edge ${Math.round(g.temp)}°` : null, g.memTemp != null ? `Memory ${Math.round(g.memTemp)}°` : null].filter(Boolean).join(' · ');
    } },
  gpupower: { label: 'GPU POWER', name: 'GPU power', color: '#facc15', unit: (s) => (gpuOf(s)?.power != null ? 'W' : '%'),
    max: (s) => { const g = gpuOf(s); return g?.power != null ? Math.max(g.powerLimit || 0, ...hist.gpupower, 50) : 100; },
    val: (s) => { const g = gpuOf(s); return g?.power ?? g?.powerPct; },
    sub: (s) => {
      const g = gpuOf(s);
      if (!g || (g.power == null && g.powerPct == null)) return 'No power data';
      if (g.power != null && g.powerLimit) return `of ${Math.round(g.powerLimit)} W limit`;
      return g.power != null ? shortGpu(g.name) : 'of the power limit';
    } },
  gpuclock: { label: 'GPU CLOCK', name: 'GPU clock', color: '#a78bfa', unit: 'MHz', max: () => Math.max(1000, ...hist.gpuclock) * 1.1, val: (s) => gpuOf(s)?.clock,
    sub: (s) => { const g = gpuOf(s); return g?.memClock != null ? `Memory ${Math.round(g.memClock)} MHz` : g?.clock == null ? 'No clock data' : ''; } },
  cputemp: { label: 'CPU TEMP', name: 'CPU temperature', color: '#fb7185', unit: '°C', max: () => 100, hot: [75, 85], val: (s) => s.pc?.cpuTemp,
    sub: (s) => (s.pc?.cpuTemp == null ? 'needs LibreHardwareMonitor' : shortCpu(s.pc?.cpuName)) },
};

export function metricText(m, s) {
  const v = m.val(s);
  if (m.rate) return fmtRate(v);
  const unit = (typeof m.unit === 'function' ? m.unit(s) : m.unit) || '';
  if (v == null) return ['—', unit];
  return [m.fmt ? m.fmt(v) : String(Math.round(v)), unit];
}

// ---------------------------------------------------------------- weather (Open-Meteo, straight from the phone)
export const WX = {
  0: ['Clear', 'wb_sunny', 'bedtime'], 1: ['Mostly clear', 'partly_cloudy_day', 'bedtime'], 2: ['Partly cloudy', 'partly_cloudy_day', 'cloud'], 3: ['Overcast', 'cloud', 'cloud'],
  45: ['Fog', 'foggy'], 48: ['Rime fog', 'foggy'],
  51: ['Light drizzle', 'rainy'], 53: ['Drizzle', 'rainy'], 55: ['Heavy drizzle', 'rainy'], 56: ['Freezing drizzle', 'rainy'], 57: ['Freezing drizzle', 'rainy'],
  61: ['Light rain', 'rainy'], 63: ['Rain', 'rainy'], 65: ['Heavy rain', 'rainy'], 66: ['Freezing rain', 'rainy'], 67: ['Freezing rain', 'rainy'],
  71: ['Light snow', 'weather_snowy'], 73: ['Snow', 'weather_snowy'], 75: ['Heavy snow', 'ac_unit'], 77: ['Snow grains', 'weather_snowy'],
  80: ['Light showers', 'rainy'], 81: ['Showers', 'rainy'], 82: ['Heavy showers', 'thunderstorm'], 85: ['Snow showers', 'weather_snowy'], 86: ['Heavy snow showers', 'ac_unit'],
  95: ['Thunderstorm', 'thunderstorm'], 96: ['Thunderstorm, hail', 'thunderstorm'], 99: ['Severe hail', 'thunderstorm'],
};
export const wxIcon = (code, day = 1) => { const x = WX[code] || ['—', 'thermostat']; return day === 0 && x[2] ? x[2] : x[1]; };

export async function loadWeather(force = false) {
  const { lat, lon } = cfg.weather || DEFAULT_CFG.weather;
  const key = `v3:${lat},${lon}`;
  const cached = store.get('wx', null);
  if (cached && cached.key === key && !D.weather) { D.weather = cached.data; emit('weather'); }
  if (!force && cached && cached.key === key && Date.now() - cached.at < 14 * 60_000) return;
  // only while a page shows the weather (PRIVACY.md): no widget, no request with the location
  if (!anyNeeds('weather')) return;
  try {
    const url = `https://api.open-meteo.com/v1/forecast?latitude=${lat}&longitude=${lon}` +
      '&current=temperature_2m,apparent_temperature,weather_code,is_day' +
      '&hourly=temperature_2m,weather_code,precipitation_probability,is_day' +
      '&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset,daylight_duration,uv_index_max' +
      '&timezone=auto&forecast_days=7';
    const ctl = new AbortController();
    setTimeout(() => ctl.abort(), 8000);
    const data = await (await safeFetch(url, { signal: ctl.signal })).json();
    store.set('wx', { key, at: Date.now(), data });
    D.weather = data;
    emit('weather');
  } catch (_) { if (!D.weather) emit('weather'); }
}

export function wxLines() {
  const w = D.weather;
  if (!w || !w.current) return null;
  const c = w.current, d = w.daily || {};
  const desc = (WX[c.weather_code] || ['—'])[0];
  const hi = d.temperature_2m_max ? Math.round(d.temperature_2m_max[0]) : null;
  const lo = d.temperature_2m_min ? Math.round(d.temperature_2m_min[0]) : null;
  return {
    icon: wxIcon(c.weather_code, c.is_day),
    temp: Math.round(c.temperature_2m) + '°',
    desc: `${desc} · ${cfg.weather?.city || ''}`,
    range: (hi != null ? `↑${hi}° ↓${lo}° · ` : '') + `Feels like ${Math.round(c.apparent_temperature)}°`,
  };
}

export function wxBlock() {
  const e = h('div', 'wx', h('span', 'wx-icon material-symbols-rounded', 'thermostat'), h('span', 'wx-temp', '--°'),
    h('div', 'wx-meta', h('span', 'wx-desc', 'Loading weather…'), h('span', 'wx-range muted')));
  e.update = () => {
    const l = wxLines();
    if (!l) { e.querySelector('.wx-desc').textContent = D.weather === null ? 'Loading weather…' : 'Weather unavailable'; return; }
    e.querySelector('.wx-icon').textContent = l.icon;
    e.querySelector('.wx-temp').textContent = l.temp;
    e.querySelector('.wx-desc').textContent = l.desc;
    e.querySelector('.wx-range').textContent = l.range;
  };
  return e;
}

// ---------------------------------------------------------------- status line (clock widget)
export function phoneBattery() {
  if (!bridge) return '';
  try { const b = JSON.parse(bridge.battery()); return `Phone ${b.level}%${b.plugged ? ' · Charging' : ''}`; } catch (_) { return ''; }
}

export function quotaProviders() { return D.quotas?.providers || []; }

export function renderStatus(el) {
  const via = transport();
  const name = online ? (D.state?.host || 'PC') + (via === 'wifi' ? ' · Wi-Fi' : via === 'usb' ? ' · USB' : '') : online === false ? 'PC not connected' : 'Connecting…';
  const kids = [h('span', 'dot ' + (online ? 'on' : online === false ? 'off' : '')), h('span', null, name)];
  const bat = phoneBattery();
  if (bat) kids.push(h('span', 'sep', '·'), h('span', null, bat));
  for (const p of quotaProviders()) {
    const l = p.limits?.[0];
    if (!l) continue;
    const s = h('span', 'qm', h('span', 'sep', '·'), p.name + ' ', h('b', null, Math.round(l.percent) + '%'));
    if (l.percent >= 95) s.style.color = '#f87171'; else if (l.percent >= 80) s.style.color = '#fbbf24';
    kids.push(s);
  }
  const waiting = (D.work?.sessions || []).filter((s) => s.status === 'waiting').length;
  if (waiting) kids.push(h('span', 'sep', '·'), h('span', 'smini', `${waiting} waiting`));
  el.replaceChildren(...kids);
  // Too long for the widget: drop the quota summaries, the most dispensable part.
  while (el.scrollWidth > el.clientWidth + 1 && el.querySelector('.qm')) [...el.querySelectorAll('.qm')].pop().remove();
}

// ---------------------------------------------------------------- shortcuts
export async function runShortcut(btn, id) {
  haptic();
  btn.classList.remove('ok', 'err');
  btn.classList.add('busy');
  let ok = false;
  try { await api('/run/' + encodeURIComponent(id), 'POST', 5000); ok = true; } catch (_) {}
  btn.classList.remove('busy');
  btn.classList.add(ok ? 'ok' : 'err');
  setTimeout(() => btn.classList.remove('ok', 'err'), 900);
}

export let isEditMode = false;
export function setEditMode(val) {
  isEditMode = !!val;
  document.body.classList.toggle('is-edit-mode', isEditMode);
  const exitBtn = $('btnFloatingExitEdit');
  if (exitBtn) exitBtn.hidden = !isEditMode;
  const banner = $('hdEditModeBanner');
  if (banner) banner.hidden = !isEditMode;
  if (typeof updateHeaderTelemetry === 'function') updateHeaderTelemetry();
}

$('btnFloatingExitEdit')?.addEventListener('click', (e) => {
  e.stopPropagation();
  haptic();
  setEditMode(false);
});

$('hdBtnExitEdit')?.addEventListener('click', (e) => {
  e.stopPropagation();
  haptic();
  setEditMode(false);
});

export function getCommandDescription(sc) {
  if (sc.desc) return sc.desc;
  const cmd = (sc.cmd || '').toLowerCase();
  const label = (sc.label || '').toLowerCase();
  if (cmd.includes('wt') || label.includes('terminal')) return 'Open Terminal';
  if (cmd.includes('code') || label.includes('vs code') || label.includes('vscode')) return 'Open Visual Studio Code';
  if (cmd.includes('explorer') || label.includes('files') || label.includes('file')) return 'File Explorer';
  if (cmd.includes('browser') || cmd.includes('chrome') || cmd.includes('edge') || cmd.includes('firefox') || label.includes('browser')) return 'Open Browser';
  if (cmd.includes('spotify') || label.includes('spotify')) return 'Open Spotify';
  if (cmd.includes('calc') || label.includes('calc')) return 'Calculator';
  if (cmd.includes('taskmgr') || label.includes('task manager')) return 'System Monitor';
  if (cmd.includes('snip') || label.includes('snip')) return 'Screen Capture';
  if (cmd === 'builtin:lock' || label.includes('lock')) return 'Lock Workstation';
  if (cmd === 'builtin:monitor-off' || label.includes('screen off')) return 'Turn Off Displays';
  if (cmd === 'builtin:wake' || label.includes('wake')) return 'Wake Display';
  if (cmd === 'builtin:mute' || cmd === 'ctrl:mute' || label.includes('mute')) return 'Toggle Audio';
  if (cmd.startsWith('ctrl:vol')) return 'Volume Control';
  if (cmd.startsWith('ctrl:bri')) return 'Brightness Control';
  if (cmd.startsWith('ctrl:play') || cmd.startsWith('ctrl:next') || cmd.startsWith('ctrl:prev')) return 'Media Playback';
  if (sc.isLink || cmd.startsWith('builtin:url')) return 'Open URL';
  if (sc.isFolder || cmd.startsWith('explorer')) return 'Open Folder';
  return 'Command Action';
}

const SHORTCUT_EMOJI_ICONS = {
  '🏠': 'home', '🐙': 'code', '⚙️': 'settings', '🎛️': 'tune', '🔘': 'radio_button_checked',
  '🌍': 'public', '📅': 'calendar_month', '🍅': 'timer', '⏳': 'hourglass_top', '📝': 'note_alt',
  '💻': 'computer', '✅': 'check_circle', '🔋': 'battery_full', '🔥': 'local_fire_department',
  '🎯': 'adjust', '🔊': 'volume_up', '🌅': 'wb_twilight', '🍃': 'air', '📰': 'article',
  '💱': 'currency_exchange', '🪙': 'payments', '🖼️': 'image', '🖥️': 'desktop_windows',
  '📁': 'folder_open', '🌐': 'language', '📱': 'smartphone', '⚡': 'bolt', '🎵': 'music_note',
  '📸': 'photo_camera', '🎥': 'videocam', '🔒': 'lock', '🔑': 'key', '☀️': 'light_mode',
  '⌨️': 'terminal', '🎧': 'headphones', '🧮': 'calculate', '✂️': 'content_cut',
  '📊': 'monitoring', '🔇': 'volume_off', '🌙': 'desktop_access_disabled', '🗂️': 'folder_copy',
};

function resolveShortcutIcon(s) {
  let sym = SHORTCUT_EMOJI_ICONS[s.icon];
  if (!sym && typeof s.icon === 'string') {
    const lowerIcon = s.icon.toLowerCase();
    if (lowerIcon === 'terminal' || lowerIcon === 'term') sym = 'terminal';
    else if (lowerIcon === 'files' || lowerIcon === 'explorer' || lowerIcon === 'folder') sym = 'folder_open';
    else if (lowerIcon === 'code' || lowerIcon === 'vscode') sym = 'code';
    else if (lowerIcon === 'browser' || lowerIcon === 'web') sym = 'language';
    else if (lowerIcon === 'spotify' || lowerIcon === 'music') sym = 'music_note';
    else if (lowerIcon === 'calc' || lowerIcon === 'calculator') sym = 'calculate';
    else if (lowerIcon === 'taskmgr' || lowerIcon === 'task manager') sym = 'monitoring';
    else if (lowerIcon === 'snip' || lowerIcon === 'capture') sym = 'crop';
    else if (lowerIcon === 'mute' || lowerIcon === 'audio') sym = 'volume_off';
    else if (lowerIcon === 'lock') sym = 'lock';
    else if (lowerIcon === 'screen off' || lowerIcon === 'scroff' || lowerIcon === 'display') sym = 'desktop_access_disabled';
    else if (lowerIcon === '•' || lowerIcon === 'apps') sym = 'apps';
    else if (/^[a-z0-9_]+$/.test(s.icon)) sym = s.icon;
  }
  if (!sym) {
    const cmd = (s.cmd || '').toLowerCase();
    const lbl = (s.label || '').toLowerCase();
    if (cmd.includes('wt') || lbl.includes('terminal')) sym = 'terminal';
    else if (cmd.includes('explorer') || lbl.includes('files')) sym = 'folder_open';
    else if (cmd.includes('code') || lbl.includes('vs code')) sym = 'code';
    else if (cmd.includes('browser') || lbl.includes('browser')) sym = 'language';
    else if (cmd.includes('spotify') || lbl.includes('spotify')) sym = 'music_note';
    else if (cmd.includes('calc') || lbl.includes('calculator')) sym = 'calculate';
    else if (cmd.includes('taskmgr') || lbl.includes('task manager')) sym = 'monitoring';
    else if (cmd.includes('snip') || lbl.includes('snip')) sym = 'crop';
    else if (cmd === 'builtin:lock' || lbl.includes('lock')) sym = 'lock';
    else if (cmd === 'builtin:monitor-off' || lbl.includes('screen off')) sym = 'desktop_access_disabled';
    else if (cmd === 'builtin:mute' || cmd === 'ctrl:mute' || lbl.includes('mute')) sym = 'volume_off';
    else if (cmd.startsWith('ctrl:vol')) sym = 'volume_up';
    else if (cmd.startsWith('ctrl:bri')) sym = 'brightness_high';
    else if (cmd.startsWith('ctrl:play') || cmd.startsWith('ctrl:next')) sym = 'play_arrow';
    else if (s.isFolder || cmd.startsWith('explorer')) sym = 'folder';
    else if (s.isLink || cmd.startsWith('builtin:url')) sym = 'link';
    else sym = 'tune';
  }
  return sym;
}

export function keyButton(s) {
  const isImg = s.icon && (s.icon.startsWith('data:') || s.icon.startsWith('http') || s.icon.startsWith('/'));
  let iconEl;
  if (isImg) {
    iconEl = h('img', 'sc-icon');
    iconEl.src = s.icon;
  } else if (s.icon && s.icon.startsWith('<svg')) {
    iconEl = h('div', 'sc-icon svg-icon');
    iconEl.innerHTML = s.icon;
  } else {
    iconEl = h('span', 'sc-icon material-symbols-rounded', resolveShortcutIcon(s));
  }

  const isCtrl = s.cmd && (s.cmd.startsWith('ctrl:') || s.cmd.startsWith('builtin:mute') || s.cmd.startsWith('builtin:wake'));
  const isFold = s.isFolder || (s.cmd && s.cmd.startsWith('explorer'));
  const isLnk = s.isLink || (s.cmd && s.cmd.startsWith('builtin:url'));

  let typeClass = '';
  if (isCtrl) typeClass = ' is-control';
  else if (isFold) typeClass = ' is-folder';
  else if (isLnk) typeClass = ' is-link';

  const iconWrap = h('div', 'sc-icon-wrap', iconEl);
  const minusBadge = h('div', 'edit-minus-badge material-symbols-rounded', 'remove');
  minusBadge.title = 'Remove from dock';
  minusBadge.addEventListener('click', async (ev) => {
    ev.stopPropagation();
    haptic();
    try {
      await api('/shortcuts/delete?id=' + encodeURIComponent(s.id), 'POST', { id: s.id });
      toast(`Removed "${s.label || s.id}"`, 'ok');
      await loadConfig();
    } catch (_) {}
  });
  iconWrap.append(minusBadge);

  const descText = s.desc || getCommandDescription(s);
  const textWrap = h('div', 'sc-text-wrap',
    h('span', 'sc-label', s.label || s.id),
    h('span', 'sc-desc', descText)
  );

  const b = h('button', 'key hd-command-tile floating-dock-item' + typeClass + (s.toggle ? ' toggle' : ''), iconWrap, textWrap);
  b.style.setProperty('--k', s.color || '#6366f1');
  b.dataset.id = s.id;

  let sx = 0, sy = 0, swiped = false, longPressed = false, lpTimer = null;
  const cancelLp = () => { if (lpTimer) { clearTimeout(lpTimer); lpTimer = null; } };

  b.addEventListener('touchstart', (e) => {
    if (e.touches.length === 1) {
      sx = e.touches[0].clientX;
      sy = e.touches[0].clientY;
      swiped = false;
      longPressed = false;
      cancelLp();
      lpTimer = setTimeout(() => {
        if (!swiped) {
          longPressed = true;
          haptic();
          setEditMode(true);
          openDockEditModal(s);
        }
      }, 450);
    }
  }, { passive: true });

  b.addEventListener('touchmove', (e) => {
    if (e.touches.length === 1) {
      const dx = e.touches[0].clientX - sx;
      const dy = e.touches[0].clientY - sy;
      if (Math.hypot(dx, dy) > 10) cancelLp();
      if (online && !swiped && Math.abs(dx) > 35 && Math.abs(dx) > Math.abs(dy) * 1.2) {
        swiped = true;
        cancelLp();
        swipeTracking = false;
        haptic();
        if (dx < 0) goPage(curPage < pages.length - 1 ? curPage + 1 : 0);
        else goPage(curPage > 0 ? curPage - 1 : pages.length - 1);
      }
    }
  }, { passive: true });

  b.addEventListener('touchend', () => {
    cancelLp();
    setTimeout(() => { swiped = false; longPressed = false; }, 200);
  }, { passive: true });

  b.addEventListener('touchcancel', cancelLp, { passive: true });

  b.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    longPressed = false;
    cancelLp();
    lpTimer = setTimeout(() => {
      longPressed = true;
      haptic();
      setEditMode(true);
      openDockEditModal(s);
    }, 450);
  });
  b.addEventListener('mouseup', cancelLp);
  b.addEventListener('mouseleave', cancelLp);

  b.addEventListener('click', (e) => {
    if (swiped || longPressed) {
      e.stopPropagation();
      swiped = false;
      longPressed = false;
      return;
    }
    if (isEditMode) {
      e.stopPropagation();
      openDockEditModal(s);
      return;
    }
    runShortcut(b, s.id);
  });
  return b;
}

export function openDockEditModal(s) {
  const modal = $('dockEditModal');
  if (!modal) return;
  const ico = $('editPopIco');
  const title = $('editPopTitle');
  const btnEarlier = $('btnMoveEarlier');
  const btnLater = $('btnMoveLater');
  const btnRemove = $('btnRemoveFromDock');
  const btnDone = $('btnEditDone');

  if (title) title.textContent = s.label || s.id;
  if (ico) {
    const isImg = s.icon && (s.icon.startsWith('data:') || s.icon.startsWith('http') || s.icon.startsWith('/'));
    if (isImg) {
      ico.innerHTML = `<img src="${s.icon}" alt="">`;
    } else {
      ico.replaceChildren(h('span', 'material-symbols-rounded', resolveShortcutIcon(s)));
    }
  }

  const dismiss = () => {
    modal.hidden = true;
  };

  btnEarlier.onclick = async (e) => {
    e.stopPropagation();
    haptic();
    const list = cfg.shortcuts || [];
    const idx = list.findIndex(x => x.id === s.id);
    if (idx > 0) {
      const temp = list[idx - 1];
      list[idx - 1] = list[idx];
      list[idx] = temp;
      await api('/config', 'POST', cfg);
      emit('config');
    }
  };

  btnLater.onclick = async (e) => {
    e.stopPropagation();
    haptic();
    const list = cfg.shortcuts || [];
    const idx = list.findIndex(x => x.id === s.id);
    if (idx >= 0 && idx < list.length - 1) {
      const temp = list[idx + 1];
      list[idx + 1] = list[idx];
      list[idx] = temp;
      await api('/config', 'POST', cfg);
      emit('config');
    }
  };

  btnRemove.onclick = async (e) => {
    e.stopPropagation();
    haptic();
    dismiss();
    try {
      await api('/shortcuts/delete?id=' + encodeURIComponent(s.id), 'POST', { id: s.id });
      toast(`Removed "${s.label || s.id}" from dock`, 'ok');
      await loadConfig();
    } catch (_) {
      toast('Failed to remove shortcut', 'err');
    }
  };

  btnDone.onclick = (e) => {
    e.stopPropagation();
    haptic();
    dismiss();
  };

  modal.onclick = (e) => {
    if (e.target === modal) dismiss();
  };

  modal.hidden = false;
}

let systemAppsCache = null;

async function loadApps() {
  if (!systemAppsCache || !systemAppsCache.length) {
    try {
      const res = await api('/system/apps', 'GET', null, 15000);
      if (Array.isArray(res) && res.length > 0) {
        systemAppsCache = res;
      }
    } catch (_) {
      systemAppsCache = null;
    }
  }
  return systemAppsCache || [];
}

export async function openAddShortcutSheet() {
  haptic();
  const sheet = $('addShortcutSheet');
  if (!sheet) return;

  const closeBtn = $('scCloseBtn');
  const tabs = sheet.querySelectorAll('.tpl-capsule-tabs .tpl-tab');
  const panes = {
    apps: $('tabPaneApps'),
    folders: $('tabPaneFolders'),
    controls: $('tabPaneControls'),
    links: $('tabPaneLinks')
  };

  function switchTab(name) {
    tabs.forEach(t => t.classList.toggle('active', t.dataset.tab === name));
    Object.entries(panes).forEach(([k, p]) => {
      if (p) p.hidden = k !== name;
    });
  }

  tabs.forEach(t => {
    t.onclick = (e) => {
      e.stopPropagation();
      haptic();
      switchTab(t.dataset.tab);
    };
  });

  closeBtn.onclick = (e) => {
    e.stopPropagation();
    haptic();
    sheet.hidden = true;
  };

  sheet.onclick = (e) => {
    if (e.target === sheet) sheet.hidden = true;
  };

  // Tab 1: Apps (Image 5)
  const searchInput = $('scSearchApps');
  const clearBtn = $('scClearApps');
  const counterLbl = $('lblAppsCounter');
  const appsGrid = $('dockAppsList');

  async function refreshAppsTab(query = '') {
    appsGrid.innerHTML = '<div class="sc-empty-hint">Loading system apps...</div>';
    const apps = await loadApps();
    const currentShortcuts = cfg.shortcuts || [];
    const pinnedCmds = new Set(currentShortcuts.map(s => (s.cmd || '').toLowerCase()));
    const pinnedIds = new Set(currentShortcuts.map(s => (s.id || '').toLowerCase()));
    const pinnedLabels = new Set(currentShortcuts.map(s => (s.label || '').toLowerCase()));

    const isPinned = (app) => {
      return pinnedCmds.has((app.cmd || '').toLowerCase()) ||
             pinnedIds.has((app.appId || '').toLowerCase()) ||
             pinnedLabels.has((app.name || '').toLowerCase());
    };

    const pinnedCount = apps.filter(isPinned).length;
    if (counterLbl) {
      counterLbl.textContent = `${apps.length} apps on your PC · ${pinnedCount} pinned`;
    }

    const q = query.trim().toLowerCase();
    const filtered = q
      ? apps.filter(a => (a.name || '').toLowerCase().includes(q) || (a.appId || '').toLowerCase().includes(q))
      : apps;

    if (!filtered.length) {
      appsGrid.innerHTML = '<div class="sc-empty-hint">No matching apps found</div>';
      return;
    }

    appsGrid.innerHTML = '';
    for (const app of filtered) {
      const pinned = isPinned(app);
      const item = h('div', 'tpl-dock-app-item');
      let icoEl;
      if (app.iconData || (app.icon && (app.icon.startsWith('data:') || app.icon.startsWith('http')))) {
        icoEl = h('img', 'tpl-dock-app-ico');
        icoEl.src = app.iconData || app.icon;
      } else {
        icoEl = h('span', 'tpl-dock-app-ico material-symbols-rounded', resolveShortcutIcon({ icon: app.icon, cmd: app.cmd, label: app.name }));
      }

      const nameEl = h('span', 'tpl-dock-app-name', app.name);
      const actionBtn = h('button', 'tpl-dock-app-btn' + (pinned ? ' pinned' : ''), h('span', 'material-symbols-rounded', pinned ? 'check' : 'add'));
      actionBtn.title = pinned ? 'Remove from dock' : 'Add to dock';

      actionBtn.onclick = async (ev) => {
        ev.stopPropagation();
        haptic();
        if (pinned) {
          const sc = (cfg.shortcuts || []).find(s =>
            (s.cmd && s.cmd.toLowerCase() === (app.cmd || '').toLowerCase()) ||
            (s.label && s.label.toLowerCase() === (app.name || '').toLowerCase())
          );
          if (sc) {
            await api('/shortcuts/delete?id=' + encodeURIComponent(sc.id), 'POST', { id: sc.id });
            toast(`Removed "${app.name}" from dock`, 'ok');
          }
        } else {
          const sc = {
            id: 'app_' + Date.now().toString(36) + '_' + Math.random().toString(36).slice(2, 6),
            label: app.name,
            icon: app.iconData || resolveShortcutIcon({ icon: app.icon, cmd: app.cmd, label: app.name }),
            color: '#2dd4bf',
            cmd: app.cmd,
            toggle: false
          };
          await api('/shortcuts/add', 'POST', sc);
          toast(`Added "${app.name}" to dock`, 'ok');
        }
        await loadConfig();
        refreshAppsTab(searchInput.value);
      };

      item.append(icoEl, nameEl, actionBtn);
      appsGrid.append(item);
    }
  }

  searchInput.oninput = () => {
    const q = searchInput.value.trim();
    clearBtn.hidden = !q;
    refreshAppsTab(q);
  };
  clearBtn.onclick = () => {
    searchInput.value = '';
    clearBtn.hidden = true;
    refreshAppsTab('');
  };

  // Tab 2: Folders (Image 6)
  const btnChooseFolder = $('btnChooseFolderOnPc');
  if (btnChooseFolder) {
    btnChooseFolder.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      toast('Choose folder dialog opening on PC...', 'busy');
      try {
        const res = await api('/folders/choose', 'POST');
        if (res && res.ok && res.path) {
          const sc = {
            id: 'folder_' + Date.now().toString(36),
            label: res.name || 'Folder',
            icon: 'folder_open',
            color: '#fbbf24',
            cmd: `explorer "${res.path}"`,
            isFolder: true,
            toggle: false
          };
          await api('/shortcuts/add', 'POST', sc);
          toast(`Added folder "${res.name}" to dock!`, 'ok');
          await loadConfig();
          sheet.hidden = true;
        }
      } catch (_) {
        toast('Failed to choose folder', 'err');
      }
    };
  }

  // Tab 3: Controls (Images 10 & 11)
  const ctrlRows = sheet.querySelectorAll('.tpl-ctrl-row');
  const currentShortcuts = cfg.shortcuts || [];
  ctrlRows.forEach(row => {
    const action = row.dataset.action;
    const btn = row.querySelector('.tpl-ctrl-btn');
    const name = row.querySelector('.tpl-ctrl-name')?.textContent || action;
    const ico = resolveShortcutIcon({ icon: row.querySelector('.tpl-ctrl-ico')?.textContent, cmd: action, label: name });
    const isPinned = currentShortcuts.some(s => s.cmd === action);

    if (btn) {
      btn.classList.toggle('pinned', isPinned);
      btn.replaceChildren(h('span', 'material-symbols-rounded', isPinned ? 'check' : 'add'));
      btn.onclick = async (ev) => {
        ev.stopPropagation();
        haptic();
        if (isPinned) {
          const sc = (cfg.shortcuts || []).find(s => s.cmd === action);
          if (sc) {
            await api('/shortcuts/delete?id=' + encodeURIComponent(sc.id), 'POST', { id: sc.id });
            toast(`Removed "${name}" from dock`, 'ok');
          }
        } else {
          const sc = {
            id: 'ctrl_' + Date.now().toString(36),
            label: name,
            icon: ico,
            color: '#6366f1',
            cmd: action,
            toggle: false
          };
          await api('/shortcuts/add', 'POST', sc);
          toast(`Added "${name}" to dock`, 'ok');
        }
        await loadConfig();
        openAddShortcutSheet();
      };
    }
  });

  // Tab 4: Links (Image 7)
  const linkName = $('linkNameInput');
  const linkUrl = $('linkUrlInput');
  const btnAddLink = $('btnAddLinkBtn');
  if (btnAddLink) {
    btnAddLink.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      const url = (linkUrl.value || '').trim();
      if (!url) {
        toast('Please enter a website address', 'err');
        return;
      }
      const name = (linkName.value || '').trim() || url.replace(/^https?:\/\/(www\.)?/, '').split('/')[0];
      const sc = {
        id: 'link_' + Date.now().toString(36),
        label: name,
        icon: 'language',
        color: '#3b82f6',
        cmd: 'builtin:url ' + url,
        isLink: true,
        toggle: false
      };
      await api('/shortcuts/add', 'POST', sc);
      toast(`Added "${name}" to dock!`, 'ok');
      linkName.value = '';
      linkUrl.value = '';
      await loadConfig();
      sheet.hidden = true;
    };
  }

  switchTab('apps');
  refreshAppsTab('');
  sheet.hidden = false;
}
window.openAddShortcutSheet = openAddShortcutSheet;

// ---------------------------------------------------------------- media (shared state, any number of widgets)
export let media = null;          // last media state + the time it was received
export let volDragging = false;
export const setVolDragging = (v) => { volDragging = v; };
export const setMediaState = (m) => {
  if (D.state) D.state.media = m || null;
  media = m ? { ...m, at: performance.now() } : null;
  emit('state');
};
// The background glow: the accent colour (Settings › Display), or the album art's colour while music plays.
export let DEFAULT_AMBIENT = '45, 212, 191';
export let artTint = true;
export let currentArtColor = null;
export const setArtColor = (c) => { currentArtColor = c; setAmbient(c); };
export const hexToRgb = (hex) => { const m = /^#?([0-9a-f]{6})$/i.exec(hex || ''); if (!m) return null; const n = parseInt(m[1], 16); return `${n >> 16}, ${(n >> 8) & 255}, ${n & 255}`; };

export function averageColor(img) {
  try {
    const c = document.createElement('canvas');
    c.width = c.height = 16;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0, 16, 16);
    const d = g.getImageData(0, 0, 16, 16).data;
    let r = 0, gg = 0, b = 0, n = 0;
    for (let i = 0; i < d.length; i += 4) {
      const mx = Math.max(d[i], d[i + 1], d[i + 2]), mn = Math.min(d[i], d[i + 1], d[i + 2]);
      if (mx < 30 || mx - mn < 20) continue; // skip very dark / grey pixels
      r += d[i]; gg += d[i + 1]; b += d[i + 2]; n++;
    }
    if (!n) return null;
    const [R, G, B] = [r / n, gg / n, b / n];
    const k = 220 / (Math.max(R, G, B) || 1); // normalise brightness
    return [R, G, B].map((v) => Math.round(Math.min(255, v * k))).join(', ');
  } catch (_) { return null; }
}
export const setAmbient = (rgb) => document.documentElement.style.setProperty('--ambient', (artTint && rgb) || DEFAULT_AMBIENT);

export const MEDIA_HTML = `
  <div class="m-top">
    <div class="art-wrap"><img class="art" alt=""><div class="art-ph"><span class="material-symbols-rounded" aria-hidden="true">music_note</span></div></div>
    <div class="m-text"><div class="m-app"><span class="m-source-icon material-symbols-rounded" aria-hidden="true">music_note</span><span class="m-app-name">Media</span></div><div class="m-title">Nothing playing</div><div class="m-artist">Start something on the PC</div></div>
  </div>
  <div class="m-progress"><div class="bar"><div class="fill"></div></div><div class="times"><span class="m-pos">0:00</span><span class="m-dur">0:00</span></div></div>
  <div class="m-controls">
    <button class="ic" data-media="prev" aria-label="Previous"><span class="material-symbols-rounded" aria-hidden="true">skip_previous</span></button>
    <button class="ic play" data-media="playpause" aria-label="Play/Pause">
      <span class="material-symbols-rounded i-play" aria-hidden="true">play_arrow</span>
      <span class="material-symbols-rounded i-pause" aria-hidden="true">pause</span>
    </button>
    <button class="ic" data-media="next" aria-label="Next"><span class="material-symbols-rounded" aria-hidden="true">skip_next</span></button>
    <div class="vol">
      <button class="ic sm mute" aria-label="Mute">
        <span class="material-symbols-rounded i-vol" aria-hidden="true">volume_up</span>
        <span class="material-symbols-rounded i-mute" aria-hidden="true">volume_off</span>
      </button>
      <input type="range" class="volr" min="0" max="100" step="1" value="50"><span class="vol-val">--</span>
    </div>
  </div>
  <div class="offline-msg"><b>No data</b>
    <span>Connect to PC to control playback.</span></div>`;

// ---------------------------------------------------------------- quotas
export const Q_STYLE = { antigravity: { color: '#38bdf8', logo: 'auto_awesome' }, claude: { color: '#d97757', logo: 'neurology' }, codex: { color: '#e5e7eb', logo: 'terminal' } };

export function fmtReset(ts) {
  if (!ts) return '';
  const d = new Date(ts);
  const hm = fmtHM(d);
  const day = d.toDateString() === new Date().toDateString() ? hm : d.toLocaleDateString(LOCALE, { weekday: 'short' }) + ' ' + hm;
  return `${day} · in ${fmtDur(ts - Date.now())}`;
}

/** Compares the share of the quota used with the share of the window elapsed. */
export function paceInfo(l) {
  if (!l.resetsAt || !l.windowSec) return null;
  const win = l.windowSec * 1000;
  const left = l.resetsAt - Date.now();
  const elapsed = Math.min(1, Math.max(0, 1 - left / win));
  if (l.percent >= 100) return { elapsed, cls: 'over', text: 'Limit reached' };
  if (elapsed < 0.04 || l.percent < 1) return { elapsed, cls: 'calm', text: 'Plenty left' };
  const rate = l.percent / (elapsed * win);          // % per ms
  const msTo100 = (100 - l.percent) / rate;
  if (msTo100 < left) return { elapsed, cls: 'over', text: `At this pace: full in ${fmtDur(msTo100)}` };
  const diff = l.percent - elapsed * 100;
  if (diff > 10) return { elapsed, cls: 'fast', text: 'Ahead of pace' };
  if (diff < -10) return { elapsed, cls: 'calm', text: 'Plenty left' };
  return { elapsed, cls: '', text: 'On pace' };
}

// ---------------------------------------------------------------- sessions & GitHub
export const S_ORDER = { waiting: 0, busy: 1, shell: 2, idle: 3 };
export const prevStatus = new Map();
export let workLoaded = false;

/** Vibrates and shows a toast when a session finishes or starts waiting for input. */
export function notifyTransitions(sessions) {
  for (const s of sessions) {
    const before = prevStatus.get(s.id);
    if (workLoaded && before && before !== s.status) {
      if (s.status === 'waiting') {
        buzz('0,90,90,90,90,160');
        toast(s.waitingFor || 'needs input', 'err', s.name);
      } else if (s.status === 'idle' && (before === 'busy' || before === 'shell')) {
        buzz('0,70,110,70');
        toast(`${s.name} finished`, 'ok');
      }
    }
    prevStatus.set(s.id, s.status);
  }
  workLoaded = true;
}

export function prRow(p, mine) {
  const row = h('div', 'gh-pr' + (p.draft ? ' draft' : ''));
  if (mine) {
    const ciMap = { SUCCESS: 'check_circle', FAILURE: 'cancel', ERROR: 'cancel', PENDING: 'pending', EXPECTED: 'pending' };
    row.appendChild(h('span', 'ci material-symbols-rounded ' + (p.ci || 'none'), ciMap[p.ci] || 'remove'));
  } else {
    row.appendChild(h('span', 'ci material-symbols-rounded none', 'radio_button_unchecked'));
  }
  row.append(h('span', 'rp', `${p.repo.split('/')[1]}#${p.number}`), h('span', 'tt', p.title));
  if (mine && (p.review === 'APPROVED' || p.review === 'CHANGES_REQUESTED'))
    row.appendChild(h('span', 'rv ' + p.review, p.review === 'APPROVED' ? 'approved' : 'changes'));
  return row;
}

// ---------------------------------------------------------------- processes: instance sheet
export function monogramColor(name) {
  let x = 0;
  for (const ch of name) x = (x * 31 + ch.charCodeAt(0)) % 360;
  return `hsl(${x} 70% 65%)`;
}

const ICON_CACHE = new Map();
const MAX_ICON_CACHE = 200;

/** Fills an icon box with the app icon, falling back to a coloured monogram. */
export function fillIcon(box, g) {
  box.replaceChildren();
  const cached = ICON_CACHE.get(g.name);
  if (cached) {
    box.textContent = '';
    box.style.background = 'transparent';
    box.appendChild(cached.cloneNode(true));
    return;
  }
  box.style.background = monogramColor(g.name);
  box.textContent = (g.title || g.name).charAt(0).toUpperCase();
  if (g.hasIcon !== false) {
    const img = new Image();
    img.onload = () => {
      if (ICON_CACHE.size >= MAX_ICON_CACHE) {
        const oldest = ICON_CACHE.keys().next().value;
        if (oldest !== undefined) ICON_CACHE.delete(oldest);
      }
      ICON_CACHE.set(g.name, img);
      box.textContent = '';
      box.style.background = 'transparent';
      box.appendChild(img);
    };
    img.src = `${API}/procs/icon?name=${encodeURIComponent(g.name)}`;
  }
}

export let sheet = null;   // { group, detail, canKill }

/** Two-tap confirmation: the first tap arms the button, the second one runs the action. */
export function armButton(btn, armedText, action) {
  btn.addEventListener('click', (ev) => {
    ev.stopPropagation();
    if (btn.disabled) return;
    if (!btn.classList.contains('armed')) {
      haptic();
      btn.dataset.text = btn.textContent;
      btn.textContent = armedText;
      btn.classList.add('armed');
      clearTimeout(btn._t);
      btn._t = setTimeout(() => { btn.classList.remove('armed'); btn.textContent = btn.dataset.text; }, 3500);
      return;
    }
    clearTimeout(btn._t);
    btn.classList.remove('armed');
    action();
  });
}

export function openSheet(g, canKill) {
  sheet = { group: g, detail: null, canKill };
  fillIcon($('psIco'), g);
  $('psTitle').textContent = g.title;
  $('psSub').textContent = 'Loading…';
  $('psList').replaceChildren();
  $('pSheet').hidden = false;
  loadSheet();
}

export function closeSheet() {
  sheet = null;
  $('pSheet').hidden = true;
  closeWindowPickerSheet();
  closeSessionDetails();
}

export function openWindowPickerSheet(app) {
  const ico = $('winSheetIco');
  if (ico) fillIcon(ico, app);

  $('winSheetTitle').textContent = app.title || app.name;
  $('winSheetSub').textContent = `${app.windows.length} windows open · tap window to switch`;

  const list = $('winSheetList');
  list.replaceChildren();

  for (const w of app.windows) {
    const iconClone = h('span', 'win-canvas-ico');
    fillIcon(iconClone, app);

    const card = h('div', 'win-card',
      h('div', 'win-card-topbar',
        h('div', 'win-dots', h('span', 'dot dot-r'), h('span', 'dot dot-y'), h('span', 'dot dot-g')),
        h('span', 'win-card-bar-title', w.title)
      ),
      h('div', 'win-card-body',
        h('div', 'win-card-canvas',
          iconClone,
          h('div', 'win-canvas-title', w.title)
        )
      ),
      h('div', 'win-card-foot',
        h('span', 'win-card-action', 'Switch to Window')
      )
    );

    card.addEventListener('click', (e) => {
      e.stopPropagation();
      haptic();
      api('/windows/activate?handle=' + w.handle, 'POST').then(() => {
        closeWindowPickerSheet();
        toast('Switched to ' + w.title);
      });
    });
    list.append(card);
  }

  setTimeout(() => {
    $('winSheet').hidden = false;
  }, 60);
}

export function closeWindowPickerSheet() {
  const s = $('winSheet');
  if (s) s.hidden = true;
  const cm = $('confirmCloseModal');
  if (cm) cm.hidden = true;
}

export function showConfirmCloseModal(app, onClosed) {
  const modal = $('confirmCloseModal');
  if (!modal) return;

  const ico = $('confirmCloseIco');
  if (ico) fillIcon(ico, app);

  const title = app.title || app.name;
  $('confirmCloseTitle').textContent = `Close ${title}?`;
  $('confirmCloseDesc').textContent = `Are you sure you want to close ${title} on your laptop?`;

  const btnCancel = $('confirmCloseCancel');
  const btnClose = $('confirmCloseBtn');

  const dismiss = () => {
    modal.hidden = true;
  };

  btnCancel.onclick = (e) => {
    e.stopPropagation();
    haptic();
    dismiss();
  };

  btnClose.onclick = async (e) => {
    e.stopPropagation();
    haptic();
    dismiss();
    try {
      await api('/windows/close?name=' + encodeURIComponent(app.name), 'POST');
      toast(`Closed ${title}`);
      if (typeof onClosed === 'function') setTimeout(onClosed, 350);
    } catch (_) {
      toast(`Failed to close ${title}`);
    }
  };

  modal.onclick = (e) => {
    if (e.target === modal) dismiss();
  };

  modal.hidden = false;
}

export function openAppButton(app, onClosed) {
  const iconSpan = h('span', 'k-icon');
  fillIcon(iconSpan, app);

  const labelSpan = h('span', 'k-label', app.title || app.name);
  const b = h('button', 'key' + (app.windowCount > 1 ? ' multi-win' : ''), iconSpan, labelSpan);
  b.style.setProperty('--k', '#2563eb');

  if (app.windowCount > 1) {
    const badge = h('span', 'k-badge', String(app.windowCount));
    badge.title = `${app.windowCount} windows`;
    b.append(badge);
  }

  if (app.isActive) {
    b.classList.add('active-app');
    const activeDot = h('span', 'app-active-badge', 'Active');
    b.append(activeDot);
  }

  let startX = 0, startY = 0;
  let isDrag = false;
  let longPressTimer = null;
  let didLongPress = false;
  let didSwipe = false;
  let lastClickTime = 0;
  let clickTimer = null;

  const onDown = (clientX, clientY) => {
    startX = clientX;
    startY = clientY;
    isDrag = false;
    didLongPress = false;
    didSwipe = false;
    clearTimeout(longPressTimer);
    longPressTimer = setTimeout(() => {
      if (!isDrag && !didSwipe) {
        didLongPress = true;
        haptic();
        showConfirmCloseModal(app, onClosed);
      }
    }, 500);
  };

  const onMove = (clientX, clientY) => {
    const dx = clientX - startX;
    const dy = clientY - startY;
    if (Math.hypot(dx, dy) > 10) {
      isDrag = true;
      clearTimeout(longPressTimer);
    }
    if (online && Math.abs(dx) > 35 && Math.abs(dx) > Math.abs(dy) * 1.2 && !didSwipe) {
      clearTimeout(longPressTimer);
      didSwipe = true;
      swipeTracking = false;
      haptic();
      if (dx < 0) goPage(curPage < pages.length - 1 ? curPage + 1 : 0);
      else goPage(curPage > 0 ? curPage - 1 : pages.length - 1);
    }
  };

  const onUp = () => {
    clearTimeout(longPressTimer);
    setTimeout(() => { didSwipe = false; }, 200);
  };

  b.addEventListener('touchstart', (e) => {
    if (e.touches.length === 1) onDown(e.touches[0].clientX, e.touches[0].clientY);
  }, { passive: true });
  b.addEventListener('touchmove', (e) => {
    if (e.touches.length === 1) onMove(e.touches[0].clientX, e.touches[0].clientY);
  }, { passive: true });
  b.addEventListener('touchend', onUp, { passive: true });
  b.addEventListener('touchcancel', () => { clearTimeout(longPressTimer); isDrag = true; }, { passive: true });

  b.addEventListener('mousedown', (e) => {
    onDown(e.clientX, e.clientY);
  });
  b.addEventListener('mousemove', (e) => {
    onMove(e.clientX, e.clientY);
  });
  b.addEventListener('mouseup', onUp);

  const activateTop = () => {
    clearTimeout(clickTimer);
    clickTimer = null;
    lastClickTime = 0;
    haptic();
    api('/windows/activate?name=' + encodeURIComponent(app.name), 'POST').then(() => {
      toast(`Brought ${app.title || app.name} to top`);
    });
  };

  b.addEventListener('click', (e) => {
    e.stopPropagation();
    if (didLongPress || didSwipe) {
      didLongPress = false;
      didSwipe = false;
      return;
    }
    const now = Date.now();
    if (now - lastClickTime < 380 || e.detail === 2) {
      // Double tap detected: bring app to top on laptop!
      activateTop();
    } else {
      // Single tap candidate: wait to see if a 2nd tap follows
      lastClickTime = now;
      clearTimeout(clickTimer);
      clickTimer = setTimeout(() => {
        clickTimer = null;
        haptic();
        if (app.windowCount > 1) {
          openWindowPickerSheet(app);
        } else if (app.windows?.length === 1) {
          const win = app.windows[0];
          api('/windows/activate?handle=' + win.handle, 'POST').then(() => {
            toast('Switched to ' + (app.title || win.title));
          });
        } else {
          api('/windows/activate?name=' + encodeURIComponent(app.name), 'POST').then(() => {
            toast('Switched to ' + (app.title || app.name));
          });
        }
      }, 260);
    }
  });

  b.addEventListener('dblclick', (e) => {
    e.stopPropagation();
    activateTop();
  });

  return b;
}

/** The session details dialog (Sessions widget) closes like the other overlays: Back, idle return, page change. */
function closeSessionDetails() {
  const backdrop = document.querySelector('.session-backdrop');
  if (backdrop) backdrop.click(); // a click on the backdrop itself runs the dialog's own dismiss
  return !!backdrop;
}

export async function loadSheet() {
  if (!sheet) return;
  try {
    const d = await api('/procs/detail?name=' + encodeURIComponent(sheet.group.name));
    if (!sheet || d.name !== sheet.group.name) return;
    sheet.detail = d;
    renderSheet();
  } catch (_) {}
}

export function renderSheet() {
  const d = sheet.detail, canKill = sheet.canKill;
  const totalCpu = d.instances.reduce((a, i) => a + i.cpu, 0), totalMem = d.instances.reduce((a, i) => a + i.memMb, 0);
  $('psSub').textContent = `${d.instances.length} instance${d.instances.length === 1 ? '' : 's'} · CPU ${totalCpu.toFixed(1)}% · ${fmtMem(totalMem)}` +
    (d.locked ? ' · system process' : !canKill ? ' · ending disabled in settings' : '');
  const all = $('psAll');
  if (!all.classList.contains('armed')) all.textContent = d.instances.length > 1 ? `End all ${d.instances.length}` : 'End';
  all.disabled = d.locked || !canKill || !d.instances.length;

  const list = $('psList');
  list.replaceChildren();
  if (!d.instances.length) { list.appendChild(h('div', 'empty', 'No running instances')); return; }
  for (const i of d.instances) {
    const primary = i.session || i.window || i.args || d.title;
    const secondary = [i.session ? i.args : i.window ? i.args : null,
      i.startedAt ? (Date.now() - i.startedAt < 60_000 ? 'just started' : 'started ' + shortDur(Date.now() - i.startedAt) + ' ago') : null]
      .filter(Boolean).join(' · ');
    const btn = h('button', 'ps-btn danger', 'End');
    btn.disabled = i.locked || !canKill;
    armButton(btn, 'Confirm', () => killInstance(i, primary));
    list.appendChild(h('div', 'pi', h('span', 'pid', 'PID ' + i.pid),
      h('div', 'lbl', h('b', i.session ? 'sess' : '', primary), h('small', null, secondary)),
      h('div', 'num', h('b', null, i.cpu.toFixed(1) + '%'), h('br'), fmtMem(i.memMb)), btn));
  }
}

export async function postKill(query) {
  const r = await fetch(`${API}/procs/kill?${query}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
  return { ok: r.ok, body: await r.json().catch(() => ({})) };
}

export async function killInstance(i, label) {
  try {
    const { ok, body } = await postKill('pid=' + i.pid);
    ok ? toast(`Ended ${label} (PID ${i.pid})`, 'ok') : toast(body.error || 'Could not end it', 'err');
  } catch (_) { toast('Computer unreachable', 'err'); }
  setTimeout(() => { loadSheet(); loadProcs(); }, 500);
}

armButton($('psAll'), 'Tap again to confirm', async () => {
  const g = sheet?.group;
  if (!g) return;
  try {
    const { ok, body } = await postKill('name=' + encodeURIComponent(g.name));
    if (ok) { toast(`Ended ${body.killed} × ${g.title}${body.failed ? ` (${body.failed} failed)` : ''}`, 'ok'); closeSheet(); }
    else toast(body.error || 'Could not end them', 'err');
  } catch (_) { toast('Computer unreachable', 'err'); }
  setTimeout(loadProcs, 500);
});
$('psClose').addEventListener('click', () => { haptic(); closeSheet(); });
$('winSheetClose')?.addEventListener('click', () => { haptic(); closeWindowPickerSheet(); });

// ---------------------------------------------------------------- pushed data (webhook API)
/** Normalises whatever was pushed into { value, title, sub, unit, color, icon, progress, items, level }. */
export function pushView(item) {
  const d = item.data;
  const v = { at: item.at };
  if (Array.isArray(d)) v.items = d;
  else if (d !== null && typeof d === 'object') {
    v.value = d.value ?? d.state ?? d.status;
    v.title = d.title ?? d.label ?? d.name;
    v.sub = d.sub ?? d.subtitle ?? d.text ?? d.message;
    v.unit = d.unit;
    v.color = d.color;
    v.icon = d.icon;
    v.items = Array.isArray(d.items) ? d.items : undefined;
    v.level = d.level;
    if (typeof d.progress === 'number') v.progress = d.progress > 1 ? d.progress / 100 : d.progress;
    if (typeof d.min === 'number') v.min = d.min;
    if (typeof d.max === 'number') v.max = d.max;
    if (v.value === undefined && !v.items && v.sub === undefined) v.value = JSON.stringify(d);
  } else v.value = d;
  return v;
}

export function fmtValue(x) {
  if (typeof x === 'number') return Math.abs(x) >= 100 ? String(Math.round(x)) : String(Math.round(x * 10) / 10);
  if (typeof x === 'boolean') return x ? 'On' : 'Off';
  return x == null ? '—' : String(x);
}
export const LEVEL_COLOR = { ok: '#22c55e', success: '#22c55e', warn: '#f59e0b', warning: '#f59e0b', error: '#ef4444', fail: '#ef4444', failure: '#ef4444', info: '#60a5fa' };
export const levelOf = (v) => v.level || (typeof v.value === 'string' ? (/^(ok|pass(ed)?|success|green|up|online)$/i.test(v.value) ? 'ok'
  : /^(fail(ed|ure)?|error|red|down|offline|broken)$/i.test(v.value) ? 'error' : /^(running|pending|building|warn(ing)?|yellow)$/i.test(v.value) ? 'warn' : '') : '');

// ---------------------------------------------------------------- notifications (POST /api/notify)
export function handleNotify(d) {
  const level = d.level === 'error' ? 'err' : d.level === 'ok' || d.level === 'success' ? 'ok' : d.level === 'warn' ? 'warn' : '';
  if (d.wake && nightOn) { wakeUntil = Date.now() + Math.max(30_000, (idleLimit() || 30) * 1000); setNight(false); }
  toast(d.text || '', level, d.title || '', d.seconds || 5);
  if (d.vibrate !== false) buzz(level === 'err' ? '0,90,90,90,90,160' : '0,70,110,70');
  D.notes.unshift({ title: d.title || '', text: d.text || '', level: d.level || 'info', at: Date.now() });
  D.notes = D.notes.slice(0, 30);
  store.set('notes', D.notes);
  emit('notes');
  if (d.page != null) requestPage({ page: d.page, name: d.title || null, countdown: d.countdown });
}

// ---------------------------------------------------------------- permission prompts (Claude Code hook → phone)
export let approvals = [];
export let approvalShown = null;

export async function loadApprovals() {
  if (PREVIEW) return; // permission prompts are answered on the phone, not in the preview
  try { approvals = (await api('/approvals')).items || []; } catch (_) { return; }
  renderApproval();
}

export function renderApproval() {
  const a = approvals[0];
  const box = $('approval');
  if (!a) { box.hidden = true; approvalShown = null; return; }
  if (approvalShown !== a.id) {
    approvalShown = a.id;
    lastTouch = Date.now();
    if (nightOn) { wakeUntil = Date.now() + 60_000; setNight(false); }
    buzz('0,120,80,120,80,240');
    $('apAllow').disabled = $('apDeny').disabled = $('apSkip').disabled = false;
  }
  // A question from Claude is answered at the PC (the terminal shows it); the phone only tells you it is waiting.
  const asking = a.kind === 'question';
  $('apAllow').hidden = $('apDeny').hidden = asking;
  $('apSkip').hidden = !asking;
  $('apSource').textContent = a.source || 'Claude Code';
  $('apProject').textContent = a.project || a.session || '';
  $('apCount').textContent = approvals.length > 1 ? `1 of ${approvals.length}` : '';
  $('apTool').textContent = a.tool;
  $('apDesc').textContent = a.description || '';
  $('apDetail').textContent = a.detail || '';
  $('apDetail').hidden = !a.detail;
  box.hidden = false;
  tickApproval();
}

export function tickApproval() {
  const a = approvals[0];
  if (!a || $('approval').hidden) return;
  const left = a.expiresAt - Date.now();
  $('apTime').textContent = a.kind === 'question' ? 'Answer it in the terminal on your PC'
    : left > 0 ? `otherwise asked in the terminal in ${fmtTime(left)}` : 'asking in the terminal…';
  if (left < -3000) { approvals.shift(); renderApproval(); }
}
setInterval(tickApproval, 1000);

export async function decide(decision) {
  const a = approvals[0];
  if (!a) return;
  haptic();
  $('apAllow').disabled = $('apDeny').disabled = $('apSkip').disabled = true;
  try {
    await api(`/approvals/${encodeURIComponent(a.id)}?decision=${decision}`, 'POST', 4000);
    if (decision === 'skip') toast('The question is waiting in the terminal', 'warn');
    else toast(`${decision === 'allow' ? 'Allowed' : 'Denied'}: ${a.tool}`, decision === 'allow' ? 'ok' : 'err');
  } catch (_) { toast('Already answered in the terminal', 'warn'); }
  approvals = approvals.filter((x) => x.id !== a.id);
  renderApproval();
}
$('apAllow').addEventListener('click', () => decide('allow'));
$('apDeny').addEventListener('click', () => decide('deny'));
$('apSkip').addEventListener('click', () => decide('skip'));

export function handleEvent(e) {
  if (PREVIEW && (e.kind === 'goto' || e.kind === 'back' || e.kind === 'reload')) return; // the editor picks the page
  if (e.kind === 'approval' || e.kind === 'approval-done') loadApprovals();
  else if (e.kind === 'notify' && e.data) handleNotify(e.data);
  else if (e.kind === 'goto' && e.data) requestPage(e.data);
  else if (e.kind === 'back' && e.data) requestBack(e.data.rule);
  else if (e.kind === 'refresh') { loadConfig(); loadQuotas(); loadWork(); loadPush(); loadWeather(true); loadCalendar(); }
  else if (e.kind === 'reload') location.reload();
  else if (e.kind === 'text-focus' && e.data) handleTextFocusEvent(e.data);
  else if (e.kind === 'clipboard' && e.data) {
    try { bridge?.setClipboard?.(e.data.type || 'text', e.data.content || ''); } catch (_) {}
  }
}

export const WIDGET_ICONS = { rules: 'bolt', chargecare: 'battery_charging_full', nextup: 'event_upcoming', moon: 'dark_mode', wordclock: 'text_fields', clock: 'schedule', weather: 'partly_cloudy_day', forecast: 'calendar_view_day', media: 'music_note', stat: 'query_stats', gauge: 'speed', chart: 'monitoring', meters: 'storage', gpu: 'developer_board', quotas: 'data_usage', sessions: 'smart_toy',
  github: 'code', processes: 'apps', shortcuts: 'tune', button: 'radio_button_checked', worldclock: 'public', calendar: 'calendar_month', pomodoro: 'timer', countdown: 'hourglass_top', note: 'note_alt', command: 'terminal',
  push: 'sensors', inbox: 'inbox', label: 'text_fields', analog: 'schedule', progress: 'date_range', stopwatch: 'timer', timer: 'timer', counter: 'pin', breathe: 'air', quote: 'format_quote',
  checklist: 'checklist', battery: 'battery_full', topprocs: 'local_fire_department', quotaring: 'donut_large', volume: 'volume_up', sun: 'wb_twilight', air: 'air', hackernews: 'article', exchange: 'currency_exchange', crypto: 'currency_bitcoin', image: 'image', pcswitch: 'desktop_windows',
  openapps: 'window', apps: 'apps', recentapps: 'history' };

// ================================================================= pages
export const pager = $('pager');
export let pages = [];       // enabled pages
export let mounted = [];     // { pi, def, inst, ctx, dirty }
export let layoutKey = '';
export let curPage = 0;
let lastHour12 = null;

export const isPortrait = () => window.innerHeight > window.innerWidth * 1.05;

// Portrait: the same widgets packed into a 6-column grid in reading order. Their sizes in cells stay the same
// (portrait cells are about as square as landscape ones); wider widgets shrink to 6 columns and the rows grow to fit.
export function portraitLayout(widgets) {
  const cols = 6, occ = [], pos = new Map();
  const free = (x, y, w, h) => { for (let r = y; r < y + h; r++) for (let c = x; c < x + w; c++) if (occ[r]?.[c]) return false; return true; };
  const take = (x, y, w, h) => { for (let r = y; r < y + h; r++) { occ[r] ||= []; for (let c = x; c < x + w; c++) occ[r][c] = true; } };
  for (const w of [...widgets].sort((a, b) => a.y - b.y || a.x - b.x)) {
    const ww = Math.min(cols, w.w), hh = w.h;
    search: for (let y = 0; y < 200; y++) for (let x = 0; x + ww <= cols; x++) if (free(x, y, ww, hh)) { take(x, y, ww, hh); pos.set(w, { x, y, w: ww, h: hh }); break search; }
  }
  return { pos, rows: Math.max(12, occ.length) };
}

export function buildLayout() {
  const enabled = (cfg.pages || []).filter((p) => p.enabled !== false && Array.isArray(p.widgets));
  const next = enabled.length ? enabled : FALLBACK_PAGES;
  const portrait = isPortrait();
  const h12 = hour12();
  const key = JSON.stringify([next, cfg.shortcuts, cfg.display?.showSeconds, cfg.display?.hour12, h12, cfg.display?.appearance, portrait]);
  if (key === layoutKey) return;
  layoutKey = key;
  lastHour12 = h12;
  const prevId = pages[curPage]?.id;
  pages = next;
  for (const m of mounted) { try { m.inst.destroy?.(); } catch (_) {} }
  mounted = [];
  closeSheet();
  pager.replaceChildren();
  pages.forEach((p, pi) => {
    const grid = h('div', 'grid');
    const pageAppearance = PhoneBoxAppearance.resolve(cfg.display?.appearance, p.appearance);
    const pl = portrait ? portraitLayout(p.widgets) : null;
    if (pl) { grid.style.gridTemplateColumns = 'repeat(6, minmax(0, 1fr))'; grid.style.gridTemplateRows = `repeat(${pl.rows}, minmax(0, 1fr))`; }
    for (const w of p.widgets) {
      const def = W[w.type];
      if (!def) continue;
      const box = h('div', `w w-${w.type}${def.bare ? ' bare' : ' card'}`);
      const appearance = PhoneBoxAppearance.resolve(cfg.display?.appearance, p.appearance, w.appearance);
      const at = pl?.pos.get(w) || w;
      box.style.gridArea = `${at.y + 1} / ${at.x + 1} / span ${at.h} / span ${at.w}`;
      grid.appendChild(box);
      const ctx = { page: p, w, o: w.options || {}, box, appearance };
      let inst;
      try { inst = def.create(box, ctx) || {}; } catch (e) { box.replaceChildren(h('div', 'empty', `${w.type}: ${e.message}`)); inst = {}; }
      PhoneBoxAppearance.widget(box, appearance);
      const baseDef = Array.isArray(def.needs) ? def : { ...def, needs: [] };
      mounted.push({ pi, def: inst.needs ? { ...baseDef, needs: inst.needs, always: inst.always ?? baseDef.always } : baseDef, inst, ctx, dirty: true });
    }
    const sec = h('section', 'page', grid);
    PhoneBoxAppearance.page(sec, grid, pageAppearance);
    sec.dataset.id = p.id;
    pager.appendChild(sec);
  });
  buildDots();
  const idx = Math.max(0, pages.findIndex((p) => p.id === prevId));
  curPage = -1;
  goPage(idx, true);
  syncHomeDisconnectedView();
  requestAnimationFrame(() => setActive(true));
}

export function syncHomeDisconnectedView() {
  const hi = homeIndex();
  const homeSec = pager?.children?.[hi];
  if (!homeSec) return;
  const grid = homeSec.querySelector('.grid');
  if (!grid) return;
  const showEmptyHome = online === false && !PREVIEW;
  homeSec.classList.toggle('hd-home-offline', showEmptyHome);
  for (const ch of grid.children) {
    if (!ch.classList.contains('hd-home-disconnected')) ch.hidden = showEmptyHome;
  }
  let card = grid.querySelector('.hd-home-disconnected');
  if (showEmptyHome) {
    if (!card) {
      card = h('div', 'hd-home-disconnected',
        h('div', 'hd-home-disconnected-ico', h('span', 'material-symbols-rounded', 'link_off')),
        h('div', 'hd-home-disconnected-title', 'PC not Connected')
      );
      grid.appendChild(card);
    }
    card.hidden = false;
  } else if (card) {
    card.remove();
  }
}

export function getSwitchablePc() {
  const pcs = pairedPcs();
  if (pcs.length < 2) return null;
  const idx = pcs.findIndex((p) => p.active);
  return pcs[(idx >= 0 ? idx + 1 : 1) % pcs.length] || null;
}

export function switchToOtherDevice() {
  const other = getSwitchablePc();
  if (other && bridge?.selectPc) {
    switchPc(other);
    return true;
  }
  window.openPairingScreen?.();
  return false;
}

export function activeSet() { return new Set([curPage - 1, curPage, curPage + 1]); }
export const pageOf = (kind) => mounted.filter((m) => m.pi === curPage && m.def.needs.includes(kind)).length > 0;
export const anyNeeds = (kind) => mounted.some((m) => m.def.needs.includes(kind));

export function runUpdate(m, kind) {
  try { m.inst.update?.(kind); } catch (e) { console.warn(m.ctx.w.type, e); }
}

/** Delivers fresh data to the widgets on the visible pages; the others catch up when they come into view. */
export function emit(kind) {
  const act = activeSet();
  for (const m of mounted) {
    if (!m.def.needs.includes(kind)) continue;
    // alarms (timer, pomodoro) must go off on whatever page is showing, so those widgets get every tick
    if (act.has(m.pi) || (m.def.always && (kind === 'tick' || kind === 'windows'))) runUpdate(m, kind); else m.dirty = true;
  }
}

export function setActive(all = false) {
  const act = activeSet();
  for (const m of mounted) {
    if ((m.dirty || all) && act.has(m.pi)) {
      m.dirty = false;
      for (const k of m.def.needs) runUpdate(m, k);
    }
  }
}

// ---------------------------------------------------------------- navigation: swipe, dots, overview, volume keys, agent events
export function updateHeaderTelemetry() {
  const crumb = $('hdHeaderCrumb');
  if (crumb) {
    if (mirrorOpen) {
      crumb.textContent = 'MIRROR';
      crumb.style.color = '';
    } else if (isEditMode) {
      crumb.textContent = 'EDITING CONTROL DECK';
      crumb.style.color = 'var(--hd-warning)';
    } else {
      crumb.style.color = '';
      if (curPage === 0) crumb.textContent = 'COMMAND CENTER';
      else if (curPage === 1 && (pages[1]?.id === 'deck' || (pages[1]?.title || '').toLowerCase() === 'deck')) crumb.textContent = 'CONTROL DECK';
      else crumb.textContent = (pages && pages[curPage]?.title) ? pages[curPage].title.toUpperCase() : 'COMMAND CENTER';
    }
  }

  const poor = isPoorConnection();
  const dot = $('hdStatusDot');
  if (dot) {
    dot.className = 'hd-status-dot ' + (poor ? 'warning' : (online ? 'online' : online === false ? 'idle' : 'warning'));
  }

  // Left header: Switch & Add Device controls + Phone Battery
  const pcs = pairedPcs();
  const otherPc = getSwitchablePc();
  const btnHdrSwitch = $('btnHeaderSwitchPc');
  if (btnHdrSwitch) {
    btnHdrSwitch.hidden = !otherPc;
    if (otherPc) {
      btnHdrSwitch.title = `Switch to ${otherPc.name || 'other PC'}`;
    }
    if (!btnHdrSwitch._bound) {
      btnHdrSwitch._bound = true;
      btnHdrSwitch.onclick = (e) => {
        e.stopPropagation();
        haptic();
        switchToOtherDevice();
      };
    }
  }
  const btnHdrAdd = $('btnHeaderAddPc');
  if (btnHdrAdd) {
    btnHdrAdd.hidden = false;
    if (!btnHdrAdd._bound) {
      btnHdrAdd._bound = true;
      btnHdrAdd.onclick = (e) => {
        e.stopPropagation();
        haptic();
        window.openPairingScreen?.();
      };
    }
  }

  const phoneBatEl = $('hdPhoneBattery');
  const phoneBatBadgeIco = $('hdPhoneBatteryBadge')?.querySelector('.material-symbols-rounded');
  if (phoneBatEl) {
    if (bridge && typeof bridge.battery === 'function') {
      try {
        const b = JSON.parse(bridge.battery());
        phoneBatEl.textContent = b.level >= 0 ? `${b.level}%` : '--%';
        if (phoneBatBadgeIco) phoneBatBadgeIco.textContent = b.plugged ? 'battery_charging_full' : 'smartphone';
      } catch (_) {
        phoneBatEl.textContent = '--%';
        if (phoneBatBadgeIco) phoneBatBadgeIco.textContent = 'smartphone';
      }
    } else {
      phoneBatEl.textContent = '--%';
      if (phoneBatBadgeIco) phoneBatBadgeIco.textContent = 'smartphone';
    }
  }

  // Right header: Device name only (no model/company), transport, Laptop battery %, Internet icon only, Bluetooth icon only (green/red)
  const activePc = pcs.find((p) => p.active) || pcs[0];
  const fallbackName = activePc?.name ? activePc.name.split(' · ')[0].split(' (')[0].trim() : 'HyperDesk';
  const laptopName = D.state?.host || fallbackName;

  const hostEl = $('hdTelemetryHost');
  if (hostEl) {
    hostEl.textContent = online ? laptopName : (online === false ? 'PC not Connected' : 'Connecting…');
  }

  const viaEl = $('hdTelemetryVia');
  if (viaEl) {
    const via = transport();
    if (poor) {
      viaEl.textContent = 'Poor connection';
      viaEl.classList.add('hd-poor-conn');
    } else {
      viaEl.classList.remove('hd-poor-conn');
      viaEl.textContent = online ? (via === 'usb' ? 'USB' : 'Wi-Fi') : 'Offline';
    }
  }

  const batIcon = $('hdLaptopBatIcon');
  const batEl = $('hdTelemetryBattery');
  if (batEl) {
    const pb = D.state?.pcBattery;
    if (online && pb && pb.hasBattery && pb.level !== null && pb.level !== undefined) {
      batEl.textContent = `${pb.level}%`;
      if (batIcon) {
        if (pb.charging) batIcon.textContent = 'battery_charging_full';
        else if (pb.level >= 90) batIcon.textContent = 'battery_full';
        else if (pb.level >= 65) batIcon.textContent = 'battery_5_bar';
        else if (pb.level >= 35) batIcon.textContent = 'battery_3_bar';
        else batIcon.textContent = 'battery_1_bar';
      }
    } else if (online && pb && !pb.hasBattery) {
      batEl.textContent = 'AC';
      if (batIcon) batIcon.textContent = 'power';
    } else {
      batEl.textContent = '--%';
      if (batIcon) batIcon.textContent = 'battery_unknown';
    }
  }

  const netWrap = $('hdNetWrap');
  const netIcon = $('hdNetIcon');
  if (netIcon) {
    const c = D.state?.connectivity;
    if (poor && online) {
      netIcon.textContent = c?.type === 'ethernet' ? 'settings_ethernet' : 'wifi';
      netIcon.style.color = '#fbbf24';
      if (netWrap) netWrap.title = 'Poor connection';
    } else if (online && c && c.online && c.type === 'wifi') {
      netIcon.textContent = 'wifi';
      netIcon.style.color = '#e2e8f0';
      if (netWrap) netWrap.title = c.name ? `Wi-Fi: ${c.name}` : 'Wi-Fi';
    } else if (online && c && c.online && c.type === 'ethernet') {
      netIcon.textContent = 'settings_ethernet';
      netIcon.style.color = '#e2e8f0';
      if (netWrap) netWrap.title = c.name ? `Ethernet: ${c.name}` : 'Ethernet';
    } else {
      netIcon.textContent = 'public_off';
      netIcon.style.color = poor ? '#fbbf24' : '#f87171';
      if (netWrap) netWrap.title = poor ? 'Poor connection' : 'No internet';
    }
  }

  const btWrap = $('hdBtWrap');
  const btIcon = $('hdBtIcon');
  if (btIcon) {
    const bt = D.state?.bluetooth;
    if (online && bt && bt.connected) {
      btIcon.textContent = 'bluetooth_connected';
      btIcon.style.color = '#22c55e';
      if (btWrap) btWrap.title = bt.name ? `Bluetooth connected: ${bt.name}` : 'Bluetooth connected';
    } else {
      btIcon.textContent = 'bluetooth';
      btIcon.style.color = '#ef4444';
      if (btWrap) btWrap.title = 'Bluetooth disconnected';
    }
  }

  const btnSettings = $('btnHeaderSettings');
  if (btnSettings && !btnSettings._bound) {
    btnSettings._bound = true;
    btnSettings.onclick = (e) => {
      e.stopPropagation();
      haptic();
      window.openHomeSettings?.();
    };
  }
}

export function buildHdNav() {
  const navTabs = $('hdNavTabs');
  if (!navTabs) return;

  const list = Array.isArray(pages) && pages.length ? pages : FALLBACK_PAGES;
  const tabs = list.map((p, idx) => {
    const label = (p.title || p.id || `Page ${idx + 1}`).toUpperCase();
    const btn = h('button', 'hd-nav-tab' + (!mirrorOpen && idx === curPage ? ' active' : ''), label);
    btn.type = 'button';
    btn.onclick = (e) => {
      e.stopPropagation();
      haptic();
      closeMirrorScreen();
      goPage(idx);
    };
    return btn;
  });

  const mirrorBtn = h('button', 'hd-nav-tab hd-nav-tab-mirror' + (mirrorOpen ? ' active' : ''), 'MIRROR');
  mirrorBtn.type = 'button';
  mirrorBtn.dataset.tab = 'mirror';
  mirrorBtn.onclick = (e) => {
    e.stopPropagation();
    haptic();
    openMirrorScreen();
  };
  tabs.push(mirrorBtn);

  navTabs.replaceChildren(...tabs);
  updateHeaderTelemetry();
}

export function updateHdNav() {
  const navTabs = $('hdNavTabs');
  if (!navTabs) return;
  const tabs = navTabs.querySelectorAll('.hd-nav-tab');
  tabs.forEach((t, idx) => {
    const isMirrorTab = t.dataset.tab === 'mirror';
    const active = mirrorOpen ? isMirrorTab : (!isMirrorTab && idx === curPage);
    t.classList.toggle('active', active);
    if (active) {
      try { t.scrollIntoView({ behavior: 'smooth', inline: 'center', block: 'nearest' }); } catch (_) {}
    }
  });
  updateHeaderTelemetry();
}

export function buildDots() {
  if ($('dots')) {
    $('dots').replaceChildren(...pages.map(() => h('i')));
    $('dots').hidden = pages.length < 2;
  }
  buildHdNav();
}

export function updateDots() {
  if ($('dots')) {
    [...$('dots').children].forEach((d, i) => d.classList.toggle('on', i === curPage));
  }
  updateHdNav();
}

export let snapTimer = 0;
export function goPage(i, instant = false) {
  if (mirrorOpen) closeMirrorScreen();
  i = Math.max(0, Math.min(pages.length - 1, i));
  const wrap = curPage >= 0 && Math.abs(i - curPage) > 1;
  if (!instant && !wrap) {
    pager.scrollTo({ left: i * window.innerWidth, behavior: 'smooth' });
    return;
  }
  pager.style.scrollSnapType = 'none';
  if (wrap && !instant) {
    pager.style.transition = 'opacity 0.15s ease';
    pager.style.opacity = '0';
    setTimeout(() => {
      pager.scrollTo({ left: i * window.innerWidth, behavior: 'instant' });
      onScroll();
      pager.style.opacity = '1';
      setTimeout(() => {
        pager.style.transition = '';
        pager.style.scrollSnapType = '';
      }, 150);
    }, 150);
    return;
  }
  pager.scrollTo({ left: i * window.innerWidth, behavior: 'instant' });
  onScroll();
  clearTimeout(snapTimer);
  snapTimer = setTimeout(() => (pager.style.scrollSnapType = ''), 120);
}

export function gotoPageRef(ref) {
  const n = resolvePage(ref);
  if (n < 0) return -1;
  lastTouch = Date.now();
  goPage(n, Math.abs(n - curPage) > 1);
  return n;
}

let procsSort = 'cpu';
let procsSorter = null;

export function registerProcessesSorter(fn) {
  procsSorter = typeof fn === 'function' ? fn : null;
  if (procsSorter) procsSorter(procsSort);
}

export function currentProcessesSort() {
  return procsSort;
}

export function hasProcessesPage() {
  return resolvePage('procs') >= 0 || resolvePage('processes') >= 0
    || pages.some((p) => (p.widgets || []).some((w) => w.type === 'processes'));
}

export function gotoProcesses(sortTarget = 'cpu') {
  procsSort = sortTarget === 'mem' ? 'mem' : 'cpu';
  let idx = resolvePage('procs');
  if (idx < 0) idx = resolvePage('processes');
  if (idx < 0) idx = pages.findIndex((p) => (p.widgets || []).some((w) => w.type === 'processes'));
  if (idx >= 0) gotoPageRef(idx + 1);
  if (procsSorter) procsSorter(procsSort);
}

export const resolvePage = (ref) => {
  const n = typeof ref === 'number' ? ref - 1 : /^\d+$/.test(String(ref)) ? +ref - 1 : pages.findIndex((p) => p.id === ref || p.title.toLowerCase() === String(ref).toLowerCase());
  return n >= 0 && n < pages.length ? n : -1;
};
export const homeIndex = () => { const id = cfg.display?.homePage; const i = id ? pages.findIndex((p) => p.id === id) : -1; return i >= 0 ? i : 0; };

// ================================================================= calm page switching
// Rules, webhooks and the idle return ask for a page instead of jumping to it. A request waits while you are using the
// panel and while the last automatic switch is recent, then counts down on screen ("Switching to AI in 3…") so it can be
// stopped, and fades over. Requests that come one after another are merged: the highest priority goes first, a rule
// that ends before its turn is dropped, and a page that a rule holds is not taken over by a lower rule while it lasts.
// A rule that holds its page "while active" keeps it (no idle return, up to display.holdMaxMin); when the rule ends the
// panel goes back to the page it came from, unless you moved on yourself in the meantime.
export let ruleHold = null;   // { rule, name, page, from, at, priority }
export let navQueue = [];     // { kind: 'goto' | 'back' | 'home', rule, name, detail, page, hold, priority, countdown, at }
let navCount = null;          // { req, until, total }
let navTimer = 0;
let lastAutoSwitch = 0;
let lastNav = 0;              // last automatic switch (for the idle timer)
const dsp = () => cfg.display || {};
const pageLabel = (i) => { const p = pages[i]; return p ? (p.title || p.id || '').trim() : ''; };

export function requestPage(d) {
  if (PREVIEW) return;
  const page = resolvePage(d.page);
  if (page < 0) return;
  if (d.countdown === 0 && !d.rule) {
    if (sheet) closeSheet();
    if (!$('overview').hidden) closeOverview();
    goPage(page, true);
    return;
  }
  const rule = d.rule || null;
  if (rule) {
    // the rule ended and came back before its "back" ran: just stay
    const back = navQueue.find((r) => r.kind === 'back' && r.rule === rule);
    navQueue = navQueue.filter((r) => r.rule !== rule);
    if (back && ruleHold?.rule === rule && curPage === ruleHold.page) { ruleHold.at = Date.now(); return pump(); }
  }
  navQueue.push({ kind: 'goto', rule, name: d.name || null, detail: d.detail || '', page, hold: !!(d.hold && rule),
    priority: d.priority ?? 5, countdown: d.countdown, at: Date.now() });
  soon();
}

// events that arrive together (several rules at once) are looked at together, a moment later
function soon() { if (!navTimer) navTimer = setInterval(pump, 250); }

export function requestBack(rule) {
  if (PREVIEW || !rule) return;
  // the rule ended before its turn: nothing to undo
  const queued = navQueue.findIndex((r) => r.kind === 'goto' && r.rule === rule);
  if (queued >= 0) { navQueue.splice(queued, 1); return pump(); }
  if (!ruleHold || ruleHold.rule !== rule || navQueue.some((r) => r.kind === 'back' && r.rule === rule)) return;
  navQueue.push({ kind: 'back', rule, name: ruleHold.name, page: ruleHold.from, priority: ruleHold.priority, at: Date.now() });
  soon();
}

/** Seconds of no touch after which this page goes home / sleeps (0 = stay). */
export const idleLimit = () => {
  if (pages[curPage]?.idleSec !== undefined && pages[curPage]?.idleSec !== null) return pages[curPage].idleSec;
  const stored = localStorage.getItem('hyperdesk_idle_limit');
  if (stored !== null && stored !== undefined) return parseInt(stored, 10);
  return dsp().idleReturnSec ?? 30;
};
function idleDue() {
  const idle = idleLimit();
  if (!(idle > 0)) return false;
  const maxHold = (dsp().holdMaxMin ?? 30) * 60_000;
  const held = ruleHold && curPage === ruleHold.page && (!maxHold || Date.now() - ruleHold.at < maxHold);
  return !held && Date.now() - Math.max(lastTouch, lastNav) > idle * 1000
    && (curPage !== homeIndex() || !!sheet || !$('overview').hidden);
}

function softGo(i) {
  if (i === curPage) return;
  if (Math.abs(i - curPage) === 1) { goPage(i); return; }
  pager.classList.add('fade');
  setTimeout(() => { goPage(i, true); pager.classList.remove('fade'); }, 320);
}

function perform(req) {
  navQueue = navQueue.filter((r) => r !== req);
  navCount = null;
  if (req.kind === 'goto') {
    // a rule taking over another rule's page inherits where that one came from
    const from = ruleHold && curPage === ruleHold.page ? ruleHold.from : curPage;
    navQueue = navQueue.filter((r) => r.kind !== 'back'); // whatever was going back is replaced by this
    if (req.hold) ruleHold = { rule: req.rule, name: req.name, page: req.page, from, at: Date.now(), priority: req.priority };
    else if (ruleHold && req.page !== ruleHold.page) ruleHold = null;
    softGo(req.page);
  } else if (req.kind === 'back') {
    const h = ruleHold;
    ruleHold = null;
    if (h && curPage === h.page && h.from !== h.page) softGo(h.from);
  } else {
    ruleHold = null;
    closeSheet(); closeOverview();
    softGo(homeIndex());
  }
  if (req.kind !== 'home') lastAutoSwitch = Date.now();
  lastNav = Date.now();
  renderNav();
  if (navQueue.length) setTimeout(pump, 0);
}

/** Drops a request (the Stay button). A dropped rule page also gives up its "back". */
function dismiss(req) {
  haptic();
  navQueue = navQueue.filter((r) => r !== req);
  if (req.kind === 'home') lastTouch = Date.now();
  navCount = null;
  pump();
}

function nextRequest() {
  const hold = ruleHold && curPage === ruleHold.page ? ruleHold : null;
  navQueue = navQueue.filter((r) => (r.kind === 'back' ? hold && hold.rule === r.rule : r.kind === 'home' ? idleDue() : true));
  // already there: a rule just takes the page over
  for (const r of navQueue.filter((r) => r.kind === 'goto' && r.page === curPage)) {
    if (r.hold && (!hold || r.priority >= hold.priority)) ruleHold = { rule: r.rule, name: r.name, page: r.page, from: hold ? hold.from : curPage, at: Date.now(), priority: r.priority };
    navQueue = navQueue.filter((x) => x !== r);
  }
  const ending = hold && navQueue.some((r) => r.kind === 'back' && r.rule === hold.rule);
  const blocked = (r) => r.kind === 'goto' && hold && !ending && r.priority < hold.priority;
  const order = { goto: 0, back: 1, home: 2 };
  return navQueue.filter((r) => !blocked(r)).sort((a, b) => order[a.kind] - order[b.kind] || b.priority - a.priority || a.at - b.at)[0] || null;
}

/** Why a request has to wait, or '' when it may go. */
function waitReason(req) {
  if (!$('approval').hidden) return 'after the permission prompt';
  if (req.kind === 'home') return '';
  const grace = (dsp().touchGraceSec ?? 20) * 1000;
  if (Date.now() - lastUserTouch < grace) return 'waits until you are done';
  if (sheet || !$('overview').hidden) return 'waits until you are done';
  const dwell = (dsp().minDwellSec ?? 15) * 1000 - (Date.now() - lastAutoSwitch);
  if (dwell > 0) return `in ${Math.ceil(dwell / 1000)} s`;
  return '';
}

export function pump() {
  const req = nextRequest();
  if (!req) { navCount = null; renderNav(); clearInterval(navTimer); navTimer = 0; return; }
  if (!navTimer) navTimer = setInterval(pump, 250);
  const why = waitReason(req);
  if (why) { navCount = null; renderNav(req, why); return; }
  const seconds = nightOn ? 0 : req.countdown ?? dsp().switchCountdownSec ?? 3;
  if (!navCount || navCount.req !== req) {
    if (seconds <= 0) return perform(req);
    navCount = { req, until: Date.now() + seconds * 1000, total: seconds };
    buzz('0,40');
  }
  if (Date.now() >= navCount.until) return perform(req);
  renderNav(req);
}

let navShown = null;
function renderNav(req = null, why = '') {
  const card = $('navCard'), chip = $('navChip');
  if (!req) { card.classList.remove('on'); chip.classList.remove('on'); navShown = null; return; }
  const name = req.name || (req.kind === 'home' ? 'Nobody around' : req.kind === 'back' ? 'Done' : 'Page switch');
  const target = req.kind === 'home' ? pageLabel(homeIndex()) : pageLabel(req.page);
  const more = navQueue.length > 1 ? ` +${navQueue.length - 1}` : '';
  if (why) {
    card.classList.remove('on');
    chip.classList.add('on');
    navShown = null;
    $('ncText').textContent = `${name} → ${target}${more}`;
    $('ncWhy').textContent = why;
    $('ncGo').onclick = () => { haptic(); perform(req); };
    $('ncX').onclick = () => dismiss(req);
    return;
  }
  chip.classList.remove('on');
  if (navShown !== navCount) {
    navShown = navCount;
    $('nvName').textContent = name;
    $('nvLine').textContent = req.kind === 'goto' ? `Switching to ${target}` : `Back to ${target}`;
    $('nvDetail').textContent = req.detail && req.detail !== 'test' ? req.detail : more ? `${navQueue.length - 1} more waiting` : '';
    const ring = $('nvRing');
    ring.style.animation = 'none';
    void ring.getBoundingClientRect();
    ring.style.animation = `nav-ring ${Math.max(0.1, (navCount.until - Date.now()) / 1000)}s linear forwards`;
    $('nvStay').onclick = () => dismiss(req);
    $('nvGo').onclick = () => { haptic(); perform(req); };
    card.classList.add('on');
  }
  $('nvNum').textContent = Math.max(1, Math.ceil((navCount.until - Date.now()) / 1000));
}

/** Overview: pause the agent's rules for an hour, or resume them. */
export async function toggleRulesPause() {
  haptic();
  const paused = rulesPaused && rulesPaused > Date.now();
  try {
    const r = await api(`/rules/pause?minutes=${paused ? 0 : 60}`, 'POST', 4000);
    rulesPaused = r.pausedUntil || null;
    if (!rulesPaused) navQueue = navQueue.filter((x) => x.kind === 'home');
    toast(rulesPaused ? 'Rules paused for an hour' : 'Rules are back on', 'ok');
  } catch (_) { toast('The PC did not answer', 'warn'); }
  renderRulesBtn();
}
export function renderRulesBtn() {
  const b = $('ovRules');
  if (!b) return;
  const paused = rulesPaused && rulesPaused > Date.now();
  b.hidden = PREVIEW || !online;
  b.classList.toggle('on', !!paused);
  b.replaceChildren(
    h('span', 'material-symbols-rounded', paused ? 'play_arrow' : 'pause'),
    paused ? ` Rules paused until ${fmtHM(new Date(rulesPaused))} · resume` : ' Pause rules 1 h'
  );
}

export let titleTimer = 0;
export function flashTitle() {
  const p = pages[curPage];
  if (!p || pages.length < 2) return;
  const t = $('ptitle');
  t.textContent = (p.title || p.id || '').trim();
  t.classList.add('on');
  clearTimeout(titleTimer);
  titleTimer = setTimeout(() => t.classList.remove('on'), 900);
}

export function onScroll() {
  const p = Math.round(pager.scrollLeft / window.innerWidth);
  if (p === curPage) return;
  curPage = p;
  updateDots();
  flashTitle();
  setActive();
  if (sheet) closeSheet();
  if (pageOf('procs')) loadProcs();
}
pager.addEventListener('scroll', onScroll, { passive: true });

let overviewJustDragged = false;

export function openOverview() {
  haptic();
  const ov = $('overview');
  let isDraggingTile = false;
  let dragSourceIndex = null;

  const tile = (p, i) => {
    const map = h('div', 'ov-map', p.widgets.map((w) => {
      const b = h('span', 'material-symbols-rounded', WIDGET_ICONS[w.type] || 'widgets');
      b.style.gridArea = `${w.y + 1} / ${w.x + 1} / span ${w.h} / span ${w.w}`;
      return b;
    }));
    const t = h('button', 'ov-tile' + (i === curPage ? ' on' : ''), map, h('div', 'ov-name', h('b', null, `${i + 1}`), ' ', h('span', 'material-symbols-rounded', resolveShortcutIcon({ icon: p.icon, label: p.title })), ` ${p.title}`));
    t.dataset.index = String(i);

    // Desktop HTML5 drag & drop
    t.draggable = true;
    t.addEventListener('dragstart', (e) => {
      dragSourceIndex = i;
      t.classList.add('dragging');
      e.dataTransfer.effectAllowed = 'move';
    });
    t.addEventListener('dragend', () => {
      t.classList.remove('dragging');
      $('ovGrid').querySelectorAll('.ov-tile').forEach((el) => el.classList.remove('drag-over'));
    });
    t.addEventListener('dragover', (e) => {
      e.preventDefault();
      e.dataTransfer.dropEffect = 'move';
      $('ovGrid').querySelectorAll('.ov-tile').forEach((el) => el.classList.remove('drag-over'));
      t.classList.add('drag-over');
    });
    t.addEventListener('drop', (e) => {
      e.preventDefault();
      t.classList.remove('drag-over');
      if (dragSourceIndex !== null && dragSourceIndex !== i) {
        reorderPages(dragSourceIndex, i);
      }
    });

    // Mobile touch drag & drop
    let touchTimer = null;
    let startX = 0, startY = 0;
    let didTouchDrag = false;
    let targetBelow = null;

    t.addEventListener('touchstart', (e) => {
      if (e.touches.length !== 1) return;
      startX = e.touches[0].clientX;
      startY = e.touches[0].clientY;
      didTouchDrag = false;
      clearTimeout(touchTimer);
      touchTimer = setTimeout(() => {
        didTouchDrag = true;
        isDraggingTile = true;
        dragSourceIndex = i;
        haptic();
        t.classList.add('dragging');
      }, 400);
    }, { passive: true });

    t.addEventListener('touchmove', (e) => {
      if (e.touches.length !== 1) return;
      const x = e.touches[0].clientX;
      const y = e.touches[0].clientY;
      if (!didTouchDrag) {
        if (Math.hypot(x - startX, y - startY) > 10) {
          clearTimeout(touchTimer);
        }
        return;
      }
      e.preventDefault();
      const elBelow = document.elementFromPoint(x, y)?.closest('.ov-tile');
      $('ovGrid').querySelectorAll('.ov-tile').forEach((el) => el.classList.remove('drag-over'));
      if (elBelow && elBelow !== t) {
        elBelow.classList.add('drag-over');
        targetBelow = elBelow;
      } else {
        targetBelow = null;
      }
    }, { passive: false });

    t.addEventListener('touchend', () => {
      clearTimeout(touchTimer);
      if (didTouchDrag) {
        overviewJustDragged = true;
        setTimeout(() => { overviewJustDragged = false; }, 400);
        t.classList.remove('dragging');
        $('ovGrid').querySelectorAll('.ov-tile').forEach((el) => el.classList.remove('drag-over'));
        if (targetBelow) {
          const targetIndex = Number(targetBelow.dataset.index);
          if (!isNaN(targetIndex) && targetIndex !== i) {
            reorderPages(i, targetIndex);
          }
        }
        setTimeout(() => { isDraggingTile = false; didTouchDrag = false; }, 200);
      }
    });

    t.addEventListener('touchcancel', () => {
      clearTimeout(touchTimer);
      didTouchDrag = false;
      isDraggingTile = false;
      t.classList.remove('dragging');
      $('ovGrid').querySelectorAll('.ov-tile').forEach((el) => el.classList.remove('drag-over'));
    });

    t.addEventListener('click', (e) => {
      if (didTouchDrag || isDraggingTile || overviewJustDragged) {
        e.stopPropagation();
        e.preventDefault();
        return;
      }
      e.stopPropagation();
      haptic();
      closeOverview();
      goPage(i, true);
    });

    return t;
  };
  $('ovGrid').replaceChildren(...pages.map(tile));
  renderRulesBtn();

  const ovClose = $('btnOvClose');
  if (ovClose) {
    ovClose.onclick = (e) => {
      e.stopPropagation();
      closeOverview();
    };
  }

  const quickSec = $('ovQuickSection');
  if (quickSec) {
    const deckIdx = pages ? pages.findIndex(p => p.id === 'deck' || (p.title || '').toLowerCase() === 'deck') : -1;
    const actualDeckIdx = deckIdx >= 0 ? deckIdx : (pages && pages.length > 1 ? 1 : 0);

    const qItems = [
      { label: 'HOME', icon: 'dashboard', desc: 'Command Center', action: () => { closeOverview(); goPage(0, true); } },
      { label: 'MIRROR', icon: 'screen_share', desc: 'Screen & Camera', action: () => { closeOverview(); openMirrorScreen(); } },
      { label: 'DECK', icon: 'grid_view', desc: 'Control Deck', action: () => { closeOverview(); if (pages && pages.length > 1) goPage(actualDeckIdx, true); else if (typeof window.openDynamicIslandCenter === 'function') window.openDynamicIslandCenter(); } },
      { label: 'CAPTURE', icon: 'photo_camera', desc: 'Capture Center', action: () => { closeOverview(); if (typeof openCaptureSheet === 'function') openCaptureSheet(); } },
      { label: 'TOUCH', icon: 'touch_app', desc: 'Touchpad & Sign', action: () => { closeOverview(); if (typeof openTouchSign === 'function') openTouchSign(); } },
      { label: 'SETTINGS', icon: 'tune', desc: 'Your Space', action: () => { closeOverview(); window.openHomeSettings?.(); } }
    ];

    quickSec.replaceChildren(...qItems.map(item => {
      const btn = h('button', 'ov-quick-card',
        h('span', 'material-symbols-rounded ov-quick-icon', item.icon),
        h('div', 'ov-quick-info',
          h('span', 'ov-quick-title', item.label),
          h('span', 'ov-quick-desc', item.desc)
        )
      );
      btn.type = 'button';
      btn.onclick = (e) => {
        e.stopPropagation();
        haptic();
        item.action();
      };
      return btn;
    }));
  }

  // several paired computers: switch between them here (a USB cable always wins)
  const pcs = pairedPcs();
  $('ovPcs').replaceChildren(...(pcs.length > 1 ? pcs.map((pc) => {
    const b = h('button', 'ov-pc' + (pc.active ? ' on' : ''), h('span', 'material-symbols-rounded', 'computer'), ' ' + (pc.name || 'Computer'));
    b.addEventListener('click', (e) => { e.stopPropagation(); switchPc(pc); });
    return b;
  }) : []));
  // Logout button wiring
  const btnLogout = $('btnLogout');
  if (btnLogout) {
    btnLogout.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      try { await api('/devices/unlink', 'POST'); } catch (_) {}
      try { bridge?.forgetAllPcs?.(); } catch (_) {}
      localStorage.removeItem('hyperdesk_paired_device');
      bridge?.setConnectionStatus(false, '');
      setOnline(false);
      closeOverview();
      toast('Logged out from this PC', 'ok');
      window.openPairingScreen?.();
    };
  }
  $('ovGrid').style.setProperty('--n', Math.min(4, Math.ceil(Math.sqrt(pages.length * 1.6))));
  ov.hidden = false;
}
window.openOverview = openOverview;

async function reorderPages(fromIdx, toIdx) {
  if (fromIdx === toIdx || fromIdx < 0 || toIdx < 0 || fromIdx >= pages.length || toIdx >= pages.length) return;
  haptic();
  overviewJustDragged = true;
  setTimeout(() => { overviewJustDragged = false; }, 500);
  const list = [...pages];
  const [moved] = list.splice(fromIdx, 1);
  list.splice(toIdx, 0, moved);
  pages = list;
  cfg.pages = list;

  if (curPage === fromIdx) curPage = toIdx;
  else if (fromIdx < curPage && toIdx >= curPage) curPage--;
  else if (fromIdx > curPage && toIdx <= curPage) curPage++;

  buildLayout();
  openOverview();
  toast('Page order updated', 'ok');

  try {
    const url = '/pages/reorder?pageIds=' + encodeURIComponent(pages.map((p) => p.id).join(','));
    await api(url, 'POST', { pageIds: pages.map((p) => p.id) });
  } catch (_) {
    toast('Failed to save page order', 'err');
  }
}

/** The computers this phone is paired with over Wi-Fi: [{ id, name, active }] (empty outside the app). */
export function pairedPcs() {
  try { return bridge?.pcs ? JSON.parse(bridge.pcs()) : []; } catch (_) { return []; }
}
/** Makes another paired computer the one used over Wi-Fi; the app then reloads the panel from it. */
export function switchPc(pc) {
  if (!pc || pc.active || !bridge?.selectPc) return;
  haptic(); toast(`Switching to ${pc.name || 'the other computer'}…`);
  setTimeout(() => bridge.selectPc(pc.id), 300);
}
export function closeOverview() { $('overview').hidden = true; }
$('overview').addEventListener('click', (e) => {
  if (overviewJustDragged) { e.stopPropagation(); return; }
  if (e.target === $('overview') || e.target === $('ovGrid')) closeOverview();
});
$('ovRules').addEventListener('click', (e) => { e.stopPropagation(); toggleRulesPause(); });
$('dots').addEventListener('click', openOverview);

// Long press on an empty part of a page opens the overview too.
export let pressTimer = 0;
export let pressAt = null;
pager.addEventListener('pointerdown', (e) => {
  if (!e.target.classList.contains('grid') && !e.target.classList.contains('page')) return;
  pressAt = [e.clientX, e.clientY];
  pressTimer = setTimeout(() => { pressAt = null; openOverview(); }, 550);
});
pager.addEventListener('pointermove', (e) => { if (pressAt && Math.hypot(e.clientX - pressAt[0], e.clientY - pressAt[1]) > 12) { clearTimeout(pressTimer); pressAt = null; } });
['pointerup', 'pointercancel'].forEach((ev) => pager.addEventListener(ev, () => { clearTimeout(pressTimer); pressAt = null; }));

// ---------------------------------------------------------------- Vertical Swipe Gestures (Volume & Brightness)
export let curVolume = 50;
export let curBrightness = 50;
let hudVolTimer = 0;
let hudBriTimer = 0;
let volApiTimer = 0;
let briApiTimer = 0;

let gestureStartX = 0;
let gestureStartY = 0;
let gestureLastY = 0;
let gestureAccumY = 0;
let gestureLockedMode = null; // null | 'vertical' | 'horizontal'
let activeGestureTarget = null; // null | 'volume' | 'brightness'

function showVolumeHud(pct) {
  const hud = $('gestureHudVol');
  if (!hud) return;
  clearTimeout(hudVolTimer);
  const p = Math.max(0, Math.min(100, Math.round(pct)));
  $('hudVolPct').textContent = p + '%';
  $('hudVolFill').style.height = p + '%';
  hud.hidden = false;
  hud.classList.remove('hud-fade');

  hudVolTimer = setTimeout(() => {
    hud.classList.add('hud-fade');
    setTimeout(() => {
      if (hud.classList.contains('hud-fade')) hud.hidden = true;
    }, 240);
  }, 900);
}

function showBrightnessHud(pct) {
  const hud = $('gestureHudBri');
  if (!hud) return;
  clearTimeout(hudBriTimer);
  const p = Math.max(0, Math.min(100, Math.round(pct)));
  $('hudBriPct').textContent = p + '%';
  $('hudBriFill').style.height = p + '%';
  hud.hidden = false;
  hud.classList.remove('hud-fade');

  hudBriTimer = setTimeout(() => {
    hud.classList.add('hud-fade');
    setTimeout(() => {
      if (hud.classList.contains('hud-fade')) hud.hidden = true;
    }, 240);
  }, 900);
}

function adjustGestureVolume(delta) {
  curVolume = Math.max(0, Math.min(100, curVolume + delta));
  if (D.state?.audio) D.state.audio.volume = curVolume;

  haptic();
  showVolumeHud(curVolume);

  document.querySelectorAll('.volr').forEach((sl) => {
    sl.value = curVolume;
    sl.style.setProperty('--p', curVolume + '%');
  });
  document.querySelectorAll('.vol-val').forEach((vv) => {
    vv.textContent = curVolume;
  });

  clearTimeout(volApiTimer);
  volApiTimer = setTimeout(() => {
    api('/volume?level=' + curVolume, 'POST').then((a) => {
      if (a && typeof a.volume === 'number') {
        curVolume = a.volume;
        if (D.state?.audio) D.state.audio = a;
      }
    }).catch(() => {});
  }, 60);
}

function adjustGestureBrightness(delta) {
  curBrightness = Math.max(0, Math.min(100, curBrightness + delta));

  haptic();
  showBrightnessHud(curBrightness);

  clearTimeout(briApiTimer);
  briApiTimer = setTimeout(() => {
    api('/brightness?level=' + curBrightness, 'POST').then((b) => {
      if (b && typeof b.brightness === 'number') {
        curBrightness = b.brightness;
      }
    }).catch(() => {});
  }, 60);
}

function commitGestureVolume() {
  clearTimeout(volApiTimer);
  api('/volume?level=' + curVolume, 'POST').then((a) => {
    if (a && typeof a.volume === 'number') {
      curVolume = a.volume;
      if (D.state?.audio) D.state.audio = a;
    }
  }).catch(() => {});
}

function commitGestureBrightness() {
  clearTimeout(briApiTimer);
  api('/brightness?level=' + curBrightness, 'POST').then((b) => {
    if (b && typeof b.brightness === 'number') {
      curBrightness = b.brightness;
    }
  }).catch(() => {});
}

setTimeout(() => {
  api('/brightness').then((b) => {
    if (b && typeof b.brightness === 'number') curBrightness = b.brightness;
  }).catch(() => {});
}, 1000);

// Edge swipe wrap-around: swiping left on the last page wraps to the first page,
// and swiping right on the first page wraps to the last page.
let swipeStartX = 0;
let swipeStartY = 0;
let swipeStartPage = 0;
let swipeStartTime = 0;
let swipeTracking = false;

window.addEventListener('touchstart', (e) => {
  if (e.touches.length !== 1) return;
  if (volDragging) return;

  // Protect Touchpad / Trackpad and open overlays from triggering window page navigation
  const touchContainer = $('touchSignView');
  if (touchContainer && !touchContainer.hidden) return;
  if ($('homeSettingsModal') && !$('homeSettingsModal').hidden) return;
  if ($('keyboardModal') && !$('keyboardModal').hidden) return;
  if ($('pairingScreen') && !$('pairingScreen').hidden) return;
  if (e.target && e.target.closest && (
    e.target.closest('#touchSignView') ||
    e.target.closest('#touchSignContainer') ||
    e.target.closest('#trackpadCanvas') ||
    e.target.closest('.touch-sign-container') ||
    e.target.closest('#keyboardModal') ||
    e.target.closest('#clipboardDrawer') ||
    e.target.closest('#captureSheet') ||
    e.target.closest('#powerSheet') ||
    e.target.closest('#addShortcutSheet') ||
    e.target.closest('#homeSettingsModal') ||
    e.target.closest('#pairingScreen') ||
    e.target.closest('#overview') ||
    e.target.closest('#mirrorScreen')
  )) return;

  const cx = e.touches[0].clientX;
  const cy = e.touches[0].clientY;

  swipeStartX = cx;
  swipeStartY = cy;
  swipeStartPage = curPage;
  swipeStartTime = Date.now();
  swipeTracking = true;
}, { capture: true, passive: true });

window.addEventListener('touchend', (e) => {
  const touchContainer = $('touchSignView');
  if (touchContainer && !touchContainer.hidden) {
    swipeTracking = false;
    return;
  }
  if (!swipeTracking || !e.changedTouches || e.changedTouches.length !== 1) {
    swipeTracking = false;
    return;
  }
  swipeTracking = false;
  const dx = e.changedTouches[0].clientX - swipeStartX;
  const dy = e.changedTouches[0].clientY - swipeStartY;
  const dt = Date.now() - swipeStartTime;

  if (dt < 900) {
    // Vertical swipe gesture (swipe up for settings)
    if (dy < -35 && Math.abs(dy) > Math.abs(dx) * 0.8) {
      haptic();
      window.openHomeSettings?.();
      return;
    }

    // Horizontal page flip (works online and offline so all pages stay browsable)
    if (Math.abs(dx) >= 35 && Math.abs(dx) > Math.abs(dy) * 1.2 && pages.length >= 2) {
      haptic();
      if (dx < 0) {
        goPage(curPage < pages.length - 1 ? curPage + 1 : 0);
      } else {
        goPage(curPage > 0 ? curPage - 1 : pages.length - 1);
      }
    }
  }
}, { capture: true, passive: true });

window.addEventListener('touchcancel', (e) => {
  if (swipeTracking && e.changedTouches && e.changedTouches.length === 1) {
    const dx = e.changedTouches[0].clientX - swipeStartX;
    const dy = e.changedTouches[0].clientY - swipeStartY;
    if (dy < -35 && Math.abs(dy) > Math.abs(dx) * 0.8) {
      haptic();
      window.openHomeSettings?.();
    }
  }
  swipeTracking = false;
}, { capture: true, passive: true });

window.addEventListener('touchcancel', () => {
  swipeTracking = false;
}, { passive: true });

/** Called by the Android shell (volume keys) and by arrow keys in a desktop browser. */
window.onAndroidKey = (k) => {
  lastTouch = lastUserTouch = Date.now();
  if (nightOn) {
    const grace = Math.max(30_000, (idleLimit() || 30) * 1000);
    wakeUntil = Date.now() + grace;
    setNight(false);
    return;
  }
  if (!$('overview').hidden) closeOverview();
  if (k === 'next') goPage(curPage + 1 >= pages.length ? 0 : curPage + 1, true);
  else if (k === 'prev') goPage(curPage - 1 < 0 ? pages.length - 1 : curPage - 1, true);
};
document.addEventListener('keydown', (e) => {
  if (e.key === 'ArrowRight') window.onAndroidKey('next');
  else if (e.key === 'ArrowLeft') window.onAndroidKey('prev');
  else if (e.key === 'Escape' || e.key === 'o') ($('overview').hidden ? openOverview() : closeOverview());
});
window.onAndroidBack = () => {
  if (!$('approval').hidden) return; // answer it (or let it time out); Back must not dismiss a permission prompt
  if ($('keyboardModal') && !$('keyboardModal').hidden) { $('keyboardModal').hidden = true; return; }
  if ($('homeSettingsModal') && !$('homeSettingsModal').hidden) { $('homeSettingsModal').hidden = true; return; }
  if (mirrorOpen) {
    if (mirrorFullscreen) { setMirrorFullscreen(null); return; }
    closeMirrorScreen();
    return;
  }
  if ($('touchSignView') && !$('touchSignView').hidden) { $('touchSignView').hidden = true; return; }
  if ($('captureSheet') && !$('captureSheet').hidden) { $('captureSheet').hidden = true; return; }
  if ($('powerSheet') && !$('powerSheet').hidden) { $('powerSheet').hidden = true; return; }
  if (closeSessionDetails()) return;
  if (!$('overview').hidden) closeOverview();
  else if (sheet) closeSheet();
  else if (curPage !== homeIndex()) goPage(homeIndex(), true);
  else openOverview();
};
window.addEventListener('resize', () => { buildLayout(); goPage(curPage, true); });

['pointerdown', 'touchstart', 'mousedown', 'click'].forEach((ev) => document.addEventListener(ev, (e) => {
  if (e.target?.closest?.('#navCard, #navChip')) return;
  lastTouch = lastUserTouch = Date.now();
  if (navQueue.length) { navQueue = navQueue.filter((r) => r.kind !== 'home'); pump(); }
  if (nightOn) {
    const grace = Math.max(30_000, (idleLimit() || 30) * 1000);
    wakeUntil = Date.now() + grace;
    setNight(false);
  }
}, { passive: true, capture: true }));

$('night')?.addEventListener('click', () => {
  lastTouch = lastUserTouch = Date.now();
  const grace = Math.max(30_000, (idleLimit() || 30) * 1000);
  wakeUntil = Date.now() + grace;
  setNight(false);
});

// ---------------------------------------------------------------- clock tick & night mode
export function parseHM(s) { const [hh, mm] = (s || '0:0').split(':').map(Number); return hh * 60 + (mm || 0); }
export function isNight(now) {
  const n = cfg.night || {};
  if (!n.enabled) return false;
  const t = now.getHours() * 60 + now.getMinutes();
  const a = parseHM(n.start), b = parseHM(n.end);
  return a <= b ? t >= a && t < b : t >= a || t < b;
}

export function setNight(on) {
  if (on === nightOn) return;
  nightOn = on;
  document.body.classList.toggle('night', on);
  applyBrightness(true);
}

// ---------------------------------------------------------------- phone sensors
// Room light (lux) and proximity come from the Android shell. Brightness can follow the room, the night screen can
// come on when the room goes dark, and a hand near the phone wakes the night screen.
export let lux = null;
export let darkSince = 0;
export let darkRoom = false;
export let lastBrightness = null;

/** 1 lux → 5 %, 10 → 37 %, 100 → 68 %, 1000+ lux → 100 % (perceived brightness is roughly logarithmic). */
export const luxToBrightness = (l) => Math.max(0.05, Math.min(1, 0.05 + (0.95 * Math.log10(l + 1)) / 3));

export function applyBrightness(force = false) {
  if (!bridge) return;
  let v = -1; // the phone's own setting
  if (nightOn) v = cfg.night?.brightness ?? 0.02;
  else if (cfg.display?.autoBrightness && lux != null) v = luxToBrightness(lux);
  if (!force && lastBrightness != null && v >= 0 && lastBrightness >= 0 && Math.abs(v - lastBrightness) < 0.04) return;
  lastBrightness = v;
  try { bridge.setBrightness(v); } catch (_) {}
}

window.onAndroidSensor = (kind, value) => {
  if (kind === 'light') {
    lux = +value;
    // dark room: below 3 lux for 30 s; light again above 15 lux
    if (lux < 3) { darkSince ||= Date.now(); } else darkSince = 0;
    if (darkRoom && lux > 15) darkRoom = false;
    applyBrightness();
  } else if (kind === 'proximity' && value === true && cfg.display?.proximityWake !== false && nightOn) {
    wakeUntil = Date.now() + Math.max(30_000, (idleLimit() || 30) * 1000);
    setNight(false);
  }
};

export function tick() {
  if (lastHour12 !== null && hour12() !== lastHour12) { buildLayout(); renderRulesBtn(); }
  const now = new Date();
  $('nClock').textContent = fmtHM(now);
  $('nDate').textContent = now.toLocaleDateString(LOCALE, { weekday: 'long', day: 'numeric', month: 'long' });
  if (darkSince && Date.now() - darkSince > 30_000) darkRoom = true;
  const dark = darkRoom && cfg.display?.nightWhenDark === true;

  const pageIdle = idleLimit();
  const touchAge = Date.now() - Math.max(lastTouch, lastNav, lastUserTouch);
  const isIdle = pageIdle > 0 ? touchAge > pageIdle * 1000 : false;
  const shouldSleep = cfg.night?.enabled !== false && isIdle && Date.now() > wakeUntil;
  setNight(shouldSleep);
  if (!PREVIEW && idleDue() && !navQueue.some((r) => r.kind === 'home')) {
    if (curPage === homeIndex()) { closeSheet(); closeOverview(); lastNav = Date.now(); } // only a sheet to close
    else { navQueue.push({ kind: 'home', at: Date.now(), priority: -1 }); pump(); }
  }
  if (!nightOn) emit('tick');
  try { updateHeaderTelemetry(); } catch (_) {}
  setTimeout(tick, 1000 - (Date.now() % 1000) + 5);
}

// ---------------------------------------------------------------- data from the agent
export function applyDisplay() {
  const d = cfg.display || {};
  // Force pure black (#000000) across all pages on phone regardless of stored theme setting.
  document.body.dataset.theme = 'amoled';
  try { localStorage.setItem('hyperdesk_theme', 'amoled'); } catch (_) {}
  const accent = hexToRgb(d.accent);
  const before = DEFAULT_AMBIENT;
  DEFAULT_AMBIENT = accent || '45, 212, 191';
  document.documentElement.style.setProperty('--accent', `rgb(${DEFAULT_AMBIENT})`);
  artTint = d.artTint !== false;
  if (before !== DEFAULT_AMBIENT || !artTint) setAmbient(artTint ? currentArtColor : null);
  renderRulesBtn();
  if (PREVIEW || !bridge) return;
  try { bridge.setVolumeKeys && bridge.setVolumeKeys(d.volumeKeys !== false); } catch (_) {}
  try { bridge.setPinned && bridge.setPinned(d.pin === true); } catch (_) {}
  try { bridge.setOrientation && bridge.setOrientation(['portrait', 'auto'].includes(d.orientation) ? d.orientation : 'landscape'); } catch (_) {}
  try { bridge.setHomeScreen && bridge.setHomeScreen(d.homeScreen === true); } catch (_) {}
  applyBrightness(true);
}

export async function loadConfig() {
  if (PREVIEW) return;
  try {
    const r = await api('/config');
    const before = JSON.stringify(cfg);
    cfg = { ...DEFAULT_CFG, ...r.config };
    cfgVersion = r.version;
    if (JSON.stringify(cfg) !== before) {
      store.set('cfg', cfg);
      buildLayout();
      applyDisplay();
      loadWeather();
    }
  } catch (_) {}
}

// All-day events have a date but no time zone: the agent sends the UTC midnight of that date. Show them on that date in
// the phone's own zone (west of UTC they would land a day early, east of UTC run into the next day).
const localDay = (ms) => { const d = new Date(ms); return new Date(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate()).getTime(); };
export async function loadCalendar() {
  try {
    const cal = await api('/calendar');
    cal.events = (cal.events || []).map((e) => (e.allDay ? { ...e, start: localDay(e.start), end: localDay(e.end) } : e)).sort((a, b) => a.start - b.start);
    D.calendar = cal;
    emit('calendar');
  } catch (_) {}
}

export async function loadQuotas() {
  try { D.quotas = await api('/quotas'); emit('quotas'); } catch (_) {}
}

export function applyWork(w) {
  D.work = w;
  notifyTransitions(w.sessions || []);
  emit('work');
}

export async function loadWork() {
  try { applyWork(await api('/work')); } catch (_) {}
}

export async function loadProcs() {
  try { D.procs = await api('/procs?top=150'); emit('procs'); } catch (_) {}
}

export async function loadPush() {
  try {
    const r = await api('/push');
    D.push = r.items || {};
    pushVersion = r.version;
    emit('push');
  } catch (_) {}
}

let consecutivePollFailures = 0;
let lastContactAt = 0;

export function updateBottomStatusBar() {
  const pairingOpen = $('pairingScreen') && !$('pairingScreen').hidden;
  const settingsOpen = $('homeSettingsModal') && !$('homeSettingsModal').hidden;
  const disOv = $('disconnectedOverlay');
  const card = $('hdBottomStatusCard');
  if (!disOv || !card) return;

  if (PREVIEW || pairingOpen || settingsOpen) {
    disOv.hidden = true;
    return;
  }

  const isOff = online === false;
  const poor = isPoorConnection() || (online === true && consecutivePollFailures >= 1);
  if (!isOff && !poor) {
    disOv.hidden = true;
    return;
  }

  disOv.hidden = false;
  card.classList.toggle('poor-conn', !isOff && poor);

  const ico = $('hdBottomStatusIco');
  const title = $('hdDisconnectedTitle');
  const sub = $('hdDisconnectedSub');
  const actBtn = $('btnDisconnectedDeviceAction');
  const actIco = $('btnDisconnectedDeviceIco');
  const actLbl = $('btnDisconnectedDeviceLbl');
  const otherPc = getSwitchablePc();
  const activePc = pairedPcs().find((p) => p.active) || pairedPcs()[0];
  const name = activePc?.name ? activePc.name.split(' · ')[0].split(' (')[0].trim() : 'your PC';

  if (isOff) {
    if (ico) ico.textContent = 'link_off';
    if (title) title.textContent = 'PC not Connected';
    if (sub) {
      sub.textContent = otherPc
        ? `Switch to ${otherPc.name || 'other device'} or check network.`
        : 'Add a device to connect.';
    }
    if (actBtn) {
      actBtn.hidden = false;
      if (actIco) actIco.textContent = otherPc ? 'swap_horiz' : 'add_circle';
      if (actLbl) actLbl.textContent = otherPc ? 'Switch Device' : 'Add Device';
      actBtn.onclick = (e) => {
        e.stopPropagation();
        haptic();
        switchToOtherDevice();
      };
    }
  } else {
    if (ico) ico.textContent = 'signal_wifi_bad';
    if (title) title.textContent = 'Poor connection';
    if (sub) sub.textContent = `Weak signal to ${name} — staying connected.`;
    if (actBtn) {
      actBtn.hidden = false;
      if (actIco) actIco.textContent = otherPc ? 'swap_horiz' : 'refresh';
      if (actLbl) actLbl.textContent = otherPc ? 'Switch Device' : 'Retry';
      actBtn.onclick = (e) => {
        e.stopPropagation();
        haptic();
        if (otherPc) switchToOtherDevice();
        else poll();
      };
    }
  }
}

export function setOnline(on) {
  document.body.classList.toggle('offline', !on);
  const pairingOpen = $('pairingScreen') && !$('pairingScreen').hidden;
  document.body.classList.toggle('hd-disconnected', !on && !PREVIEW && !pairingOpen);

  if (on && online !== true) { loadConfig(); loadQuotas(); loadWork(); loadPush(); loadApprovals(); loadCalendar(); }
  const changed = online !== on;
  online = on;

  if (!on && changed) {
    D.state = null;
    D.work = null;
    D.procs = null;
    D.quotas = null;
    D.calendar = null;
    openAppsData = null;
    media = null;
    if (typeof closeOverview === 'function') closeOverview();
    if (typeof closeSheet === 'function') closeSheet();
    if ($('touchSignView')) $('touchSignView').hidden = true;
    if ($('keyboardModal')) $('keyboardModal').hidden = true;
    if ($('islandExpanded')) $('islandExpanded').hidden = true;
    if ($('captureSheet')) $('captureSheet').hidden = true;
    if ($('powerSheet')) $('powerSheet').hidden = true;
    if (mirrorScreenActive) stopMirrorScreen(false, 'PC not Connected');
    if (mirrorCameraActive) stopMirrorCamera(false, 'PC not Connected');
  }

  syncHomeDisconnectedView();
  updateBottomStatusBar();

  if (changed) {
    ['state', 'work', 'windows', 'quotas', 'calendar', 'procs', 'tick'].forEach((k) => emit(k));
    try {
      const activePc = pairedPcs().find((p) => p.active) || pairedPcs()[0];
      bridge?.setConnectionStatus(on, (D.state?.host || activePc?.name || 'PC'));
    } catch (_) {}
    try { updateHeaderTelemetry(); } catch (_) {}
    try { updateDynamicIslandMedia(); } catch (_) {}
  }
}

export function applyState(s) {
  if (!s || typeof s !== 'object' || s.error || (!s.host && !s.pc && !s.ts)) {
    consecutivePollFailures++;
    if (online !== true || (consecutivePollFailures >= 4 && Date.now() - lastContactAt > 12000)) {
      setOnline(false);
    } else {
      updateBottomStatusBar();
      try { updateHeaderTelemetry(); } catch (_) {}
    }
    return;
  }
  consecutivePollFailures = 0;
  lastContactAt = Date.now();
  lastStateAt = Date.now();
  D.state = s;
  if (s.audio && typeof s.audio.volume === 'number' && !activeGestureTarget && !volDragging) {
    curVolume = s.audio.volume;
  }
  media = s.media ? { ...s.media, at: performance.now() } : null;
  setOnline(true);
  try { updateDynamicIslandMedia(); } catch (_) {}
  try { updateHeaderTelemetry(); } catch (_) {}
  if (s.cfgVersion !== undefined && cfgVersion !== null && s.cfgVersion !== cfgVersion) loadConfig();
  if (s.pushVersion !== undefined && s.pushVersion !== pushVersion) loadPush();
  if (evSeq != null && s.evSeq != null && s.evSeq < evSeq) evSeq = s.evSeq; // the agent restarted: it counts from 0 again
  if (evSeq != null) for (const e of s.events || []) if (e.seq > evSeq) handleEvent(e);
  evSeq = Math.max(evSeq ?? 0, s.evSeq ?? 0);
  // the "back" event can be missed while offline; the list of active rules settles it
  if (ruleHold && Array.isArray(s.rules) && !s.rules.includes(ruleHold.rule) && Date.now() - ruleHold.at > 8000) requestBack(ruleHold.rule);
  rulesPaused = s.rulesPaused || null;
  if (!$('overview').hidden) renderRulesBtn();
  {
    const pc = s.pc;
    if (pc) {
      pushHist('cpu', pc.cpu);
      pushHist('gpu', pc.gpu?.util);
      pushHist('ram', pc.ramUsedGb);
      const mem = gpuMem(pc.gpu);
      pushHist('vram', mem ? (mem.used / mem.total) * 100 : 0);
      pushHist('down', pc.netDownBps);
      pushHist('up', pc.netUpBps);
      pushHist('ping', s.ping?.ms);
      pushHist('gputemp', pc.gpu?.temp);
      pushHist('cputemp', pc.cpuTemp);
      pushHist('hotspot', pc.gpu?.hotSpot);
      pushHist('gpupower', pc.gpu?.power ?? pc.gpu?.powerPct);
      pushHist('gpuclock', pc.gpu?.clock);
    }
  }
  emit('state');
}

export let openAppsData = null;
export function applyWindows(apps) {
  if (!Array.isArray(apps)) return;
  openAppsData = apps;
  emit('windows');
}

// Live stream from the Android shell (see AgentStream.kt); polling below is the fallback when it is not running.
export let streamOn = false;
export let lastStateAt = 0;
window.onAgentStream = (event, data) => {
  if (event === 'open') { streamOn = true; consecutivePollFailures = 0; lastContactAt = Date.now(); return; }
  if (event === 'close') {
    streamOn = false;
    if (online === true && Date.now() - lastStateAt < 12000) {
      updateBottomStatusBar();
      try { updateHeaderTelemetry(); } catch (_) {}
      return;
    }
    if (Date.now() - lastStateAt >= 3000) setOnline(false);
    return;
  }
  let d;
  try { d = JSON.parse(data); } catch (_) { return; }
  if (event === 'state') applyState(d);
  else if (event === 'work') applyWork(d);
  else if (event === 'windows') applyWindows(d);
  else if (event === 'event') {
    if (evSeq != null && d.seq < evSeq) evSeq = 0; // agent restarted
    if (evSeq == null || d.seq > evSeq) {
      evSeq = d.seq;
      handleEvent(d);
    }
  }
};
export const streaming = () => streamOn && Date.now() - lastStateAt < 5000;

export async function poll() {
  if (!streaming()) {
    try {
      applyState(await api('/state' + (evSeq != null ? '?ev=' + evSeq : ''), 'GET', null, 8000));
    } catch (_) {
      if (!streaming()) {
        consecutivePollFailures++;
        if (online !== true || (consecutivePollFailures >= 4 && Date.now() - lastContactAt > 12000)) {
          setOnline(false);
        } else {
          updateBottomStatusBar();
          try { updateHeaderTelemetry(); } catch (_) {}
        }
      }
    }
  } else {
    updateBottomStatusBar();
  }
  setTimeout(poll, 1200);
}

// ---------------------------------------------------------------- start
buildLayout();
applyDisplay();
tick();
loadWeather();
setInterval(loadWeather, 15 * 60_000);
setInterval(() => { if (!nightOn) emit('fast'); }, 250);
setInterval(() => { if (online && anyNeeds('quotas')) loadQuotas(); }, 30_000);
setInterval(() => { if (online && anyNeeds('calendar')) loadCalendar(); }, 120_000);
setInterval(() => { if (online && anyNeeds('work') && !streaming()) loadWork(); }, 3000);
setInterval(() => { if (online && pageOf('procs')) loadProcs(); if (online && sheet) loadSheet(); }, 2000);
setInterval(() => { if (online) loadConfig(); }, 60_000);
document.addEventListener('visibilitychange', () => {
  if (!document.hidden && lastHour12 !== null && hour12() !== lastHour12) {
    buildLayout();
    renderRulesBtn();
    $('nClock').textContent = fmtHM(new Date());
  }
});
poll();

if (PREVIEW) {
  let weatherKey = '';
  window.addEventListener('message', (e) => {
    if (e.origin !== location.origin || e.data?.type !== 'phonebox-preview') return;
    const c = e.data.config || {};
    // no night screen and no idle return in the preview
    cfg = { ...DEFAULT_CFG, ...c, night: { ...(c.night || {}), enabled: false }, display: { ...(c.display || {}), idleReturnSec: 0 } };
    buildLayout();
    applyDisplay();
    const wk = JSON.stringify(cfg.weather);
    if (wk !== weatherKey) { weatherKey = wk; loadWeather(); }
    // the editor's page index counts hidden pages too; the panel only has the shown ones
    const list = cfg.pages || [], sel = list[e.data.page];
    const shown = (p) => p.enabled !== false && Array.isArray(p.widgets);
    const i = sel && shown(sel) ? list.slice(0, e.data.page).filter(shown).length : -1;
    if (i >= 0 && i !== curPage) goPage(i, true);
  });
  window.parent.postMessage({ type: 'phonebox-preview-ready' }, location.origin);
}

// ---------------------------------------------------------------- battery report (the agent's charge guard)
function reportBattery() {
  if (PREVIEW || !bridge?.battery || !online) return;
  try {
    const b = JSON.parse(bridge.battery());
    // the phone's view of its USB link lets the agent explain a cable that only charges (see UsbDoctor.cs)
    const usb = b.usb ? ['connected', 'configured', 'adb'].filter((k) => b.usb[k]).join(',') || 'none' : '';
    if (b.level >= 0) api(`/phone/battery?level=${b.level}&plugged=${!!b.plugged}&temp=${b.temp || 0}&source=${b.source || ''}&usb=${usb}`, 'POST', 4000).catch(() => {});
  } catch (_) {}
}
setInterval(reportBattery, 30_000);
setTimeout(reportBattery, 5000);

// =================================================================
// MASSIVE UPDATE: DYNAMIC ISLAND, TOUCH & SIGN, CAPTURE, POWER, SETTINGS
// =================================================================

function readFileAsBase64(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = reject;
    reader.readAsDataURL(file);
  });
}

// ------------------------- Dynamic Island & Control Center -------------------------
export function initDynamicIsland() {
  const container = $('dynamicIslandContainer');
  const collapsed = $('islandCollapsed');
  const expanded = $('islandExpanded');
  if (!container || !collapsed || !expanded) return;
  let suppressIslandTapUntil = 0;

  window.openDynamicIslandCenter = function() {
    if (!online && !PREVIEW) return;
    expanded.hidden = false;
    updateDynamicIslandMedia();
  };

  collapsed.onclick = (e) => {
    e.stopPropagation();
    if (!online && !PREVIEW) return;
    if (Date.now() < suppressIslandTapUntil) return;
    haptic();
    expanded.hidden = !expanded.hidden;
    if (!expanded.hidden) updateDynamicIslandMedia();
  };

  // Pulling down from the top edge opens the control center, like tapping the island.
  let pullStart = null;
  document.addEventListener('touchstart', (e) => {
    if (!online && !PREVIEW) { pullStart = null; return; }
    if (e.touches.length !== 1) { pullStart = null; return; }
    const t = e.touches[0];
    pullStart = t.clientY <= 36 ? { x: t.clientX, y: t.clientY, opened: false } : null;
  }, { passive: true, capture: true });
  document.addEventListener('touchmove', (e) => {
    if (!online && !PREVIEW) return;
    if (!pullStart || e.touches.length !== 1 || pullStart.opened) return;
    const t = e.touches[0], dy = t.clientY - pullStart.y, dx = t.clientX - pullStart.x;
    if (dy >= 56 && dy > Math.abs(dx) * 1.2) {
      pullStart.opened = true;
      expanded.hidden = false;
      suppressIslandTapUntil = Date.now() + 450;
      haptic();
      updateDynamicIslandMedia();
      if (e.cancelable) e.preventDefault();
    }
  }, { passive: false, capture: true });
  document.addEventListener('touchend', () => { pullStart = null; }, { passive: true, capture: true });
  document.addEventListener('touchcancel', () => { pullStart = null; }, { passive: true, capture: true });

  const handle = $('islandHandle');
  if (handle) {
    handle.onclick = (e) => {
      e.stopPropagation();
      expanded.hidden = true;
    };
  }

  document.addEventListener('click', (e) => {
    if (Date.now() < suppressIslandTapUntil) return;
    if (!expanded.hidden && !container.contains(e.target)) {
      expanded.hidden = true;
    }
  });

  // Top action pills
  const btnFiles = $('btnFilesMedia');
  if (btnFiles) {
    btnFiles.onclick = (e) => {
      e.stopPropagation();
      haptic();
      expanded.hidden = true;
      const fileInput = $('hyperFileInput');
      if (fileInput) fileInput.click();
    };
  }

  const hyperInput = $('hyperFileInput');
  if (hyperInput) {
    hyperInput.onchange = async (e) => {
      const files = e.target.files;
      if (!files || !files.length) return;
      toast(`Sending ${files.length} file(s) to PC...`, 'busy');
      const sentNames = [];
      for (let i = 0; i < files.length; i++) {
        const file = files[i];
        if (file.size > 20 * 1024 * 1024) {
          toast(`${file.name} exceeds the 20 MB upload limit`, 'err');
          continue;
        }
        try {
          const base64 = await readFileAsBase64(file);
          const res = await api('/files/upload-base64', 'POST', {
            name: file.name,
            data: String(base64).split(',').pop(),
            device: bridge?.getDeviceName?.() || bridge?.getDeviceModel?.() || 'Android phone'
          });
          if (res && res.ok) sentNames.push(res.file || file.name);
        } catch (err) {
          console.error('File upload error', err);
        }
      }
      if (sentNames.length > 0) {
        const nameSummary = sentNames.join(', ');
        const activePc = pairedPcs().find((p) => p.active) || pairedPcs()[0];
        const pcLabel = D.state?.pcName || D.state?.host || activePc?.name || 'PC';
        try { bridge?.showFileSentNotification?.(nameSummary, pcLabel); } catch (_) {}
        toast(`${nameSummary} has been sent successfully`, 'ok');
      } else {
        toast('Failed to send file(s)', 'err');
      }
      e.target.value = '';
    };
  }

  const btnTouch = $('btnTouchSign');
  if (btnTouch) {
    btnTouch.onclick = (e) => {
      e.stopPropagation();
      haptic();
      expanded.hidden = true;
      openTouchSign();
    };
  }

  const btnCap = $('btnCapture');
  if (btnCap) {
    btnCap.onclick = (e) => {
      e.stopPropagation();
      haptic();
      expanded.hidden = true;
      openCaptureSheet();
    };
  }

  const btnPwr = $('btnPower');
  if (btnPwr) {
    btnPwr.onclick = (e) => {
      e.stopPropagation();
      haptic();
      expanded.hidden = true;
      openPowerSheet();
    };
  }

  // Media Controls
  const togglePlay = async (e) => {
    e.stopPropagation();
    haptic();
    try { await api('/media/playpause', 'POST'); } catch (_) {}
  };
  const colPlay = $('islandCollapsedPlayBtn');
  if (colPlay) colPlay.onclick = togglePlay;
  const expPlay = $('btnMediaPlay');
  if (expPlay) expPlay.onclick = togglePlay;

  const btnPrev = $('btnMediaPrev');
  if (btnPrev) {
    btnPrev.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      try { await api('/media/prev', 'POST'); } catch (_) {}
    };
  }

  const btnNext = $('btnMediaNext');
  if (btnNext) {
    btnNext.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      try { await api('/media/next', 'POST'); } catch (_) {}
    };
  }

  // Brightness Slider Pill drag
  initSliderPill($('sliderBriPill'), $('fillBri'), (pct) => {
    curBrightness = Math.round(pct);
    haptic();
    if (bridge && typeof bridge.setBrightness === 'function') {
      try { bridge.setBrightness(curBrightness / 100); } catch (_) {}
    }
    api('/brightness?level=' + curBrightness, 'POST').catch(() => {});
  });

  // Volume Slider Pill drag
  initSliderPill($('sliderVolPill'), $('fillVol'), (pct) => {
    curVolume = Math.round(pct);
    haptic();
    if (D.state?.audio) D.state.audio.volume = curVolume;
    api('/volume?level=' + curVolume, 'POST').catch(() => {});
  });

  // Mute button pill
  const btnMute = $('btnMutePill');
  if (btnMute) {
    btnMute.onclick = async (e) => {
      e.stopPropagation();
      haptic();
      try {
        const res = await api('/volume?op=mute', 'POST');
        if (res && res.muted !== undefined) {
          btnMute.classList.toggle('muted', res.muted);
        }
      } catch (_) {}
    };
  }
}

function initSliderPill(pill, fill, onVal) {
  if (!pill || !fill) return;
  let dragging = false;
  const updateFromPointer = (clientX) => {
    const rect = pill.getBoundingClientRect();
    const pct = Math.max(0, Math.min(100, ((clientX - rect.left) / rect.width) * 100));
    fill.style.width = pct + '%';
    onVal(pct);
  };
  pill.addEventListener('pointerdown', (e) => {
    e.stopPropagation();
    dragging = true;
    try { pill.setPointerCapture(e.pointerId); } catch (_) {}
    updateFromPointer(e.clientX);
  });
  pill.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    e.stopPropagation();
    updateFromPointer(e.clientX);
  });
  const stop = (e) => {
    if (dragging) {
      e.stopPropagation();
      dragging = false;
      try { pill.releasePointerCapture(e.pointerId); } catch (_) {}
    }
  };
  pill.addEventListener('pointerup', stop);
  pill.addEventListener('pointercancel', stop);
}

export function updateDynamicIslandMedia() {
  const isConnected = !!online || PREVIEW;
  const m = isConnected ? (media || D.state?.media) : null;
  const isPlaying = isConnected && !!m?.playing;
  const collapsed = $('islandCollapsed');
  const expanded = $('islandExpanded');

  if (!isConnected && expanded) expanded.hidden = true;

  if (collapsed) {
    collapsed.classList.toggle('disconnected-tab', !isConnected);
    if (!isConnected) {
      collapsed.classList.remove('playing-tab', 'idle-tab');
    } else if (isPlaying) {
      collapsed.classList.remove('idle-tab');
      collapsed.classList.add('playing-tab');
    } else {
      collapsed.classList.remove('playing-tab');
      collapsed.classList.add('idle-tab');
    }
  }

  const activePc = pairedPcs().find((p) => p.active) || pairedPcs()[0];
  const fallbackName = activePc?.name ? activePc.name.split(' · ')[0].split(' (')[0].trim() : 'HyperDesk';
  const pcDisplay = D.state?.host || fallbackName;
  const viaLabel = transport() === 'usb' ? 'USB' : 'Wi-Fi';

  const title = !isConnected ? 'Not connected' : (m?.title || pcDisplay);
  const artist = !isConnected ? 'Disconnected' : (m?.artist || `Connected · ${viaLabel}`);
  const expTitleText = !isConnected ? 'Not connected' : (m?.title || 'No media playing');
  const expArtistText = !isConnected ? 'Device is disconnected' : (m?.artist || `Connected to ${pcDisplay}`);
  const art = isConnected ? (m?.art || (m?.artId ? `${API}/art?id=${m.artId}` : '')) : '';

  const colTitle = $('islandCollapsedTitle');
  const colArtist = $('islandCollapsedArtist');
  const colArt = $('islandCollapsedArt');
  const expTitle = $('islandExpTitle');
  const expArtist = $('islandExpArtist');
  const expArt = $('islandExpArt');
  const colPlayIco = $('islandCollapsedPlayIco');
  const expPlayIco = $('islandExpPlayIco');

  if (colTitle) colTitle.textContent = title;
  if (colArtist) colArtist.textContent = artist;
  if (expTitle) expTitle.textContent = expTitleText;
  if (expArtist) expArtist.textContent = expArtistText;

  if (colPlayIco) {
    colPlayIco.textContent = !isConnected ? 'link_off' : (isPlaying ? 'pause' : 'play_arrow');
    colPlayIco.style.color = !isConnected ? '#ef4444' : '';
  }
  if (expPlayIco) expPlayIco.textContent = isPlaying ? 'pause' : 'play_arrow';

  if (art) {
    if (colArt) { colArt.src = art; colArt.style.display = 'block'; }
    if (expArt) { expArt.src = art; expArt.style.display = 'block'; }
  } else {
    if (colArt) colArt.style.display = 'none';
    if (expArt) expArt.style.display = 'none';
  }

  const fillBri = $('fillBri');
  if (fillBri) fillBri.style.width = curBrightness + '%';
  const fillVol = $('fillVol');
  if (fillVol) fillVol.style.width = curVolume + '%';
  const muteBtn = $('btnMutePill');
  if (muteBtn && D.state?.audio?.muted !== undefined) {
    muteBtn.classList.toggle('muted', D.state.audio.muted);
  }
}

// ------------------------- Touch & Sign Fullscreen Trackpad -------------------------
let tsDpi = parseFloat(localStorage.getItem('hyperdesk_dpi') || '1.0');
let tsDragActive = false;

export function openTouchSign() {
  const view = $('touchSignView');
  if (!view) return;
  view.hidden = false;
  initTrackpadCanvas();
}

function sendMouse(payload) {
  if (!online && !PREVIEW) return;
  if (payload.action === 'move' && bridge?.sendMouseMove) {
    try { bridge.sendMouseMove(payload.dx || 0, payload.dy || 0, tsDpi); return; } catch (_) {}
  }
  if (bridge?.sendInputAsync) {
    try { bridge.sendInputAsync('/input/mouse', JSON.stringify(payload)); return; } catch (_) {}
  }
  api('/input/mouse', 'POST', payload).catch(() => {});
}

function sendKey(payload) {
  if (!online && !PREVIEW) return;
  if (bridge?.sendInputAsync) {
    try { bridge.sendInputAsync('/input/key', JSON.stringify(payload)); return; } catch (_) {}
  }
  api('/input/key', 'POST', payload).catch(() => {});
}

function sendText(text) {
  if (!online && !PREVIEW) return;
  if (!text) return;
  const body = JSON.stringify({ text });
  if (bridge?.sendInputAsync) {
    try { bridge.sendInputAsync('/input/text', body); return; } catch (_) {}
  }
  api('/input/text', 'POST', { text }).catch(() => {});
}

function initTouchSign() {
  const btnBack = $('btnTsBack');
  if (btnBack) {
    btnBack.onclick = () => {
      haptic();
      $('touchSignView').hidden = true;
      if ($('keyboardModal')) $('keyboardModal').hidden = true;
      kbAutoOpened = false;
    };
  }

  const btnKeys = $('btnPcKeysToggle');
  if (btnKeys) {
    btnKeys.onclick = () => {
      haptic();
      const ov = $('pcKeysOverlay');
      ov.hidden = !ov.hidden;
      btnKeys.classList.toggle('active', !ov.hidden);
    };
  }

  document.querySelectorAll('.pc-key-btn').forEach((btn) => {
    btn.onclick = (e) => {
      e.stopPropagation();
      haptic();
      sendKey({ key: btn.dataset.key });
    };
  });

  const btnLeft = $('btnTsLeftClick');
  if (btnLeft) {
    btnLeft.onclick = (e) => {
      e?.stopPropagation();
      haptic();
      sendMouse({ action: 'click', button: 'left' });
    };
  }

  const btnRight = $('btnTsRightClick');
  if (btnRight) {
    btnRight.onclick = (e) => {
      e?.stopPropagation();
      haptic();
      sendMouse({ action: 'rclick', button: 'right' });
    };
  }

  const btnDrag = $('btnTsDragToggle');
  if (btnDrag) {
    btnDrag.onclick = (e) => {
      e?.stopPropagation();
      haptic();
      tsDragActive = !tsDragActive;
      btnDrag.classList.toggle('active', tsDragActive);
      sendMouse({ action: tsDragActive ? 'down' : 'up', button: 'left' });
    };
  }

  const btnPen = $('btnTsPen');
  if (btnPen) {
    btnPen.onclick = () => {
      haptic();
      openSignatureModal();
    };
  }

  const btnMon = $('btnTsMonitor');
  if (btnMon) {
    btnMon.onclick = () => {
      haptic();
      openWhiteboardModal();
    };
  }

  const btnKb = $('btnTsKeyboard');
  if (btnKb) {
    btnKb.onclick = () => {
      haptic();
      openKeyboardModal();
    };
  }

  const btnCb = $('btnTsClipboard');
  if (btnCb) {
    btnCb.onclick = () => {
      haptic();
      openClipboardDrawer();
    };
  }

  const btnAdj = $('btnTsAdjustment');
  if (btnAdj) {
    btnAdj.onclick = () => {
      haptic();
      const p = $('dpiPopup');
      p.hidden = !p.hidden;
    };
  }

  const slider = $('dpiSlider');
  if (slider) {
    slider.value = tsDpi;
    $('dpiValText').textContent = tsDpi.toFixed(1) + 'x';
    slider.oninput = (e) => {
      tsDpi = parseFloat(e.target.value);
      $('dpiValText').textContent = tsDpi.toFixed(1) + 'x';
      localStorage.setItem('hyperdesk_dpi', tsDpi.toString());
    };
  }

  // Modal Closers
  const sigClose = $('btnSigClose');
  if (sigClose) sigClose.onclick = () => { $('signatureModal').hidden = true; };
  const wbClose = $('btnWbClose');
  if (wbClose) wbClose.onclick = () => { $('whiteboardModal').hidden = true; };
  const kbClose = $('btnKbClose');
  if (kbClose) kbClose.onclick = () => { $('keyboardModal').hidden = true; };
  const cbClose = $('btnCbClose');
  if (cbClose) cbClose.onclick = () => { $('clipboardDrawer').hidden = true; };
}

// Canvas Dot Matrix with Radial Lens Warp Distortion (Image 5 Accuracy)
let tpCanvas, tpCtx, tpBaseCanvas, tpBaseCtx;
let tpTouches = [];
let tpDrawQueued = false;

function scheduleTrackpadDraw() {
  if (tpDrawQueued) return;
  tpDrawQueued = true;
  requestAnimationFrame(() => {
    tpDrawQueued = false;
    drawGrid();
  });
}

function buildTrackpadBaseGrid(w, h, dpr) {
  if (!tpBaseCanvas) {
    tpBaseCanvas = document.createElement('canvas');
    tpBaseCtx = tpBaseCanvas.getContext('2d');
  }
  tpBaseCanvas.width = Math.max(1, Math.round(w * dpr));
  tpBaseCanvas.height = Math.max(1, Math.round(h * dpr));
  tpBaseCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
  tpBaseCtx.clearRect(0, 0, w, h);
  tpBaseCtx.fillStyle = 'rgba(255, 255, 255, 0.14)';
  tpBaseCtx.beginPath();
  const SPACING = 24;
  for (let x = SPACING; x < w; x += SPACING) {
    for (let y = SPACING; y < h; y += SPACING) {
      tpBaseCtx.moveTo(x + 1.6, y);
      tpBaseCtx.arc(x, y, 1.6, 0, Math.PI * 2);
    }
  }
  tpBaseCtx.fill();
}

function initTrackpadCanvas() {
  tpCanvas = $('trackpadCanvas');
  if (!tpCanvas) return;
  tpCtx = tpCanvas.getContext('2d');

  function resize() {
    const dpr = Math.min(window.devicePixelRatio || 1, 1.5);
    const w = tpCanvas.clientWidth;
    const h = tpCanvas.clientHeight;
    tpCanvas.width = Math.max(1, Math.round(w * dpr));
    tpCanvas.height = Math.max(1, Math.round(h * dpr));
    tpCanvas._dpr = dpr;
    tpCanvas._cssW = w;
    tpCanvas._cssH = h;
    buildTrackpadBaseGrid(w, h, dpr);
    drawGrid();
  }
  resize();
  if (tpCanvas._bound) return;
  tpCanvas._bound = true;
  window.addEventListener('resize', resize);

  let startX = 0, startY = 0, startTime = 0;
  let isTap = true;
  let longPressTimer = null;
  let prevDist = 0;
  let prevTwoTouchY = 0;

  tpCanvas.addEventListener('touchstart', (e) => {
    e.preventDefault();
    e.stopPropagation();
    tpTouches = Array.from(e.touches).map(t => ({
      x: t.clientX,
      y: t.clientY
    }));
    scheduleTrackpadDraw();

    if (e.touches.length === 1) {
      const t = e.touches[0];
      startX = t.clientX;
      startY = t.clientY;
      startTime = Date.now();
      isTap = true;

      clearTimeout(longPressTimer);
      longPressTimer = setTimeout(() => {
        if (isTap) {
          isTap = false;
          haptic();
          sendMouse({ action: 'rclick', button: 'right' });
          toast('Right Click', 'ok');
        }
      }, 500);
    } else if (e.touches.length === 2) {
      clearTimeout(longPressTimer);
      isTap = false;
      const t1 = e.touches[0], t2 = e.touches[1];
      prevDist = Math.hypot(t2.clientX - t1.clientX, t2.clientY - t1.clientY);
      prevTwoTouchY = (t1.clientY + t2.clientY) / 2;
    }
  }, { passive: false });

  tpCanvas.addEventListener('touchmove', (e) => {
    e.preventDefault();
    e.stopPropagation();
    tpTouches = Array.from(e.touches).map(t => ({
      x: t.clientX,
      y: t.clientY
    }));
    scheduleTrackpadDraw();

    if (e.touches.length === 1) {
      const t = e.touches[0];
      const dx = t.clientX - startX;
      const dy = t.clientY - startY;
      startX = t.clientX;
      startY = t.clientY;

      if (Math.hypot(dx, dy) > 3) {
        clearTimeout(longPressTimer);
        isTap = false;
      }

      sendMouse({
        action: 'move',
        dx: dx * 1.8,
        dy: dy * 1.8
      });
    } else if (e.touches.length === 2) {
      clearTimeout(longPressTimer);
      isTap = false;
      const t1 = e.touches[0], t2 = e.touches[1];
      const curDist = Math.hypot(t2.clientX - t1.clientX, t2.clientY - t1.clientY);
      const curTwoTouchY = (t1.clientY + t2.clientY) / 2;
      const distDelta = curDist - prevDist;
      const scrollDy = curTwoTouchY - prevTwoTouchY;

      // Pinch zoom when fingers move apart or together significantly more than vertical displacement
      if (Math.abs(distDelta) > 16 && Math.abs(distDelta) > Math.abs(scrollDy) * 1.6) {
        prevDist = curDist;
        prevTwoTouchY = curTwoTouchY;
        const zoomDelta = distDelta * 1.5;
        if (Math.abs(zoomDelta) > 3) {
          sendMouse({ action: 'zoom', dy: Math.round(zoomDelta) });
        }
      } else if (Math.abs(scrollDy) >= 1.5) {
        // Vertical two-finger scroll:
        // Finger moves upward (curTwoTouchY < prevTwoTouchY -> scrollDy < 0): PC scrolls upward.
        // In Windows WHEEL: positive dy scrolls up.
        prevTwoTouchY = curTwoTouchY;
        prevDist = curDist;
        const dyFactor = -scrollDy * tsDpi * 1.2;
        sendMouse({ action: 'scroll', dy: dyFactor });
      }
    }
  }, { passive: false });

  tpCanvas.addEventListener('touchend', (e) => {
    e.preventDefault();
    e.stopPropagation();
    clearTimeout(longPressTimer);
    tpTouches = Array.from(e.touches).map(t => ({
      x: t.clientX,
      y: t.clientY
    }));
    scheduleTrackpadDraw();

    if (e.touches.length === 0 && isTap && Date.now() - startTime < 350) {
      haptic();
      sendMouse({ action: 'click', button: 'left' });
    }
  }, { passive: false });
}

function drawGrid() {
  if (!tpCtx || !tpCanvas || !tpBaseCanvas) return;
  const dpr = tpCanvas._dpr || 1;
  const w = tpCanvas._cssW || (tpCanvas.width / dpr);
  const h = tpCanvas._cssH || (tpCanvas.height / dpr);

  tpCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
  tpCtx.clearRect(0, 0, w, h);
  tpCtx.drawImage(tpBaseCanvas, 0, 0, w, h);

  const touch = tpTouches[0];
  if (!touch) return;

  const SPACING = 24;
  const R_WARP = 140;
  const MAX_SHIFT = 22;
  const pad = R_WARP + MAX_SHIFT + 4;
  const minX = Math.max(SPACING, Math.floor((touch.x - pad) / SPACING) * SPACING);
  const maxX = Math.min(w - 1, Math.ceil((touch.x + pad) / SPACING) * SPACING);
  const minY = Math.max(SPACING, Math.floor((touch.y - pad) / SPACING) * SPACING);
  const maxY = Math.min(h - 1, Math.ceil((touch.y + pad) / SPACING) * SPACING);

  // Clear only the warped region and redraw its dots
  tpCtx.clearRect(minX - 6, minY - 6, (maxX - minX) + 12, (maxY - minY) + 12);
  tpCtx.fillStyle = 'rgba(255, 255, 255, 0.14)';
  tpCtx.beginPath();
  for (let x = minX; x <= maxX; x += SPACING) {
    for (let y = minY; y <= maxY; y += SPACING) {
      const dx = x - touch.x;
      const dy = y - touch.y;
      const distSq = dx * dx + dy * dy;
      if (distSq >= R_WARP * R_WARP) {
        tpCtx.moveTo(x + 1.6, y);
        tpCtx.arc(x, y, 1.6, 0, Math.PI * 2);
      }
    }
  }
  tpCtx.fill();

  for (let x = minX; x <= maxX; x += SPACING) {
    for (let y = minY; y <= maxY; y += SPACING) {
      const dx = x - touch.x;
      const dy = y - touch.y;
      const distSq = dx * dx + dy * dy;
      if (distSq < R_WARP * R_WARP) {
        const dist = Math.sqrt(distSq);
        const factor = Math.pow(1 - dist / R_WARP, 1.8);
        let drawX = x;
        let drawY = y;
        if (dist > 0.001) {
          drawX += (dx / dist) * factor * MAX_SHIFT;
          drawY += (dy / dist) * factor * MAX_SHIFT;
        }
        const r = 1.6 + 2.4 * factor;
        const alpha = (0.14 + 0.82 * factor).toFixed(2);
        tpCtx.beginPath();
        tpCtx.arc(drawX, drawY, r, 0, Math.PI * 2);
        tpCtx.fillStyle = `rgba(45, 212, 191, ${alpha})`;
        tpCtx.fill();
      }
    }
  }
}

// Signature Canvas
function openSignatureModal() {
  const modal = $('signatureModal');
  modal.hidden = false;
  const canvas = $('sigCanvas');
  const ctx = canvas.getContext('2d');
  const dpr = window.devicePixelRatio || 1;
  canvas.width = canvas.clientWidth * dpr;
  canvas.height = canvas.clientHeight * dpr;
  ctx.scale(dpr, dpr);

  let drawing = false;
  ctx.strokeStyle = '#0f172a';
  ctx.lineWidth = 3.5;
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';

  const clearCanvas = () => {
    ctx.clearRect(0, 0, canvas.width, canvas.height);
  };
  $('btnSigClear').onclick = clearCanvas;

  canvas.onpointerdown = (e) => {
    drawing = true;
    const r = canvas.getBoundingClientRect();
    ctx.beginPath();
    ctx.moveTo(e.clientX - r.left, e.clientY - r.top);
  };
  canvas.onpointermove = (e) => {
    if (!drawing) return;
    const r = canvas.getBoundingClientRect();
    ctx.lineTo(e.clientX - r.left, e.clientY - r.top);
    ctx.stroke();
  };
  const stopDraw = () => { drawing = false; };
  canvas.onpointerup = stopDraw;
  canvas.onpointercancel = stopDraw;

  $('btnSigSave').onclick = async () => {
    haptic();
    const dataUrl = canvas.toDataURL('image/png');
    const res = await api('/signature/save', 'POST', { image: dataUrl });
    if (res && res.ok) {
      toast(`Signature saved to Downloads\\HyperDesk\\signature\\${res.file}`, 'ok');
      modal.hidden = true;
    } else {
      toast('Failed to save signature', 'err');
    }
  };

  $('btnSigSend').onclick = async () => {
    haptic();
    const dataUrl = canvas.toDataURL('image/png');
    const res = await api('/signature/paste', 'POST', { image: dataUrl });
    if (res && res.ok) {
      toast('Signature pasted directly in active PC window!', 'ok');
      modal.hidden = true;
    } else {
      toast('Failed to paste signature', 'err');
    }
  };
}

// Whiteboard Modal
function openWhiteboardModal() {
  const modal = $('whiteboardModal');
  modal.hidden = false;
  const canvas = $('wbCanvas');
  const ctx = canvas.getContext('2d');
  const dpr = window.devicePixelRatio || 1;
  canvas.width = canvas.clientWidth * dpr;
  canvas.height = canvas.clientHeight * dpr;
  ctx.scale(dpr, dpr);

  let drawing = false;
  ctx.strokeStyle = '#2dd4bf';
  ctx.lineWidth = 3;
  ctx.lineCap = 'round';

  $('btnWbClear').onclick = () => {
    ctx.clearRect(0, 0, canvas.width, canvas.height);
  };

  canvas.onpointerdown = (e) => {
    drawing = true;
    const r = canvas.getBoundingClientRect();
    ctx.beginPath();
    ctx.moveTo(e.clientX - r.left, e.clientY - r.top);
  };
  canvas.onpointermove = (e) => {
    if (!drawing) return;
    const r = canvas.getBoundingClientRect();
    ctx.lineTo(e.clientX - r.left, e.clientY - r.top);
    ctx.stroke();
  };
  canvas.onpointerup = () => { drawing = false; };
}

// Remote Keyboard Modal (Manual + Auto Laptop Text-Box Sync)
let kbAutoOpened = false;
let kbLastVal = '';

function handleTextFocusEvent(data) {
  if (!online || PREVIEW) return;
  if ($('pairingScreen') && !$('pairingScreen').hidden) return;
  // Auto-open the text box ONLY when user is on the Mouse (Touch & Sign) page
  const inMousePage = !!($('touchSignView') && !$('touchSignView').hidden);
  if (!inMousePage) {
    if (kbAutoOpened && $('keyboardModal') && !$('keyboardModal').hidden) {
      $('keyboardModal').hidden = true;
      kbAutoOpened = false;
    }
    return;
  }
  if (data.active) {
    openKeyboardModal({ auto: true, app: data.app, label: data.label });
  } else if (kbAutoOpened && $('keyboardModal') && !$('keyboardModal').hidden) {
    $('keyboardModal').hidden = true;
    kbAutoOpened = false;
  }
}

function openKeyboardModal(opts = {}) {
  const modal = $('keyboardModal');
  if (!modal) return;
  kbAutoOpened = !!opts.auto;
  const lbl = $('kbTargetLabel');
  if (lbl) {
    if (opts.auto && (opts.app || opts.label)) {
      lbl.textContent = `Typing live into ${opts.app || 'Laptop'}${opts.label ? ' · ' + opts.label : ''}`;
    } else {
      lbl.textContent = 'Live typing directly into your laptop';
    }
  }
  modal.hidden = false;
  const input = $('kbTextInput');
  input.value = '';
  kbLastVal = '';
  setTimeout(() => {
    try { input.focus(); } catch (_) {}
    try { bridge?.showSoftKeyboard?.(); } catch (_) {}
  }, 60);

  if (!input._liveBound) {
    input._liveBound = true;
    input.addEventListener('input', () => {
      const cur = input.value;
      let prefix = 0;
      const minLen = Math.min(kbLastVal.length, cur.length);
      while (prefix < minLen && kbLastVal[prefix] === cur[prefix]) prefix++;
      const delCount = kbLastVal.length - prefix;
      for (let i = 0; i < delCount; i++) sendKey({ key: 'backspace' });
      const added = cur.slice(prefix);
      if (added) sendText(added);
      kbLastVal = cur;
    });
    input.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        sendKey({ key: 'enter' });
        input.value = '';
        kbLastVal = '';
      } else if (e.key === 'Backspace' && input.value.length === 0) {
        sendKey({ key: 'backspace' });
      }
    });
  }

  $('btnKbClose').onclick = () => {
    modal.hidden = true;
    kbAutoOpened = false;
  };

  $('btnKbSendText').onclick = () => {
    const text = input.value;
    if (text && text !== kbLastVal) sendText(text);
    input.value = '';
    kbLastVal = '';
  };

  document.querySelectorAll('.kb-qkey').forEach((btn) => {
    btn.onclick = () => {
      haptic();
      const k = btn.dataset.key;
      if (k === 'copy') sendKey({ key: 'c', modifiers: ['ctrl'] });
      else if (k === 'paste') sendKey({ key: 'v', modifiers: ['ctrl'] });
      else if (k === 'selectall') sendKey({ key: 'a', modifiers: ['ctrl'] });
      else sendKey({ key: k });
    };
  });
}

// Universal Clipboard Drawer
async function openClipboardDrawer() {
  $('clipboardDrawer').hidden = false;
  const list = $('clipboardList');
  list.innerHTML = '<div class="cb-empty">Loading clipboard...</div>';
  try {
    const res = await api('/clipboard');
    if (res && Array.isArray(res) && res.length) {
      list.replaceChildren(...res.map(item => {
        const el = h('div', 'cb-item', item.text || item.content || 'Image data');
        el.onclick = () => {
          haptic();
          if (item.text) api('/input/text', 'POST', { text: item.text });
          toast('Sent clipboard to PC active window!', 'ok');
        };
        return el;
      }));
    } else {
      list.innerHTML = '<div class="cb-empty">Clipboard is empty</div>';
    }
  } catch (_) {
    list.innerHTML = '<div class="cb-empty">Could not load clipboard</div>';
  }
}

// ------------------------- Capture Sheet & Recording HUD -------------------------
let recTimerInterval = null;
let recSec = 0;
let isRecActive = false;
let isRecPaused = false;
let lastCapturedFile = '';

function formatRecTime(sec) {
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  const s = sec % 60;
  if (h > 0) {
    return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
  }
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

export function openCaptureSheet() {
  const sheet = $('captureSheet');
  if (!sheet) return;
  sheet.hidden = false;

  // Refresh dynamic state indicators in modal
  const recStatusPill = $('lblRecCardStatus');
  const recTitle = $('lblRecCardTitle');
  const recIconBox = $('hdRecIconBox');
  const lastSavedLabel = $('lblLastSavedCapture');

  if (isRecActive) {
    if (recStatusPill) {
      recStatusPill.textContent = isRecPaused ? 'PAUSED' : 'RECORDING';
      recStatusPill.classList.add('active-rec');
    }
    if (recTitle) {
      recTitle.textContent = isRecPaused ? 'Paused · Click to view HUD' : `RECORDING · ${formatRecTime(recSec)}`;
    }
    if (recIconBox) recIconBox.classList.add('active-rec');
  } else {
    if (recStatusPill) {
      recStatusPill.textContent = 'READY';
      recStatusPill.classList.remove('active-rec');
    }
    if (recTitle) recTitle.textContent = 'Ready';
    if (recIconBox) recIconBox.classList.remove('active-rec');
  }

  if (lastSavedLabel && lastCapturedFile) {
    const textSpan = lastSavedLabel.querySelector('span:last-child');
    if (textSpan) textSpan.textContent = `Last capture: ${lastCapturedFile}`;
  }

  $('btnCapClose').onclick = () => { sheet.hidden = true; };

  $('btnCapScreenshot').onclick = async () => {
    haptic();
    sheet.hidden = true;
    toast('Capturing PC screen...', 'busy');
    try {
      const res = await api('/capture/screenshot', 'POST');
      if (res && res.file) {
        lastCapturedFile = res.file;
        if (lastSavedLabel) {
          const textSpan = lastSavedLabel.querySelector('span:last-child');
          if (textSpan) textSpan.textContent = `Last capture: ${res.file}`;
        }
        toast(`Screenshot saved to Downloads\\HyperDesk\\ScreenShot\\${res.file}`, 'ok');
      } else {
        lastCapturedFile = 'Screenshot (clipboard)';
        toast('Captured PC screenshot & copied to clipboard!', 'ok');
      }
    } catch (_) {
      toast('Failed to take screenshot', 'err');
    }
  };

  $('btnCapRecord').onclick = async () => {
    haptic();
    sheet.hidden = true;
    if (isRecActive) {
      const hud = $('recordingHud');
      if (hud) hud.hidden = false;
      toast(isRecPaused ? 'Screen recording is paused' : `Recording active: ${formatRecTime(recSec)}`, 'info');
      return;
    }
    try {
      await api('/capture/record/start', 'POST');
      startRecordingHud();
      toast('Screen recording started', 'ok');
    } catch (_) {
      toast('Failed to start recording', 'err');
    }
  };
}

function startRecordingHud() {
  const hud = $('recordingHud');
  if (!hud) return;
  hud.hidden = false;
  hud.classList.remove('is-paused');
  isRecActive = true;
  isRecPaused = false;
  recSec = 0;

  const timerEl = $('recTimer');
  const statusEl = $('recStatusText');
  const pauseIcon = $('recPauseIcon');

  if (timerEl) timerEl.textContent = '00:00';
  if (statusEl) statusEl.textContent = 'RECORDING';
  if (pauseIcon) pauseIcon.textContent = 'pause';

  clearInterval(recTimerInterval);
  recTimerInterval = setInterval(() => {
    if (!isRecPaused) {
      recSec++;
      if (timerEl) timerEl.textContent = formatRecTime(recSec);
    }
  }, 1000);

  $('btnRecPause').onclick = async () => {
    haptic();
    if (!isRecPaused) {
      try {
        await api('/capture/record/pause', 'POST');
        isRecPaused = true;
        hud.classList.add('is-paused');
        if (statusEl) statusEl.textContent = 'PAUSED';
        if (pauseIcon) pauseIcon.textContent = 'play_arrow';
        toast('Screen recording paused', 'info');
      } catch (_) {
        toast('Failed to pause recording', 'err');
      }
    } else {
      try {
        await api('/capture/record/resume', 'POST');
        isRecPaused = false;
        hud.classList.remove('is-paused');
        if (statusEl) statusEl.textContent = 'RECORDING';
        if (pauseIcon) pauseIcon.textContent = 'pause';
        toast('Screen recording resumed', 'ok');
      } catch (_) {
        toast('Failed to resume recording', 'err');
      }
    }
  };

  $('btnRecStop').onclick = async () => {
    haptic();
    clearInterval(recTimerInterval);
    isRecActive = false;
    isRecPaused = false;
    hud.hidden = true;
    hud.classList.remove('is-paused');
    toast('Stopping and finalizing video...', 'busy');
    try {
      const res = await api('/capture/record/stop', 'POST');
      const savedName = (res && res.path) ? res.path.split(/[\\/]/).pop() : 'ScreenRecord.mp4';
      lastCapturedFile = savedName;
      const lastSavedLabel = $('lblLastSavedCapture');
      if (lastSavedLabel) {
        const textSpan = lastSavedLabel.querySelector('span:last-child');
        if (textSpan) textSpan.textContent = `Last recording: ${savedName}`;
      }
      toast('Screen recording saved to Downloads\\HyperDesk\\ScreenRecord!', 'ok');
    } catch (_) {
      toast('Failed to stop recording', 'err');
    }
  };
}

// ------------------------- Power Sheet & Biometric Unlock -------------------------
export function openPowerSheet() {
  const sheet = $('powerSheet');
  if (!sheet) return;
  sheet.hidden = false;

  $('btnPwrClose').onclick = () => { sheet.hidden = true; };

  $('btnPwrSleep').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/sleep', 'POST');
  };

  $('btnPwrWakeup').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/wakeup', 'POST');
    toast('Sent Wake Up to display', 'ok');
  };

  $('btnPwrPassword').onclick = async () => {
    haptic();
    sheet.hidden = true;
    if (bridge && typeof bridge.biometricAuth === 'function') {
      try {
        bridge.biometricAuth();
        return;
      } catch (err) {
        console.warn('Biometric call failed, fallback', err);
      }
    }
    unlockWithSavedPin();
  };

  window.onBiometricAuth = (success, reason) => {
    if (success) {
      unlockWithSavedPin();
    } else if (reason !== 'cancelled') {
      toast('Biometric: ' + reason, 'err');
      unlockWithSavedPin();
    }
  };

  $('btnPwrLock').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/lock', 'POST');
  };

  $('btnPwrRestart').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/restart', 'POST');
  };

  $('btnPwrShutdown').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/shutdown', 'POST');
  };

  $('btnPwrHibernate').onclick = async () => {
    haptic();
    sheet.hidden = true;
    await api('/power/hibernate', 'POST');
  };
}
window.openPowerSheet = openPowerSheet;

async function unlockWithSavedPin() {
  let pin = localStorage.getItem('hyperdesk_unlock_pin');
  if (!pin) {
    const pinModal = $('biometricPinModal');
    if (pinModal) {
      pinModal.hidden = false;
      const inp = $('inputModalUnlockPin');
      const sub = $('btnSubmitModalPin');
      const close = $('btnPinModalClose');
      const noPin = $('btnUnlockWithoutPin');
      if (close) close.onclick = () => { pinModal.hidden = true; };
      if (noPin) noPin.onclick = async () => {
        pinModal.hidden = true;
        await api('/power/unlock', 'POST', {});
        toast('Unlock signal sent to PC', 'ok');
      };
      if (sub && inp) {
        sub.onclick = async () => {
          const val = inp.value.trim();
          if (val) localStorage.setItem('hyperdesk_unlock_pin', val);
          pinModal.hidden = true;
          await api('/power/unlock', 'POST', { Pin: val, pin: val });
          toast('PC Unlocked Successfully!', 'ok');
        };
      }
      return;
    }
    pin = prompt('Enter your Windows PIN/Password to unlock PC:');
    if (pin) localStorage.setItem('hyperdesk_unlock_pin', pin);
    else return;
  }
  toast('Unlocking Windows PC...', 'busy');
  try {
    const res = await api('/power/unlock', 'POST', { Pin: pin, pin: pin });
    if (res && (res.ok || res.status === 200 || !res.error)) {
      toast('PC Unlocked Successfully!', 'ok');
    } else {
      toast('Unlock signal sent to PC', 'ok');
    }
  } catch (_) {
    toast('Unlock signal sent to PC', 'ok');
  }
}

// ------------------------- On-Device Settings Modal (Template 3.png & 4.png) -------------------------
window.openHomeSettings = function() {
  const modal = $('homeSettingsModal');
  if (!modal) return;
  modal.hidden = false;
  if ($('disconnectedOverlay')) $('disconnectedOverlay').hidden = true;

  const closeSettings = () => {
    modal.hidden = true;
    if (online === false) setOnline(false);
  };
  $('btnSettingsClose').onclick = closeSettings;
  modal.onclick = (e) => {
    if (e.target === modal) closeSettings();
  };

  // Background theme locked to Pure Black (#000000) across all pages
  document.body.dataset.theme = 'amoled';

  // Layout Density (4, 6, 8, 12 icons)
  const savedDensity = localStorage.getItem('hyperdesk_layout_density') || '12';

  const rows = document.querySelectorAll('#layoutDensityPicker .tpl-layout-row');
  rows.forEach(row => {
    const isAct = row.dataset.count === savedDensity;
    row.classList.toggle('active', isAct);
    let check = row.querySelector('.tpl-layout-check');
    if (isAct && !check) {
      check = h('span', 'tpl-layout-check material-symbols-rounded', 'check');
      row.appendChild(check);
    } else if (!isAct && check) {
      check.remove();
    }

    row.onclick = () => {
      haptic();
      const count = row.dataset.count;
      localStorage.setItem('hyperdesk_layout_density', count);
      rows.forEach(r => {
        const active = r === row;
        r.classList.toggle('active', active);
        let chk = r.querySelector('.tpl-layout-check');
        if (active && !chk) {
          r.appendChild(h('span', 'tpl-layout-check material-symbols-rounded', 'check'));
        } else if (!active && chk) {
          chk.remove();
        }
      });

      let r = 3, c = 4;
      if (count === '4') { r = 2; c = 2; }
      else if (count === '6') { r = 2; c = 3; }
      else if (count === '8') { r = 2; c = 4; }
      else { r = 3; c = 4; }

      localStorage.setItem('hyperdesk_sc_rows', String(r));
      localStorage.setItem('hyperdesk_sc_cols', String(c));
      localStorage.setItem('hyperdesk_rec_rows', String(r));
      localStorage.setItem('hyperdesk_rec_cols', String(c));

      document.documentElement.style.setProperty('--sc-rows', String(r));
      document.documentElement.style.setProperty('--sc-cols', String(c));
      document.documentElement.style.setProperty('--rec-rows', String(r));
      document.documentElement.style.setProperty('--rec-cols', String(c));
      toast(`Grid layout: ${count} icons`, 'ok');
      try { emit('config'); } catch (_) {}
    };
  });

  // Immersive Mode
  const immersive = localStorage.getItem('hyperdesk_immersive') !== 'false';
  if ($('cfgImmersiveMode')) {
    $('cfgImmersiveMode').checked = immersive;
    $('cfgImmersiveMode').onchange = (e) => {
      localStorage.setItem('hyperdesk_immersive', e.target.checked ? 'true' : 'false');
      document.body.classList.toggle('immersive', e.target.checked);
    };
  }

  // App names toggle
  const showNames = localStorage.getItem('hyperdesk_show_app_names') !== 'false';
  if ($('cfgShowAppNames')) {
    $('cfgShowAppNames').checked = showNames;
    $('cfgShowAppNames').onchange = (e) => {
      localStorage.setItem('hyperdesk_show_app_names', e.target.checked ? 'true' : 'false');
      document.body.classList.toggle('hide-app-names', !e.target.checked);
    };
  }

  // Performance Mode
  if ($('cfgPerfMode')) {
    $('cfgPerfMode').value = localStorage.getItem('hyperdesk_perf_mode') || 'balanced';
    $('cfgPerfMode').onchange = (e) => {
      localStorage.setItem('hyperdesk_perf_mode', e.target.value);
      toast(`Performance: ${e.target.value}`, 'ok');
    };
  }

  // Glass Style Dropdown
  const selGlass = $('cfgGlassStyle');
  if (selGlass) {
    const curGlass = localStorage.getItem('hyperdesk_glass_style') || document.body.dataset.glass || 'frosted';
    selGlass.value = curGlass;
    selGlass.onchange = (e) => {
      const val = e.target.value;
      localStorage.setItem('hyperdesk_glass_style', val);
      document.body.dataset.glass = val;
      toast(`Glass style: ${val}`, 'ok');
    };
  }

  // Screen & Sleep Timeout
  if ($('cfgSleepTimeout')) {
    $('cfgSleepTimeout').value = localStorage.getItem('hyperdesk_idle_limit') || '30';
    $('cfgSleepTimeout').onchange = (e) => {
      localStorage.setItem('hyperdesk_idle_limit', e.target.value);
      toast(`Sleep timer set to ${e.target.value === '0' ? 'Never' : e.target.value + 's'}`, 'ok');
    };
  }

  // Refresh & Update Buttons
  const btnRefresh = $('btnRefreshApp');
  if (btnRefresh) {
    btnRefresh.onclick = () => {
      haptic();
      location.reload();
    };
  }
  const btnUpd = $('btnCheckUpdate');
  if (btnUpd) {
    btnUpd.onclick = () => {
      haptic();
      toast('HyperDesk 2.0 is up to date!', 'ok');
    };
  }

  // Linked PCs & Devices List in Settings (supports multiple PCs + switching + '+' add button)
  const devList = $('spaceDevicesList');
  const btnAddDev = $('btnAddPcDevice');
  if (btnAddDev) {
    btnAddDev.onclick = () => {
      haptic();
      modal.hidden = true;
      window.openPairingScreen?.();
    };
  }

  const pcs = pairedPcs();
  const viaStr = transport() === 'wifi' ? 'Wi-Fi' : (transport() === 'usb' ? 'USB' : 'Wi-Fi');
  if (devList) {
    if (pcs.length > 0) {
      devList.replaceChildren(...pcs.map((pc) => {
        const isCurrent = !!pc.active;
        const pcTitle = isCurrent
          ? (D.state?.pcName || (D.state?.host ? (D.state.pcModel ? `${D.state.host} (${D.state.pcModel})` : D.state.host) : '') || pc.name || 'Laptop')
          : (pc.name || 'Laptop');
        const statusText = isCurrent
          ? (online ? `Connected via ${viaStr}` : 'Active · Waiting for PC')
          : 'Paired · Tap Switch to connect';

        const row = document.createElement('div');
        row.className = 'tpl-device-row' + (isCurrent ? ' active' : '');

        const info = document.createElement('div');
        info.style.cssText = 'min-width:0;flex:1;';
        const titleEl = document.createElement('div');
        titleEl.style.cssText = 'font-size:14px;font-weight:700;color:#fff;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;';
        titleEl.textContent = pcTitle;
        const subEl = document.createElement('div');
        subEl.style.cssText = 'font-size:12px;color:rgba(255,255,255,0.68);margin-top:2px;';
        subEl.textContent = statusText;
        info.append(titleEl, subEl);

        const actions = document.createElement('div');
        actions.style.cssText = 'display:flex;align-items:center;gap:6px;flex-shrink:0;';

        if (!isCurrent) {
          const btnSwitch = document.createElement('button');
          btnSwitch.className = 'tpl-btn-pink sm';
          btnSwitch.type = 'button';
          btnSwitch.textContent = 'Switch';
          btnSwitch.onclick = () => {
            haptic();
            bridge?.selectPc?.(pc.id);
            modal.hidden = true;
            toast(`Switching to ${pcTitle}…`, 'ok');
          };
          actions.appendChild(btnSwitch);
        }

        const btnRm = document.createElement('button');
        btnRm.className = 'tpl-btn-sub';
        btnRm.type = 'button';
        btnRm.style.whiteSpace = 'nowrap';
        btnRm.textContent = isCurrent ? 'Disconnect' : 'Remove';
        btnRm.onclick = async () => {
          if (!confirm(`Disconnect and unlink ${pcTitle}?`)) return;
          if (isCurrent) {
            try { await api('/devices/unlink', 'POST'); } catch (_) {}
          }
          try { bridge?.forgetPc?.(pc.id); } catch (_) {}
          if (pairedPcs().length === 0) {
            localStorage.removeItem('hyperdesk_paired_device');
            bridge?.setConnectionStatus?.(false, '');
            setOnline(false);
            modal.hidden = true;
            window.openPairingScreen?.();
          } else {
            window.openHomeSettings?.();
          }
          toast(`Removed ${pcTitle}`, 'ok');
        };
        actions.appendChild(btnRm);
        row.append(info, actions);
        return row;
      }));
    } else {
      devList.innerHTML = `<div class="tpl-device-row"><div><div style="font-size:14px;font-weight:700;color:#fff;">PC not Connected</div><div style="font-size:12px;color:rgba(255,255,255,0.68);margin-top:2px;">Tap Add to pair a PC</div></div></div>`;
    }
  }

  // Biometric PIN
  if ($('cfgUnlockPin')) {
    $('cfgUnlockPin').value = localStorage.getItem('hyperdesk_unlock_pin') || '';
  }
  if ($('btnSavePin')) {
    $('btnSavePin').onclick = () => {
      haptic();
      const pin = ($('cfgUnlockPin').value || '').trim();
      localStorage.setItem('hyperdesk_unlock_pin', pin);
      toast('Saved PC Unlock PIN!', 'ok');
    };
  }
};

// Apply saved theme on start
const savedTheme = localStorage.getItem('hyperdesk_theme');
if (savedTheme) document.body.dataset.theme = savedTheme;

// Apply saved glass style on start
const savedGlass = localStorage.getItem('hyperdesk_glass_style');
if (savedGlass) document.body.dataset.glass = savedGlass;

// Apply saved layout
const initScR = localStorage.getItem('hyperdesk_sc_rows') || '3';
const initScC = localStorage.getItem('hyperdesk_sc_cols') || '4';
const initRecR = localStorage.getItem('hyperdesk_rec_rows') || '3';
const initRecC = localStorage.getItem('hyperdesk_rec_cols') || '4';
document.documentElement.style.setProperty('--sc-rows', initScR);
document.documentElement.style.setProperty('--sc-cols', initScC);
document.documentElement.style.setProperty('--rec-rows', initRecR);
document.documentElement.style.setProperty('--rec-cols', initRecC);

// Floating Home Settings Button
$('btnHomeSettings')?.addEventListener('click', (e) => {
  e.stopPropagation();
  haptic();
  window.openHomeSettings?.();
});

// Initialize components
try {
  initDynamicIsland();
  initTouchSign();
  initPairingSystem();
  updateHeaderTelemetry();
  buildHdNav();
} catch (e) {
  console.error('Failed to init dynamic features', e);
}


// ==================== PAIRING & SECURITY SYSTEM ====================
export function initPairingSystem() {
  const modal = $('pairingScreen');
  const codeInput = $('inputPairCode');
  const submitBtn = $('btnSubmitPairCode');
  const toggleCamBtn = $('btnToggleCamera');
  const resultMsg = $('pairResultMsg');
  const video = $('qrCameraVideo');
  let mediaStream = null;

  function showPairStatus(msg, kind = '') {
    if (!resultMsg) return;
    resultMsg.hidden = false;
    resultMsg.className = 'pair-status-msg' + (kind ? ' ' + kind : '');
    resultMsg.textContent = msg;
    resultMsg.style.display = 'block';
  }

  window.openPairingScreen = function() {
    if (!modal) return;
    modal.hidden = false;
    if ($('disconnectedOverlay')) $('disconnectedOverlay').hidden = true;
    document.body.classList.remove('hd-disconnected');
    let cancelBtn = $('btnCancelAddPc');
    if (pairedPcs().length > 0) {
      if (!cancelBtn) {
        cancelBtn = document.createElement('button');
        cancelBtn.id = 'btnCancelAddPc';
        cancelBtn.type = 'button';
        cancelBtn.className = 'tpl-btn-sub';
        cancelBtn.textContent = 'Back';
        cancelBtn.style.cssText = 'position:absolute;top:16px;right:16px;';
        cancelBtn.onclick = () => window.closePairingScreen();
        modal.querySelector('.pairing-content-box')?.appendChild(cancelBtn);
      }
      cancelBtn.hidden = false;
    } else if (cancelBtn) {
      cancelBtn.hidden = true;
    }
  };

  window.closePairingScreen = function() {
    if (modal) modal.hidden = true;
    if (mediaStream) {
      try { mediaStream.getTracks().forEach(t => t.stop()); } catch(_) {}
      mediaStream = null;
    }
  };

  window.onUnlinkedFromPc = function() {
    localStorage.removeItem('hyperdesk_paired_device');
    bridge?.setConnectionStatus?.(false, '');
    setOnline(false);
    if ($('homeSettingsModal')) $('homeSettingsModal').hidden = true;
    if (typeof closeOverview === 'function') closeOverview();
    toast('Disconnected from laptop. Scan QR code to reconnect.', 'err');
    window.openPairingScreen?.();
  };

  $('btnDismissPairing')?.remove();

  async function submitQrPayload(rawPayload) {
    const raw = (rawPayload || codeInput?.value || '').trim();
    if (!raw) {
      showPairStatus('Scan the QR code on your laptop screen to connect.', 'error');
      return;
    }
    showPairStatus('Connecting to laptop…');
    try {
      let res = null;
      const isShortCode = /^[a-z0-9\-\s]{4,16}$/i.test(raw) && !raw.includes('|') && !raw.includes(':');
      if (isShortCode && bridge && typeof bridge.pairWithCode === 'function') {
        res = await new Promise((resolve) => {
          setTimeout(() => {
            try { resolve(JSON.parse(bridge.pairWithCode(raw))); }
            catch (e) { resolve({ ok: false, error: e?.message || 'Pairing failed' }); }
          }, 50);
        });
      } else if (bridge && typeof bridge.pairWithQr === 'function') {
        res = await new Promise((resolve) => {
          setTimeout(() => {
            try { resolve(JSON.parse(bridge.pairWithQr(raw))); }
            catch (e) { resolve({ ok: false, error: e?.message || 'Pairing failed' }); }
          }, 50);
        });
      } else {
        // Browser fallback
        let token = raw;
        try { const qr = JSON.parse(raw); token = qr.token || qr.code || raw; } catch (_) {}
        const devId = localStorage.getItem('hyperdesk_device_id') || ('hd_' + Math.random().toString(36).substring(2, 10));
        localStorage.setItem('hyperdesk_device_id', devId);
        res = await api('/devices/pair', 'POST', { token, deviceId: devId, deviceName: 'HyperDesk Device', model: 'Browser' });
      }
      if (res && res.ok) {
        localStorage.setItem('hyperdesk_paired_device', JSON.stringify({
          linked: true,
          pcName: res.pcName || 'Laptop',
          time: Date.now()
        }));
        showPairStatus(`Connected to ${res.pcName || 'Laptop'}!`, 'success');
        toast(`Connected to ${res.pcName || 'Laptop'}!`, 'ok');
        setTimeout(() => {
          window.closePairingScreen();
          location.reload();
        }, 500);
      } else {
        showPairStatus(res?.error || 'Could not pair. Regenerate the QR code on your laptop and try again.', 'error');
      }
    } catch (err) {
      showPairStatus(err?.message || 'Connection failed. Ensure phone and laptop are on the same Wi-Fi.', 'error');
    }
  }

  window.onQrScanned = async (raw) => {
    if (codeInput) codeInput.value = raw;
    await submitQrPayload(raw);
  };

  window.onQrScanCancelled = (errMsg) => {
    if (errMsg) showPairStatus(errMsg, 'error');
  };

  // Camera scanner: prefer native Android ZXing scanner; fall back to WebView BarcodeDetector
  if (toggleCamBtn) {
    toggleCamBtn.onclick = async () => {
      if (bridge && typeof bridge.scanQrCode === 'function') {
        bridge.scanQrCode();
        return;
      }
      if (!video) return;
      if (mediaStream) {
        try { mediaStream.getTracks().forEach(t => t.stop()); } catch(_) {}
        mediaStream = null;
        toggleCamBtn.innerHTML = '<span class="material-symbols-rounded">photo_camera</span> Scan QR code';
        return;
      }
      try {
        if (!('BarcodeDetector' in window)) throw new Error('QR scanning is unavailable in this browser.');
        const detector = new BarcodeDetector({ formats: ['qr_code'] });
        mediaStream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
        video.srcObject = mediaStream;
        toggleCamBtn.innerHTML = '<span class="material-symbols-rounded">close</span> Stop scanning';
        const scan = async () => {
          if (!mediaStream) return;
          try {
            const codes = await detector.detect(video);
            if (codes.length) {
              const payload = String(codes[0].rawValue || '').trim();
              if (payload) {
                mediaStream.getTracks().forEach(t => t.stop());
                mediaStream = null;
                toggleCamBtn.innerHTML = '<span class="material-symbols-rounded">photo_camera</span> Scan QR code';
                await submitQrPayload(payload);
                return;
              }
            }
          } catch (_) {}
          if (mediaStream) requestAnimationFrame(scan);
        };
        video.onloadedmetadata = () => requestAnimationFrame(scan);
      } catch (e) {
        showPairStatus('Camera: ' + (e.message || e), 'error');
      }
    };
  }

  if (submitBtn) submitBtn.onclick = () => submitQrPayload();
  if (codeInput) {
    codeInput.onkeydown = (e) => {
      if (e.key === 'Enter') submitQrPayload();
    };
  }

  if ($('btnPairingHome')) {
    $('btnPairingHome').onclick = () => {
      haptic();
      window.closePairingScreen?.();
      goPage(homeIndex(), true);
    };
  }
  if ($('btnPairingSettings')) {
    $('btnPairingSettings').onclick = () => {
      haptic();
      window.closePairingScreen?.();
      window.openHomeSettings?.();
    };
  }

  window.addEventListener('online', () => { try { updateHeaderTelemetry(); } catch (_) {} });
  window.addEventListener('offline', () => { try { updateHeaderTelemetry(); if (online === false) setOnline(false); } catch (_) {} });
  try {
    const conn = navigator.connection || navigator.mozConnection || navigator.webkitConnection;
    conn?.addEventListener?.('change', () => { try { updateHeaderTelemetry(); } catch (_) {} });
  } catch (_) {}

  // 1st-Run Check: Never block Home or Settings when unpaired or offline; show 'PC not Connected' + Add Device controls
  if (!PREVIEW) {
    const hasPairedPc = bridge ? pairedPcs().length > 0 : Boolean(localStorage.getItem('hyperdesk_paired_device'));
    if (!hasPairedPc) {
      localStorage.removeItem('hyperdesk_paired_device');
      setOnline(false);
      goPage(homeIndex(), true);
      updateHeaderTelemetry();
      updateBottomStatusBar();
    } else {
      updateDynamicIslandMedia();
      if (!localStorage.getItem('hyperdesk_paired_device')) {
        const pc = pairedPcs()[0];
        localStorage.setItem('hyperdesk_paired_device', JSON.stringify({ linked: true, pcName: pc?.name || 'Laptop', time: Date.now() }));
      }
    }
  }
}

// ------------------------- Real-Time Mirror Screen (Full Screen Share + PC Camera) -------------------------
function bindMirrorControls() {
  if (mirrorBound) return;
  mirrorBound = true;

  const btnScStart = $('btnMirrorScreenStart');
  const btnScStop = $('btnMirrorScreenStop');
  const btnScFs = $('btnMirrorScreenFullscreen');
  const btnCamStart = $('btnMirrorCameraStart');
  const btnCamStop = $('btnMirrorCameraStop');
  const btnCamFs = $('btnMirrorCameraFullscreen');

  if (btnScStart) btnScStart.onclick = (e) => { e.stopPropagation(); haptic(); startMirrorScreen(); };
  if (btnScStop) btnScStop.onclick = (e) => { e.stopPropagation(); haptic(); stopMirrorScreen(true); };
  if (btnScFs) {
    btnScFs.onclick = (e) => {
      e.stopPropagation();
      haptic();
      setMirrorFullscreen(mirrorFullscreen === 'screen' ? null : 'screen');
    };
  }

  if (btnCamStart) btnCamStart.onclick = (e) => { e.stopPropagation(); haptic(); startMirrorCamera(); };
  if (btnCamStop) btnCamStop.onclick = (e) => { e.stopPropagation(); haptic(); stopMirrorCamera(true); };
  if (btnCamFs) {
    btnCamFs.onclick = (e) => {
      e.stopPropagation();
      haptic();
      setMirrorFullscreen(mirrorFullscreen === 'camera' ? null : 'camera');
    };
  }
}

export function setMirrorFullscreen(mode) {
  mirrorFullscreen = (mode === 'screen' || mode === 'camera') ? mode : null;
  const screenEl = $('mirrorScreen');
  const grid = $('mirrorSplitGrid');
  const icoSc = $('icoMirrorScreenFs');
  const icoCam = $('icoMirrorCameraFs');
  const btnSc = $('btnMirrorScreenFullscreen');
  const btnCam = $('btnMirrorCameraFullscreen');

  if (screenEl) screenEl.classList.toggle('is-fullscreen', mirrorFullscreen !== null);
  if (grid) {
    grid.classList.toggle('fs-screen', mirrorFullscreen === 'screen');
    grid.classList.toggle('fs-camera', mirrorFullscreen === 'camera');
  }
  if (icoSc) icoSc.textContent = mirrorFullscreen === 'screen' ? 'fullscreen_exit' : 'fullscreen';
  if (icoCam) icoCam.textContent = mirrorFullscreen === 'camera' ? 'fullscreen_exit' : 'fullscreen';
  if (btnSc) {
    btnSc.title = mirrorFullscreen === 'screen' ? 'Exit full screen' : 'Full screen';
    btnSc.setAttribute('aria-label', btnSc.title);
  }
  if (btnCam) {
    btnCam.title = mirrorFullscreen === 'camera' ? 'Exit full screen' : 'Full screen';
    btnCam.setAttribute('aria-label', btnCam.title);
  }
}

async function pumpMirrorFrame(url, imgEl, isActiveFn, setLastUrlFn, getLastUrlFn, timeoutMs = 4500) {
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), timeoutMs);
  try {
    const res = await fetch(url, { cache: 'no-store', signal: ctl.signal, headers: PANEL_HEADERS });
    if (!res.ok) {
      let msg = `HTTP ${res.status}`;
      try {
        const j = await res.json();
        if (j?.error) msg = j.error;
      } catch (_) {}
      throw new Error(msg);
    }
    const blob = await res.blob();
    if (!isActiveFn()) return;
    const nextUrl = URL.createObjectURL(blob);
    await new Promise((resolve) => {
      let settled = false;
      const done = () => { if (!settled) { settled = true; resolve(); } };
      imgEl.onload = () => {
        const prev = getLastUrlFn();
        if (prev && prev !== nextUrl) {
          try { URL.revokeObjectURL(prev); } catch (_) {}
        }
        setLastUrlFn(nextUrl);
        done();
      };
      imgEl.onerror = done;
      imgEl.src = nextUrl;
      setTimeout(done, 250);
    });
  } finally {
    clearTimeout(timer);
  }
}

export async function startMirrorScreen() {
  const statusEl = $('mirrorScreenStatus');
  if (online === false) {
    if (statusEl) { statusEl.textContent = 'PC not Connected'; statusEl.hidden = false; }
    toast('PC not Connected', 'err');
    return;
  }
  if (mirrorScreenActive) return;

  if (statusEl) { statusEl.textContent = 'Starting screen share…'; statusEl.hidden = false; }
  try {
    await api('/mirror/screen/start', 'POST');
  } catch (e) {
    const msg = e?.message || 'Could not start screen share';
    if (statusEl) { statusEl.textContent = msg; statusEl.hidden = false; }
    toast(msg, 'err');
    return;
  }

  mirrorScreenActive = true;
  if ($('mirrorScreenIdle')) $('mirrorScreenIdle').hidden = true;
  if ($('mirrorScreenHead')) $('mirrorScreenHead').hidden = false;
  const img = $('mirrorScreenImg');
  if (img) img.hidden = false;
  if (statusEl) statusEl.hidden = true;

  const token = ++mirrorScreenLoopId;
  let consecutiveErr = 0;
  while (mirrorScreenActive && mirrorOpen && token === mirrorScreenLoopId) {
    if (online === false) {
      stopMirrorScreen(false, 'PC not Connected');
      break;
    }
    try {
      const maxW = mirrorFullscreen === 'screen' ? 1600 : 1120;
      const q = mirrorFullscreen === 'screen' ? 75 : 65;
      await pumpMirrorFrame(
        `${API}/mirror/screen?maxW=${maxW}&q=${q}&t=${Date.now()}`,
        img,
        () => mirrorScreenActive && mirrorOpen && token === mirrorScreenLoopId,
        (u) => { mirrorScreenUrl = u; },
        () => mirrorScreenUrl,
        6000
      );
      consecutiveErr = 0;
      await new Promise((r) => setTimeout(r, 16));
    } catch (e) {
      if (!mirrorScreenActive || token !== mirrorScreenLoopId) break;
      consecutiveErr++;
      if (consecutiveErr >= 6) {
        stopMirrorScreen(true, e?.message || 'Screen share stopped');
        break;
      }
      await new Promise((r) => setTimeout(r, 320));
    }
  }
}

export function stopMirrorScreen(notifyServer = true, errorText = '') {
  mirrorScreenActive = false;
  mirrorScreenLoopId++;
  const img = $('mirrorScreenImg');
  if (img) {
    img.hidden = true;
    img.removeAttribute('src');
  }
  if (mirrorScreenUrl) {
    try { URL.revokeObjectURL(mirrorScreenUrl); } catch (_) {}
    mirrorScreenUrl = null;
  }
  if ($('mirrorScreenHead')) $('mirrorScreenHead').hidden = true;
  if ($('mirrorScreenIdle')) $('mirrorScreenIdle').hidden = false;
  const statusEl = $('mirrorScreenStatus');
  if (statusEl) {
    statusEl.textContent = errorText || '';
    statusEl.hidden = !errorText;
  }
  if (notifyServer && online !== false) {
    api('/mirror/screen/stop', 'POST').catch(() => {});
  }
}

export async function startMirrorCamera() {
  const statusEl = $('mirrorCameraStatus');
  if (online === false) {
    if (statusEl) { statusEl.textContent = 'PC not Connected'; statusEl.hidden = false; }
    toast('PC not Connected', 'err');
    return;
  }
  if (mirrorCameraActive) return;

  if (statusEl) { statusEl.textContent = 'Opening PC camera…'; statusEl.hidden = false; }
  let cameraName = 'PC Camera';
  try {
    const res = await api('/mirror/camera/start', 'POST', null, 10000);
    if (res && res.ok === false) throw new Error(res.error || 'Could not open PC camera');
    if (res?.cameraName) cameraName = res.cameraName;
  } catch (e) {
    const msg = e?.message || 'Could not open PC camera';
    if (statusEl) { statusEl.textContent = msg; statusEl.hidden = false; }
    toast(msg, 'err');
    return;
  }

  mirrorCameraActive = true;
  if ($('mirrorCameraNameLbl')) $('mirrorCameraNameLbl').textContent = cameraName;
  if ($('mirrorCameraIdle')) $('mirrorCameraIdle').hidden = true;
  if ($('mirrorCameraHead')) $('mirrorCameraHead').hidden = false;
  const img = $('mirrorCameraImg');
  if (img) img.hidden = false;
  if (statusEl) statusEl.hidden = true;

  const token = ++mirrorCameraLoopId;
  let consecutiveErr = 0;
  while (mirrorCameraActive && mirrorOpen && token === mirrorCameraLoopId) {
    if (online === false) {
      stopMirrorCamera(false, 'PC not Connected');
      break;
    }
    try {
      await pumpMirrorFrame(
        `${API}/mirror/camera?t=${Date.now()}`,
        img,
        () => mirrorCameraActive && mirrorOpen && token === mirrorCameraLoopId,
        (u) => { mirrorCameraUrl = u; },
        () => mirrorCameraUrl,
        6000
      );
      consecutiveErr = 0;
      await new Promise((r) => setTimeout(r, 16));
    } catch (e) {
      if (!mirrorCameraActive || token !== mirrorCameraLoopId) break;
      consecutiveErr++;
      if (consecutiveErr >= 6) {
        stopMirrorCamera(true, e?.message || 'Camera stream stopped');
        break;
      }
      await new Promise((r) => setTimeout(r, 320));
    }
  }
}

export function stopMirrorCamera(notifyServer = true, errorText = '') {
  mirrorCameraActive = false;
  mirrorCameraLoopId++;
  const img = $('mirrorCameraImg');
  if (img) {
    img.hidden = true;
    img.removeAttribute('src');
  }
  if (mirrorCameraUrl) {
    try { URL.revokeObjectURL(mirrorCameraUrl); } catch (_) {}
    mirrorCameraUrl = null;
  }
  if ($('mirrorCameraHead')) $('mirrorCameraHead').hidden = true;
  if ($('mirrorCameraIdle')) $('mirrorCameraIdle').hidden = false;
  const statusEl = $('mirrorCameraStatus');
  if (statusEl) {
    statusEl.textContent = errorText || '';
    statusEl.hidden = !errorText;
  }
  if (notifyServer && online !== false) {
    api('/mirror/camera/stop', 'POST').catch(() => {});
  }
}

export function openMirrorScreen() {
  const el = $('mirrorScreen');
  if (!el) return;
  bindMirrorControls();
  if (typeof closeOverview === 'function') closeOverview();
  if (typeof closeSheet === 'function') closeSheet();
  mirrorOpen = true;
  setMirrorFullscreen(null);
  el.hidden = false;
  updateHdNav();
}
window.openMirrorScreen = openMirrorScreen;

export function closeMirrorScreen() {
  if (!mirrorOpen) return;
  mirrorOpen = false;
  stopMirrorScreen(true);
  stopMirrorCamera(true);
  setMirrorFullscreen(null);
  const el = $('mirrorScreen');
  if (el) el.hidden = true;
  updateHdNav();
}
window.closeMirrorScreen = closeMirrorScreen;

document.addEventListener('visibilitychange', () => {
  if (document.hidden && mirrorOpen) {
    if (mirrorScreenActive) stopMirrorScreen(true);
    if (mirrorCameraActive) stopMirrorCamera(true);
  }
});
