'use strict';
// ACC 랩타임 기록기 앱 화면.
// PC 창(WebView2)과 태블릿·휴대폰 브라우저가 같은 화면을 쓴다. 계산은 PC 프로그램(C#)이 하고, 여기서는 받아 그리기만 한다.
// 다른 기기에서는 보기만 된다 (설정 바꾸기·삭제는 PC 창에서만: 서버가 막는다).

// ---------- 기본 ----------
const Q = new URLSearchParams(location.search);
let KEY = Q.get('k') || '';
if (KEY) localStorage.setItem('appKey', KEY);
else if (localStorage.getItem('appKey')) { KEY = localStorage.getItem('appKey'); }
const PC = Q.get('pc') === '1';
const IOS = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
const STANDALONE = navigator.standalone === true || matchMedia('(display-mode: fullscreen), (display-mode: standalone)').matches;

const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const C = {
  bg: '#0F1113', panel: '#16191D', line: '#262A30', inner: '#1B1F24', input: '#333941', ink: '#E8EAED', muted: '#A0A6AE', dim: '#8A9099',
  blue: '#4C9AFF', orange: '#DB7A1F', purple: '#B98CFF', purpleInk: '#D6BEFF', invalid: '#F0A6A6', green: '#3FB97A',
};
const SANS = '"Segoe UI", "Malgun Gothic", -apple-system, "Apple SD Gothic Neo", "Noto Sans KR", Roboto, sans-serif';
const MONO = '"Cascadia Mono", Consolas, ui-monospace, Menlo, "Roboto Mono", monospace';

const pad = (n, w) => String(n).padStart(w, '0');
function lap(ms) {
  if (ms == null) return '—';
  let v = Math.round(ms); const sign = v < 0 ? '−' : ''; v = Math.abs(v);
  const m = Math.floor(v / 60000), s = Math.floor(v % 60000 / 1000), mi = v % 1000;
  return m > 0 ? `${sign}${m}:${pad(s, 2)}.${pad(mi, 3)}` : `${sign}${s}.${pad(mi, 3)}`;
}
const delta = ms => (ms < 0 ? '−' : '+') + (Math.abs(ms) / 1000).toFixed(3);
/** 비교표용: 더 빨랐던 랩이 줄인 시간 (d = A − B, ms). 늘 "−"이고, 색이 누가 빨랐는지: 파랑 = 랩 A, 주황 = 랩 B. */
const faster = d => Math.abs(d) < 1 ? { v: '0.000', cls: 'mono b muted' }
  : { v: `−${(Math.abs(d) / 1000).toFixed(3)}`, cls: 'mono b ' + (d < 0 ? 'blue' : 'orange') };
const sd = v => v == null ? '—' : `±${(v / 1000).toFixed(3)}`;

async function api(path, q = {}) {
  const u = new URLSearchParams({ ...q, k: KEY });
  const r = await fetch(`/api/${path}?${u}`, { cache: 'no-store' });
  if (!r.ok) throw new Error(await r.text());
  return r.json();
}
async function post(path, body) {
  try {
    const r = await fetch(`/api/${path}?k=${encodeURIComponent(KEY)}`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
    const t = await r.text();
    if (!r.ok) { toast(t); return null; }
    const j = JSON.parse(t);
    if (j.message) toast(j.message);
    return j;
  } catch (e) { toast('PC 프로그램에 연결할 수 없습니다.'); return null; }
}
const set = (name, value) => post('set', { name, value });
const act = (action, more = {}) => post('do', { action, ...more });

let toastTimer;
function toast(text) {
  const t = $('#toast'); t.textContent = text; t.hidden = false;
  clearTimeout(toastTimer); toastTimer = setTimeout(() => t.hidden = true, 4000);
}

// 표: cols = [{t: 제목, r: 오른쪽 정렬}], rows = [{cells: [{v, cls}], tag, sel}]
function table(cols, rows, onClick) {
  const h = cols.map(c => `<th class="${c.r ? 'r' : ''}">${esc(c.t)}</th>`).join('');
  const b = rows.map((row, i) => `<tr data-i="${i}" class="${onClick ? 'click' : ''} ${row.sel ? 'sel' : ''}">` +
    row.cells.map((c, k) => `<td class="${cols[k].r ? 'r ' : ''}${c.cls || ''}">${esc(c.v)}</td>`).join('') + '</tr>').join('');
  const wrap = document.createElement('div');
  wrap.className = 'tablewrap';
  wrap.innerHTML = `<table><thead><tr>${h}</tr></thead><tbody>${b}</tbody></table>`;
  if (onClick) wrap.addEventListener('click', e => { const tr = e.target.closest('tr[data-i]'); if (tr) onClick(rows[+tr.dataset.i], tr); });
  return wrap;
}
function putTable(host, cols, rows, onClick) { host.replaceChildren(table(cols, rows, onClick)); }

/** 랩 한 줄: 세션 최고는 보라, 무효는 흐린 취소선. */
function lapCells(l, bestMs, bestSectors) {
  const isBest = l.clean && l.ms === bestMs;
  const ink = !l.valid ? 'dim' : isBest ? 'purple' : '';
  const sec = i => ({ v: lap(l.s[i]), cls: 'mono ' + (l.valid && l.s[i] != null && l.s[i] === bestSectors?.[i] ? 'purple' : l.valid ? '' : 'dim strike') });
  const vs = bestMs != null && l.clean ? (l.ms === bestMs ? '최고' : delta(l.ms - bestMs)) : '—';
  return [
    { v: l.lap, cls: ink },
    { v: lap(l.ms), cls: `mono ${ink} ${l.valid ? '' : 'strike'} ${isBest ? 'b' : ''}` },
    sec(0), sec(1), sec(2),
    { v: vs, cls: 'mono ' + (isBest ? 'purple' : 'muted') },
    { v: l.status, cls: !l.valid ? 'bad' : l.pit ? 'muted' : isBest ? 'purple' : 'muted' },
  ];
}
const LAP_COLS = [{ t: '랩' }, { t: '랩타임', r: 1 }, { t: 'S1', r: 1 }, { t: 'S2', r: 1 }, { t: 'S3', r: 1 }, { t: '최고 대비', r: 1 }, { t: '상태' }];

function fillSelect(sel, items, value) {
  sel.innerHTML = items.map(o => `<option value="${esc(o.value)}">${esc(o.text)}</option>`).join('');
  if (value != null && items.some(o => String(o.value) === String(value))) sel.value = String(value);
}

// ---------- 캔버스 ----------
function prep(cv) {
  const dpr = window.devicePixelRatio || 1, w = cv.clientWidth, h = cv.clientHeight;
  if (cv.width !== Math.round(w * dpr) || cv.height !== Math.round(h * dpr)) { cv.width = Math.round(w * dpr); cv.height = Math.round(h * dpr); }
  const c = cv.getContext('2d');
  c.setTransform(dpr, 0, 0, dpr, 0, 0);
  c.clearRect(0, 0, w, h);
  c.textBaseline = 'top';
  return { c, w, h };
}
const font = (size, bold, mono) => `${bold ? '600 ' : ''}${size}px ${mono ? MONO : SANS}`;
function text(c, s, x, y, size, color, o = {}) {
  c.font = font(size, o.bold, o.mono);
  const w = c.measureText(s).width;
  const ax = o.align === 'right' ? x - w : o.align === 'center' ? x - w / 2 : x;
  if (o.halo) { c.lineWidth = o.halo; c.strokeStyle = C.panel; c.lineJoin = 'round'; c.strokeText(s, ax, y); }
  c.fillStyle = color; c.fillText(s, ax, y);
  return w;
}
function measure(c, s, size, bold, mono) { c.font = font(size, bold, mono); return c.measureText(s).width; }
function roundRect(c, x, y, w, h, r, fill, stroke) {
  c.beginPath(); c.roundRect ? c.roundRect(x, y, w, h, r) : c.rect(x, y, w, h);
  if (fill) { c.fillStyle = fill; c.fill(); }
  if (stroke) { c.strokeStyle = stroke; c.lineWidth = 1; c.stroke(); }
}
function tipBox(c, lines, ax, ay, w, h, pad = 10) {
  const tw = Math.max(...lines.map(l => measure(c, l.s, l.size, l.bold, l.mono))) + pad * 2;
  const th = lines.reduce((a, l) => a + l.size * 1.35 + 2, 0) + 14;
  const x = ax + 14 + tw > w ? ax - 14 - tw : ax + 14;
  const y = Math.max(0, Math.min(ay - th / 2, h - th));
  roundRect(c, x, y, tw, th, 6, C.inner, C.input);
  let cy = y + 8;
  for (const l of lines) { text(c, l.s, x + pad, cy, l.size, l.color, l); cy += l.size * 1.35 + 2; }
}
function watchSize(cv, draw) { new ResizeObserver(() => draw()).observe(cv); }

// ---------- 트랙 도미넌스 지도 ----------
class TrackMap {
  constructor(cv) {
    this.cv = cv; this.d = null; this.pts = []; this.hover = -1; this.zoom = 1; this.off = [0, 0]; this.flash = null; this.onHover = null;
    watchSize(cv, () => this.draw());
    let drag = null, lastTap = 0, moved = false;
    cv.addEventListener('pointerdown', e => {
      const p = this.pos(e); moved = false;
      const b = this.buttonAt(p);
      if (b != null) { this.zoomButton(b); e.preventDefault(); return; }
      if (e.pointerType !== 'mouse') {
        const now = Date.now();
        if (now - lastTap < 320) { this.reset(); lastTap = 0; return; }
        lastTap = now;
      }
      if (this.zoom > 1) { drag = { from: p, off: [...this.off] }; cv.setPointerCapture(e.pointerId); }
      if (e.pointerType !== 'mouse') this.hoverAt(p);
    });
    cv.addEventListener('pointermove', e => {
      const p = this.pos(e);
      if (drag) {
        const dx = p[0] - drag.from[0], dy = p[1] - drag.from[1];
        if (Math.abs(dx) + Math.abs(dy) > 4) moved = true;
        if (moved) { this.off = [drag.off[0] + dx, drag.off[1] + dy]; this.draw(); return; }
      }
      cv.style.cursor = this.buttonAt(p) != null ? 'pointer' : this.zoom > 1 ? 'move' : '';
      this.hoverAt(p);
    });
    const end = () => { drag = null; };
    cv.addEventListener('pointerup', end); cv.addEventListener('pointercancel', end);
    cv.addEventListener('pointerleave', e => { if (e.pointerType === 'mouse') { this.hover = -1; this.draw(); this.onHover?.(-1); } });
    cv.addEventListener('dblclick', () => this.reset());
  }
  pos(e) { const r = this.cv.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; }
  set(d) { this.d = d; this.hover = -1; this.zoom = 1; this.off = [0, 0]; this.flash = null; this.touch(); this.draw(); }
  touch() { this.cv.style.touchAction = this.zoom > 1 ? 'none' : 'pan-y'; }
  reset() { this.zoom = 1; this.off = [0, 0]; this.touch(); this.draw(); }
  showAt(i) { i = i < 0 || i >= this.pts.length ? -1 : i; if (i !== this.hover) { this.hover = i; this.draw(); } }
  get W() { return this.cv.clientWidth; } get H() { return this.cv.clientHeight; }
  btnRect(i) { const B = 30, G = 6; return [this.W - (3 - i) * (B + G) + G - 2, 2, B, B]; }
  buttonAt(p) {
    if (!this.pts.length) return null;
    for (let i = 0; i < 3; i++) { const [x, y, w, h] = this.btnRect(i); if (p[0] >= x && p[0] <= x + w && p[1] >= y && p[1] <= y + h) return i; }
    return null;
  }
  zoomButton(i) { if (i === 2) this.reset(); else this.zoomAround([this.W / 2, this.H / 2], i === 0 ? 1.5 : 1 / 1.5); }
  zoomAround(m, f) {
    const next = Math.min(10, Math.max(1, this.zoom * f));
    if (Math.abs(next - this.zoom) < 1e-9) return;
    this.off = [m[0] - (m[0] - this.off[0]) * (next / this.zoom), m[1] - (m[1] - this.off[1]) * (next / this.zoom)];
    this.zoom = next;
    if (this.zoom <= 1.0001) { this.zoom = 1; this.off = [0, 0]; }
    this.touch(); this.draw();
  }
  flashCorner(n) {
    const c = this.d?.corners.find(x => x.n === n);
    if (!c) return;
    if (this.zoom > 1 && this.pts[c.apex]) {
      const p = this.pts[c.apex];
      if (p[0] < 0 || p[1] < 0 || p[0] > this.W || p[1] > this.H) { this.zoom = 1; this.off = [0, 0]; this.touch(); }
    }
    clearInterval(this.flashTimer);
    this.flash = { c, on: true, ticks: 0 };
    this.flashTimer = setInterval(() => {
      this.flash.ticks++; this.flash.on = !this.flash.on;
      if (this.flash.ticks >= 9) { clearInterval(this.flashTimer); this.flash = null; }   // 다섯 번 깜빡이고 끝
      this.draw();
    }, 280);
    this.draw();
  }
  hasShape() { const a = this.d?.ta; if (!a) return false; return Math.max(...a.x) - Math.min(...a.x) + Math.max(...a.z) - Math.min(...a.z) > 1; }
  headerFonts() { return this.W < 560 ? [20, 11.5, 11] : [30, 13, 12]; }
  header(c) {
    const d = this.d; if (!d) return null;
    const km = d.lengthM / 1000, facts = [];
    if (d.circuit.country) facts.push(d.circuit.country);
    if (km > 0.5) facts.push(`${km.toFixed(2)} km`);
    if (d.corners.length) facts.push(`코너 ${d.corners.length}개`);
    const [fn, fo, ff] = this.headerFonts();
    const lines = { name: d.circuit.name, official: d.circuit.official, facts: facts.join('  ·  ') };
    const w = Math.max(measure(c, lines.name, fn, true), measure(c, lines.official, fo), measure(c, lines.facts, ff));
    const h = fn * 1.3 + 2 + (lines.official ? fo * 1.35 : 0) + 4 + ff * 1.35;
    return { ...lines, w, h, fn, fo, ff };
  }
  layout(c) {
    const a = this.d.ta, W = this.W, H = this.H;
    const minX = Math.min(...a.x), maxX = Math.max(...a.x), minZ = Math.min(...a.z), maxZ = Math.max(...a.z);
    const P = W < 560 ? 14 : 28;
    const w = Math.max(10, W - P * 2), h = Math.max(10, H - P * 2);
    const s = Math.min(w / Math.max(1, maxX - minX), h / Math.max(1, maxZ - minZ));
    // 위에서 내려다본 모양: 게임 좌표의 x와 z를 둘 다 뒤집는다 (게임은 왼손 좌표계)
    const ox = P + (w - (maxX - minX) * s) / 2 + maxX * s, oy = P + (h - (maxZ - minZ) * s) / 2 + maxZ * s;
    this.pts = a.x.map((x, i) => [ox - x * s, oy - a.z[i] * s]);
    this.tf = { ox, oy, s, shift: 0 };
    // 머리글과 겹치면 길을 오른쪽으로 민다 (오른쪽 여백이 허락하는 만큼)
    const hd = this.header(c);
    if (hd) {
      const left = Math.min(...this.pts.map(p => p[0])), right = Math.max(...this.pts.map(p => p[0]));
      if (this.pts.some(p => p[1] < hd.h + 10 && p[0] < hd.w + 24)) {
        const shift = Math.min(hd.w + 24 - left, W - P - right);
        if (shift > 0) { for (const p of this.pts) p[0] += shift; this.tf.shift = shift; }
      }
    }
    if (this.zoom !== 1 || this.off[0] || this.off[1])
      this.pts = this.pts.map(p => [p[0] * this.zoom + this.off[0], p[1] * this.zoom + this.off[1]]);
  }
  place(x, z) { const t = this.tf; return [(t.ox - x * t.s + t.shift) * this.zoom + this.off[0], (t.oy - z * t.s) * this.zoom + this.off[1]]; }
  poly(c, from, to) { c.beginPath(); c.moveTo(...this.pts[from]); for (let i = from + 1; i <= to; i++) c.lineTo(...this.pts[i]); }
  across(i) {
    const n = this.pts.length; i = Math.max(0, Math.min(n - 1, i));
    const a = this.pts[Math.max(0, i - 4)], b = this.pts[Math.min(n - 1, i + 4)];
    let dx = b[0] - a[0], dy = b[1] - a[1]; const L = Math.hypot(dx, dy) || 1;
    if (Math.hypot(dx, dy) < 1e-6) { dx = 1; dy = 0; }
    return { p: this.pts[i], n: [-dy / L, dx / L] };
  }
  bar(c, p, hx, hy, color) {
    c.lineCap = 'round';
    c.strokeStyle = C.panel; c.lineWidth = 7; c.beginPath(); c.moveTo(p[0] - hx, p[1] - hy); c.lineTo(p[0] + hx, p[1] + hy); c.stroke();
    c.strokeStyle = color; c.lineWidth = 3; c.beginPath(); c.moveTo(p[0] - hx, p[1] - hy); c.lineTo(p[0] + hx, p[1] + hy); c.stroke();
  }
  startArrow() {
    const { p, n } = this.across(0);
    const a = [p[0] + n[0] * 28, p[1] + n[1] * 28], b = [p[0] - n[0] * 28, p[1] - n[1] * 28];
    const dist = q => Math.min(...this.pts.map(t => (t[0] - q[0]) ** 2 + (t[1] - q[1]) ** 2));
    return { c: dist(a) >= dist(b) ? a : b, d: [n[1], -n[0]] };
  }
  nearTrack(q, m) { const m2 = m * m; return this.pts.some(t => (t[0] - q[0]) ** 2 + (t[1] - q[1]) ** 2 < m2); }
  priority(k) {
    const s = this.d.ta.speed; let top = 0;
    for (let i = Math.max(0, k.start - 40); i <= k.apex; i++) top = Math.max(top, s[i]);
    return top - s[k.apex] + k.angle * 0.01;
  }
  cornerAt(i) { return this.d.corners.find(k => i >= k.start - 5 && i <= k.end + 5); }
  miniAt(i) { const b = this.d.dom.bounds; for (let k = 0; k < this.d.dom.mini; k++) if (i < b[k + 1]) return k; return this.d.dom.mini - 1; }
  hoverAt(p) {
    if (!this.pts.length) return;
    let best = -1, bd = (this.cv.matches(':hover') ? 20 : 30) ** 2;
    this.pts.forEach((q, i) => { const d = (q[0] - p[0]) ** 2 + (q[1] - p[1]) ** 2; if (d < bd) { bd = d; best = i; } });
    if (best !== this.hover) { this.hover = best; this.draw(); this.onHover?.(best); }
  }
  draw() {
    const { c, w, h } = prep(this.cv);
    if (!this.d || !this.hasShape()) {
      text(c, this.d ? '이 랩에는 위치 좌표가 없어 지도를 그릴 수 없습니다.' : '주행 기록이 있는 랩 두 개를 고르세요.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' });
      this.pts = []; return;
    }
    this.layout(c);
    const d = this.d, n = this.pts.length;
    c.lineJoin = 'round';
    c.strokeStyle = C.line; c.lineWidth = 12; c.lineCap = 'round'; this.poly(c, 0, n - 1); c.stroke();
    c.lineWidth = 6; c.lineCap = 'butt';
    for (let k = 0; k < d.dom.mini; k++) {
      const s = d.dom.bounds[k], e = Math.min(n - 1, d.dom.bounds[k + 1]);
      if (e <= s) continue;
      c.strokeStyle = d.dom.aFaster[k] ? C.blue : C.orange; this.poly(c, s, e); c.stroke();
    }
    // 섹터 경계
    d.sectorIdx.forEach((si, i) => {
      const { p, n: nn } = this.across(si);
      this.bar(c, p, nn[0] * 11, nn[1] * 11, C.muted);
      text(c, `S${i + 2}`, p[0] + nn[0] * 22, p[1] + nn[1] * 22 - 7, 11, C.muted, { align: 'center' });
    });
    this.drawCorners(c);
    const { p: p0, n: n0 } = this.across(0);
    this.bar(c, p0, n0[0] * 13, n0[1] * 13, C.ink);
    this.drawArrow(c);
    this.drawFlash(c);
    this.drawHeader(c);
    // 조작 안내
    const touch = matchMedia('(pointer: coarse)').matches;
    const hint = (this.zoom > 1 ? `×${this.zoom.toFixed(1)}   ·   ` : '') + (touch ? '＋ − 버튼: 확대 · 끌기: 이동 · 두 번 탭: 원래 크기' : '오른쪽 위 ＋ − 버튼: 확대 · 끌기: 이동 · 두 번 클릭: 원래 크기');
    text(c, hint, w - 2, h - 16, 11, C.dim, { align: 'right' });
    // 확대 버튼
    ['+', '−', '↺'].forEach((g, i) => {
      const [x, y, bw, bh] = this.btnRect(i);
      const off = (i === 0 && this.zoom >= 10 - 1e-6) || (i !== 0 && this.zoom <= 1);
      roundRect(c, x, y, bw, bh, 6, C.inner, C.input);
      c.textBaseline = 'middle';
      text(c, g, x + bw / 2, y + bh / 2 + 1, i === 2 ? 15 : 18, off ? C.dim : C.ink, { bold: true, align: 'center' });
      c.textBaseline = 'top';
    });
    if (this.hover >= 0 && this.hover < n) this.drawTip(c, this.hover, w, h);
  }
  drawCorners(c) {
    const placed = [];
    for (const si of this.d.sectorIdx) {
      const { p, n } = this.across(si);
      placed.push([p[0] + n[0] * 11, p[1] + n[1] * 11], [p[0] - n[0] * 11, p[1] - n[1] * 11], [p[0] + n[0] * 22, p[1] + n[1] * 22]);
    }
    const { p: s0, n: n0 } = this.across(0);
    placed.push([s0[0] + n0[0] * 13, s0[1] + n0[1] * 13], [s0[0] - n0[0] * 13, s0[1] - n0[1] * 13], this.startArrow().c);
    const last = this.pts.length - 1;
    // 머리글(서킷 이름)과 확대 버튼 자리에도 번호를 두지 않는다
    const hd = this.header(c), [bx] = this.btnRect(0);
    const blocked = q => (hd && q[0] < hd.w + 12 && q[1] < hd.h + 10) || (q[0] > bx - 12 && q[1] < 44);
    // 중요한 코너(속도가 많이 떨어지는 곳)부터 자리를 잡고, 자리가 없으면 그 번호는 숨긴다 (확대하면 나타난다)
    for (const k of [...this.d.corners].sort((a, b) => this.priority(b) - this.priority(a))) {
      const apex = this.pts[k.apex], before = this.pts[Math.max(0, k.apex - 10)], after = this.pts[Math.min(last, k.apex + 10)];
      let ox = apex[0] - (before[0] + after[0]) / 2, oy = apex[1] - (before[1] + after[1]) / 2;
      if (Math.hypot(ox, oy) < 0.5) { ox = -(after[1] - before[1]); oy = after[0] - before[0]; }
      const L = Math.hypot(ox, oy); if (L < 1e-6) continue;
      ox /= L; oy /= L;
      let at = null;
      outer: for (const dist of [18, 26, 34, 44])
        for (const deg of [0, 30, -30, 60, -60, 90, -90, 120, -120, 150, -150, 180]) {
          const r = deg * Math.PI / 180;
          const dx = ox * Math.cos(r) - oy * Math.sin(r), dy = ox * Math.sin(r) + oy * Math.cos(r);
          const cand = [apex[0] + dx * dist, apex[1] + dy * dist];
          if (placed.some(p => Math.hypot(p[0] - cand[0], p[1] - cand[1]) < 21)) continue;
          if (this.nearTrack(cand, 14) || blocked(cand)) continue;
          at = cand; break outer;
        }
      if (!at) continue;
      placed.push(at);
      const vx = at[0] - apex[0], vy = at[1] - apex[1], vl = Math.hypot(vx, vy);
      if (vl > 26) {
        c.strokeStyle = C.dim; c.lineWidth = 1; c.beginPath();
        c.moveTo(apex[0] + vx / vl * 6, apex[1] + vy / vl * 6); c.lineTo(at[0] - vx / vl * 9, at[1] - vy / vl * 9); c.stroke();
      }
      c.textBaseline = 'middle';
      text(c, String(k.n), at[0], at[1] + 1, 12.5, C.ink, { bold: true, align: 'center', halo: 3.5 });
      c.textBaseline = 'top';
    }
  }
  drawArrow(c) {
    const { c: ctr, d } = this.startArrow(), side = [-d[1], d[0]];
    const tail = [ctr[0] - d[0] * 13, ctr[1] - d[1] * 13], tip = [ctr[0] + d[0] * 13, ctr[1] + d[1] * 13], base = [tip[0] - d[0] * 9, tip[1] - d[1] * 9];
    const head = () => { c.beginPath(); c.moveTo(...tip); c.lineTo(base[0] + side[0] * 6.5, base[1] + side[1] * 6.5); c.lineTo(base[0] - side[0] * 6.5, base[1] - side[1] * 6.5); c.closePath(); };
    c.lineCap = 'round'; c.lineJoin = 'round';
    c.strokeStyle = C.panel; c.lineWidth = 5;
    c.beginPath(); c.moveTo(...tail); c.lineTo(...base); c.stroke(); head(); c.stroke();
    c.strokeStyle = C.ink; c.lineWidth = 2.5; c.beginPath(); c.moveTo(...tail); c.lineTo(base[0] + d[0], base[1] + d[1]); c.stroke();
    head(); c.fillStyle = C.ink; c.fill();
  }
  drawFlash(c) {
    const f = this.flash; if (!f || !f.on) return;
    const k = f.c, n = this.pts.length;
    const s = Math.max(0, Math.min(n - 1, k.start - 6)), e = Math.max(0, Math.min(n - 1, k.end + 6));
    if (e > s) { c.strokeStyle = C.ink; c.lineWidth = 14; c.lineCap = 'round'; c.lineJoin = 'round'; this.poly(c, s, e); c.stroke(); }
    const a = this.pts[k.apex];
    c.strokeStyle = C.ink; c.lineWidth = 3; c.beginPath(); c.arc(a[0], a[1], 26, 0, Math.PI * 2); c.stroke();
    const label = `${k.n}번 코너`, tw = measure(c, label, 14, true), th = 19;
    let bx = a[0] - tw / 2 - 8, by = a[1] - 26 - th - 12;
    if (by < 0) by = a[1] + 32;
    roundRect(c, bx, by, tw + 16, th + 6, 4, C.ink);
    text(c, label, bx + 8, by + 4, 14, C.panel, { bold: true });
  }
  drawHeader(c) {
    const hd = this.header(c); if (!hd) return;
    text(c, hd.name, 0, 0, hd.fn, C.ink, { bold: true, halo: 4 });
    let y = hd.fn * 1.3 + 2;
    if (hd.official) { text(c, hd.official, 1, y, hd.fo, C.muted, { halo: 4 }); y += hd.fo * 1.35; }
    y += 4;
    text(c, hd.facts, 1, y, hd.ff, C.dim, { halo: 4 });
  }
  drawTip(c, i, w, h) {
    const p = this.pts[i], d = this.d, k = this.miniAt(i), dd = d.dom.delta[k];
    c.fillStyle = C.ink; c.strokeStyle = C.panel; c.lineWidth = 2; c.beginPath(); c.arc(p[0], p[1], 5, 0, Math.PI * 2); c.fill(); c.stroke();
    const corner = this.cornerAt(i);
    tipBox(c, [
      { s: corner ? `${corner.n}번 코너 · 구간 ${k + 1} / ${d.dom.mini}` : `구간 ${k + 1} / ${d.dom.mini} · 진행 ${Math.round(i * 100 / this.pts.length)}%`, size: 12, color: C.muted },
      { s: `랩 A  ${String(Math.round(d.ta.speed[i])).padStart(5)} km/h`, size: 13, color: C.blue, mono: true },
      { s: `랩 B  ${String(Math.round(d.tb.speed[i])).padStart(5)} km/h`, size: 13, color: C.orange, mono: true },
      { s: Math.abs(dd) < 0.5 ? '이 구간 차이 없음' : `이 구간 ${dd < 0 ? '랩 A' : '랩 B'}가 ${(Math.abs(dd) / 1000).toFixed(3)}초 빠름`, size: 12, color: C.ink },
    ], p[0], p[1], w, h);
  }
}

// ---------- 주행 데이터 그래프 ----------
// 한 바퀴 전체, 또는 정해진 구간(섹터 하나, 코너 하나)만 그래프 너비 가득 보여 준다.
// 구간을 보면 세로 눈금도 그 구간에 맞추고, 시간 차이는 구간 시작을 0으로 다시 잰다 (그 구간에서 얻고 잃은 시간).
const LANES = [['속도 km/h', 170], ['시간 차이 (A − B)', 96], ['스로틀 %', 62], ['브레이크 %', 62]];
/** 보기 좋은 눈금: [최소, 최대, 간격] */
function niceScale(min, max, want) {
  const raw = Math.max(1e-9, (max - min) / want), p = 10 ** Math.floor(Math.log10(raw));
  const step = [1, 2, 2.5, 5, 10].map(m => m * p).find(s => s >= raw) || 10 * p;
  return [Math.floor(min / step) * step, Math.ceil(max / step) * step, step];
}
class TelemetryChart {
  constructor(cv) {
    this.cv = cv; this.d = null; this.hover = -1; this.onHover = null; this.diff = [];
    this.r0 = 0; this.r1 = 0; this.focus = null;
    const P = this.P;
    cv.style.height = (P.t + LANES.reduce((a, l) => a + l[1], 0) + P.gap * (LANES.length - 1) + P.b) + 'px';
    watchSize(cv, () => this.draw());
    const move = e => { const r = cv.getBoundingClientRect(); this.hoverX(e.clientX - r.left); };
    cv.addEventListener('pointermove', move);
    cv.addEventListener('pointerdown', move);
    cv.addEventListener('pointerleave', e => { if (e.pointerType === 'mouse') { this.hover = -1; this.draw(); this.onHover?.(-1); } });
  }
  get P() { return { l: 56, r: 16, t: 38, b: 26, gap: 26 }; }
  get n() { return this.d ? this.d.ta.time.length : 0; }
  set(d) {
    this.d = d; this.hover = -1;
    this.diff = d ? d.ta.time.map((t, i) => t - d.tb.time[i]) : [];
    this.r0 = 0; this.r1 = Math.max(0, this.n - 1); this.focus = null;
    this.draw();
  }
  /** 보여 줄 구간(점 번호). focus = 옅게 칠할 코너 구간 [시작, 끝] */
  setRange(a, b, focus = null) {
    const last = Math.max(0, this.n - 1);
    a = Math.max(0, Math.min(last, Math.round(a))); b = Math.max(0, Math.min(last, Math.round(b)));
    if (b - a < 4) { const m = (a + b) / 2; a = Math.max(0, Math.floor(m - 2)); b = Math.min(last, a + 4); }
    this.r0 = a; this.r1 = b; this.focus = focus; this.hover = -1; this.draw();
  }
  get full() { return this.r0 === 0 && this.r1 >= this.n - 1; }
  showAt(i) {
    if (!this.d) return;
    i = i < this.r0 || i > this.r1 ? -1 : i;
    if (i !== this.hover) { this.hover = i; this.draw(); }
  }
  X(i) { return this.plot.l + this.plot.w * (i - this.r0) / Math.max(1, this.r1 - this.r0); }
  lane(k) { let top = this.plot.t; for (let i = 0; i < k; i++) top += LANES[i][1] + this.P.gap; return { l: this.plot.l, t: top, w: this.plot.w, h: LANES[k][1], b: top + LANES[k][1], r: this.plot.l + this.plot.w }; }
  hoverX(x) {
    if (!this.d || !this.plot) return;
    const i = x < this.plot.l - 4 || x > this.plot.l + this.plot.w + 4 ? -1
      : Math.round(this.r0 + Math.min(1, Math.max(0, (x - this.plot.l) / this.plot.w)) * (this.r1 - this.r0));
    if (i !== this.hover) { this.hover = i; this.draw(); this.onHover?.(i); }
  }
  /** 시간 차이: 전체면 출발선부터, 구간이면 구간 시작부터 */
  dd(i) { return this.diff[i] - (this.full ? 0 : this.diff[this.r0]); }
  draw() {
    const { c, w, h } = prep(this.cv), P = this.P;
    const narrow = w < 560;
    this.plot = { l: narrow ? 44 : P.l, t: P.t, w: Math.max(10, w - (narrow ? 44 : P.l) - (narrow ? 8 : P.r)), h: Math.max(10, h - P.t - P.b) };
    if (!this.d) { text(c, '주행 기록이 있는 랩 두 개를 고르세요.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' }); return; }
    const a = this.d.ta, b = this.d.tb, r0 = this.r0, r1 = this.r1;
    const lastL = this.lane(LANES.length - 1);
    const tick = (L, frac, label, color) => {
      const y = Math.round(L.b - L.h * frac) + 0.5;
      c.strokeStyle = color || C.line; c.lineWidth = 1; c.beginPath(); c.moveTo(L.l, y); c.lineTo(L.r, y); c.stroke();
      text(c, label, L.l - 8, y - 7, 11, C.dim, { mono: true, align: 'right' });
    };
    const series = (L, v, min, max, color) => {
      c.strokeStyle = color; c.lineWidth = this.full ? 1.6 : 2; c.lineJoin = 'round'; c.beginPath();
      for (let i = r0; i <= r1; i++) { const p = [this.X(i), L.b - L.h * Math.min(1, Math.max(0, (v[i] - min) / (max - min)))]; i === r0 ? c.moveTo(...p) : c.lineTo(...p); }
      c.stroke();
    };
    // 코너 구간 옅게 (코너 하나를 볼 때)
    if (this.focus) {
      const xs = Math.max(this.plot.l, this.X(this.focus[0])), xe = Math.min(this.plot.l + this.plot.w, this.X(this.focus[1]));
      if (xe > xs) { c.fillStyle = '#FFFFFF0A'; c.fillRect(xs, this.plot.t, xe - xs, lastL.b - this.plot.t); }
    }
    // 1. 속도
    const sp = this.lane(0), sa = a.speed.slice(r0, r1 + 1), sb = b.speed.slice(r0, r1 + 1);
    let [sMin, sMax, step] = this.full ? [Math.floor(Math.min(...sa, ...sb) / 50) * 50, Math.ceil(Math.max(...sa, ...sb) / 50) * 50, 0]
      : niceScale(Math.min(...sa, ...sb), Math.max(...sa, ...sb), 4);
    if (this.full) { if (sMax - sMin < 50) sMax = sMin + 50; step = sMax - sMin > 200 ? 100 : 50; }
    else if (sMax - sMin < step) sMax = sMin + step;
    for (let v = sMin; v <= sMax + step / 2; v += step) tick(sp, (v - sMin) / (sMax - sMin), String(Math.round(v)));
    series(sp, a.speed, sMin, sMax, C.blue); series(sp, b.speed, sMin, sMax, C.orange);
    // 2. 시간 차이: 0 아래 = 랩 A가 앞섬(파랑)
    const df = this.lane(1);
    const d = []; for (let i = r0; i <= r1; i++) d.push(this.dd(i));
    const unit = this.full ? 100 : 20;
    const dMax = Math.max(unit, Math.ceil(Math.max(...d.map(Math.abs)) / unit) * unit);
    const dl = v => (v / 1000).toFixed(dMax < 1000 ? 2 : 1);
    tick(df, 0, `−${dl(dMax)}`); tick(df, 0.5, '0', C.muted); tick(df, 1, `+${dl(dMax)}`);
    const Y = v => df.t + df.h * (0.5 - Math.max(-1, Math.min(1, v / dMax)) / 2), zero = df.t + df.h / 2;
    for (let s = 0; s < d.length;) {
      const ahead = d[s] <= 0; let j = s;
      while (j + 1 < d.length && (d[j + 1] <= 0) === ahead) j++;
      const end = Math.min(d.length - 1, j + 1), col = ahead ? C.blue : C.orange;
      c.beginPath(); c.moveTo(this.X(r0 + s), zero);
      for (let k = s; k <= end; k++) c.lineTo(this.X(r0 + k), Y(d[k]));
      c.lineTo(this.X(r0 + end), zero); c.closePath(); c.fillStyle = col + '33'; c.fill();
      c.beginPath(); c.moveTo(this.X(r0 + s), Y(d[s]));
      for (let k = s + 1; k <= end; k++) c.lineTo(this.X(r0 + k), Y(d[k]));
      c.strokeStyle = col; c.lineWidth = this.full ? 1.6 : 2; c.stroke();
      s = j + 1;
    }
    // 3·4. 스로틀·브레이크
    for (const k of [2, 3]) {
      const L = this.lane(k);
      tick(L, 0, '0'); tick(L, 1, '100');
      series(L, k === 2 ? a.gas : a.brake, 0, 1, C.blue); series(L, k === 2 ? b.gas : b.brake, 0, 1, C.orange);
    }
    LANES.forEach(([title], k) => {
      if (k === 1 && !this.full) title = '시간 차이 (이 구간 시작부터)';
      const L = this.lane(k), tw = measure(c, title, 11);
      c.fillStyle = C.panel; c.fillRect(L.l + 4, L.t + 2, tw + 8, 15);
      text(c, title, L.l + 8, L.t + 3, 11, C.muted);
    });
    text(c, '아래 = 랩 A가 앞섬', df.r - 4, df.b - 16, 11, C.dim, { align: 'right' });
    // 섹터 경계 점선, 코너 번호 (위 두 줄)
    const inside = x => x >= this.plot.l - 1 && x <= this.plot.l + this.plot.w + 1;
    c.setLineDash([3, 3]);
    this.d.sectorIdx.forEach((si, i) => {
      const x = Math.round(this.X(si)) + 0.5;
      if (!inside(x) || (!this.full && (x < this.plot.l + 3 || x > this.plot.l + this.plot.w - 3))) return;   // 구간 양 끝의 경계는 그리지 않는다
      c.strokeStyle = C.dim; c.lineWidth = 1; c.beginPath(); c.moveTo(x, this.plot.t - 2); c.lineTo(x, lastL.b); c.stroke();
      const t = `S${i + 2}`, tw = measure(c, t, 11);
      c.fillStyle = C.panel; c.fillRect(x + 2, sp.t + 1, tw + 4, 15);
      text(c, t, x + 4, sp.t + 2, 11, C.muted);
    });
    c.setLineDash([]);
    const rowRight = [-Infinity, -Infinity];
    for (const k of this.d.corners) {
      const x = this.X(k.apex); if (!inside(x)) continue;
      const t = String(k.n), tw = measure(c, t, 11.5, true);
      const row = x - tw / 2 >= rowRight[0] + 4 ? 0 : x - tw / 2 >= rowRight[1] + 4 ? 1 : -1;
      if (row < 0) continue;
      const y = row === 0 ? this.plot.t - 34 : this.plot.t - 19;
      text(c, t, x - tw / 2, y, 11.5, C.ink, { bold: true });
      rowRight[row] = x + tw / 2;
      c.strokeStyle = C.line; c.lineWidth = 1; c.beginPath(); c.moveTo(x, y + 15); c.lineTo(x, sp.t); c.stroke();
    }
    // 거리 눈금
    const len = this.d.lengthM, n = this.n;
    if (len > 100) {
      const m0 = len * r0 / (n - 1), m1 = len * r1 / (n - 1);
      const st = this.full ? (len > 4000 || narrow ? 1000 : 500) : niceScale(m0, m1, narrow ? 3 : 6)[2];
      let lastR = -Infinity;
      for (let m = Math.ceil(m0 / st) * st; m <= m1 + 1e-6; m += st) {
        const x = this.plot.l + this.plot.w * (m - m0) / Math.max(1e-6, m1 - m0);
        const t = m === 0 ? '0' : this.full || m >= 1000 ? `${+(m / 1000).toFixed(st < 100 ? 2 : 1)} km` : `${Math.round(m)} m`, tw = measure(c, t, 11);
        const tx = Math.max(this.plot.l, Math.min(x - tw / 2, this.plot.l + this.plot.w - tw));
        if (tx < lastR + 8) continue;
        text(c, t, tx, lastL.b + 6, 11, C.dim); lastR = tx + tw;
      }
    }
    if (this.hover >= 0) this.drawHover(c, this.hover);
  }
  drawHover(c, i) {
    const a = this.d.ta, b = this.d.tb, n = this.n, x = Math.round(this.X(i)) + 0.5;
    const lastL = this.lane(LANES.length - 1);
    c.strokeStyle = C.muted; c.lineWidth = 1; c.beginPath(); c.moveTo(x, this.plot.t); c.lineTo(x, lastL.b); c.stroke();
    const corner = this.d.corners.find(k => i >= k.start - 5 && i <= k.end + 5);
    const where = (this.d.lengthM > 0 ? `${Math.round(this.d.lengthM * i / (n - 1))} m` : `${Math.round(i * 100 / n)}%`) + (corner ? ` · ${corner.n}번 코너` : '');
    const dd = this.dd(i), since = this.full ? '여기까지' : '구간 시작부터';
    const foot = Math.abs(dd) < 1 ? `${since} 차이 없음` : `${since} ${dd < 0 ? '랩 A' : '랩 B'}가 ${(Math.abs(dd) / 1000).toFixed(3)}초 앞섬`;
    const right = [0, 92, 150, 216], rowH = 19;
    const rows = [
      [['', C.muted, 11], ['속도', C.muted, 11], ['스로틀', C.muted, 11], ['브레이크', C.muted, 11]],
      [['랩 A', C.blue, 12.5], [String(Math.round(a.speed[i])), C.blue, 12.5, 1], [`${Math.round(a.gas[i] * 100)}%`, C.blue, 12.5, 1], [`${Math.round(a.brake[i] * 100)}%`, C.blue, 12.5, 1]],
      [['랩 B', C.orange, 12.5], [String(Math.round(b.speed[i])), C.orange, 12.5, 1], [`${Math.round(b.gas[i] * 100)}%`, C.orange, 12.5, 1], [`${Math.round(b.brake[i] * 100)}%`, C.orange, 12.5, 1]],
    ];
    const tw = Math.max(right[3], measure(c, where, 12), measure(c, foot, 12)) + 22, th = 8 + 16 + 6 + rowH * 3 + 4 + 16 + 8;
    const pr = this.plot.l + this.plot.w;
    const bx = x + 12 + tw > pr ? x - 12 - tw : x + 12, by = this.plot.t + 6;
    roundRect(c, bx, by, tw, th, 6, C.inner, C.input);
    let cy = by + 8;
    text(c, where, bx + 11, cy, 12, C.muted); cy += 22;
    for (const row of rows) {
      row.forEach(([s, col, size, mono], k) => {
        if (k === 0) text(c, s, bx + 11, cy + 2, size, col);
        else text(c, s, bx + 11 + right[k], cy + 2, size, col, { mono: !!mono, align: 'right' });
      });
      cy += rowH;
    }
    text(c, foot, bx + 11, cy + 4, 12, C.ink);
  }
}

// ---------- 랩타임 추이 ----------
class TrendChart {
  constructor(cv) {
    this.cv = cv; this.laps = []; this.hover = -1;
    watchSize(cv, () => this.draw());
    const move = e => { const r = cv.getBoundingClientRect(); this.hoverAt(e.clientX - r.left, e.clientY - r.top, e.pointerType !== 'mouse'); };
    cv.addEventListener('pointermove', move); cv.addEventListener('pointerdown', move);
    cv.addEventListener('pointerleave', e => { if (e.pointerType === 'mouse') { this.hover = -1; this.draw(); } });
  }
  set(laps) {
    this.laps = laps; this.hover = -1;
    // 세로 범위: 정상 랩 기준 (피트 랩처럼 훨씬 느린 랩은 가장자리에 붙인다)
    let basis = laps.filter(l => l.clean).map(l => l.ms);
    if (!basis.length) basis = laps.map(l => l.ms);
    if (basis.length) {
      basis.sort((x, y) => x - y);
      const lo = basis[0], hi = basis[Math.floor((basis.length - 1) * 0.95)], p = Math.max(300, (hi - lo) * 0.12);
      this.step = [100, 200, 250, 500, 1000, 2000, 5000, 10000, 30000, 60000].find(s => (hi - lo + p * 2) / s <= 5) || 60000;
      this.yMin = Math.floor((lo - p) / this.step) * this.step; this.yMax = Math.ceil((hi + p) / this.step) * this.step;
    }
    this.draw();
  }
  X(i) { const n = this.laps.length; return n <= 1 ? this.plot.l + this.plot.w / 2 : this.plot.l + this.plot.w * i / (n - 1); }
  Y(ms) { return this.plot.t + this.plot.h * Math.min(1, Math.max(0, (ms - this.yMin) / (this.yMax - this.yMin))); }
  hoverAt(x, y, touch) {
    if (!this.plot) return;
    let best = -1, bd = touch ? 24 : 14;
    this.laps.forEach((l, i) => { const d = Math.abs(this.X(i) - x) + Math.abs(this.Y(l.ms) - y) * 0.25; if (d < bd) { bd = d; best = i; } });
    if (best !== this.hover) { this.hover = best; this.draw(); }
  }
  draw() {
    const { c, w, h } = prep(this.cv);
    this.plot = { l: 64, t: 34, w: Math.max(10, w - 64 - 16), h: Math.max(10, h - 34 - 28) };
    const P = this.plot, L = this.laps;
    if (!L.length) { text(c, '아직 기록된 랩이 없습니다.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' }); return; }
    for (let ms = this.yMin; ms <= this.yMax + 1; ms += this.step) {
      const y = Math.round(this.Y(ms)) + 0.5;
      c.strokeStyle = C.line; c.lineWidth = 1; c.beginPath(); c.moveTo(P.l, y); c.lineTo(P.l + P.w, y); c.stroke();
      text(c, lap(ms), P.l - 8, y - 7, 11, C.dim, { mono: true, align: 'right' });
    }
    text(c, '↑ 위로 갈수록 빠름', P.l, P.t + P.h + 8, 11, C.dim);
    // 세션 경계
    let lastRight = -Infinity;
    c.setLineDash([3, 3]);
    L.forEach((l, i) => {
      if (i > 0 && l.sessionId === L[i - 1].sessionId) return;
      const x = i === 0 ? P.l : (this.X(i - 1) + this.X(i)) / 2;
      if (i > 0) { c.strokeStyle = C.line; c.beginPath(); c.moveTo(x, P.t - 6); c.lineTo(x, P.t + P.h); c.stroke(); }
      const lbl = `${l.at.slice(5, 10)} ${l.session}`, tw = measure(c, lbl, 11);
      if (x + 4 > lastRight && x + 4 + tw < w) { text(c, lbl, x + 4, P.t - 22, 11, C.muted); lastRight = x + 4 + tw + 8; }
    });
    c.setLineDash([]);
    const clean = L.filter(l => l.clean);
    if (clean.length) {
      const pb = Math.min(...clean.map(l => l.ms)), y = this.Y(pb);
      c.setLineDash([4, 3]); c.strokeStyle = C.purple; c.lineWidth = 1.5; c.beginPath(); c.moveTo(P.l, y); c.lineTo(P.l + P.w, y); c.stroke(); c.setLineDash([]);
      text(c, `개인 최고 ${lap(pb)}`, P.l + P.w, y - 16, 11, C.purpleInk, { align: 'right' });
    }
    c.strokeStyle = 'rgba(76,154,255,.44)'; c.lineWidth = 1.5; c.beginPath();
    let started = false;
    L.forEach((l, i) => { if (!l.clean) return; const p = [this.X(i), this.Y(l.ms)]; started ? c.lineTo(...p) : c.moveTo(...p); started = true; });
    c.stroke();
    L.forEach((l, i) => {
      const r = i === this.hover ? 6 : 4.5;
      c.beginPath(); c.arc(this.X(i), this.Y(l.ms), l.clean ? r : r - 0.5, 0, Math.PI * 2);
      if (l.clean) { c.fillStyle = C.blue; c.fill(); c.strokeStyle = C.panel; c.lineWidth = 2; c.stroke(); }
      else { c.fillStyle = C.panel; c.fill(); c.strokeStyle = C.dim; c.lineWidth = 1.5; c.stroke(); }
    });
    if (this.hover >= 0) {
      const l = L[this.hover], lines = [
        { s: lap(l.ms), size: 14, color: l.valid ? C.ink : C.invalid, mono: true },
        { s: `${l.at} · 랩 ${l.lap}`, size: 12, color: C.muted },
        { s: `${l.session} · ${l.status}`, size: 12, color: C.muted },
      ];
      if (l.s[0] != null) lines.push({ s: `${lap(l.s[0])}  ${lap(l.s[1])}  ${lap(l.s[2])}`, size: 11, color: C.muted, mono: true });
      tipBox(c, lines, this.X(this.hover), this.Y(l.ms), w, h);
    }
  }
}

// ---------- 화면 틀 ----------
const main = $('#main');
const tabs = {};
let current = null;
let live = { state: 'wait' };
let settings = null;

function show(name) {
  for (const b of $$('#tabs button')) b.classList.toggle('on', b.dataset.tab === name);
  $('#gearBtn').classList.toggle('on', name === 'settings');
  for (const t of Object.values(tabs)) t.el.hidden = true;
  const t = tabs[name];
  t.el.hidden = false;
  current = name;
  localStorage.setItem('appTab', name);
  main.scrollTop = 0;
  if (!t.loaded || t.stale) { t.loaded = true; t.stale = false; t.load(); }
  t.shown?.();
}
function page(name, html, narrow) {
  const el = document.createElement('div');
  el.className = 'page' + (narrow ? ' narrow' : '');
  el.hidden = true; el.innerHTML = html;
  main.append(el);
  return el;
}
function markStale() {
  for (const [n, t] of Object.entries(tabs)) { if (n === current) t.load(); else t.stale = true; }
}

// ---------- 주행 ----------
tabs.drive = (() => {
  const el = page('drive', `
    <div class="row cols4">
      <div class="card"><div class="label">서킷</div><div class="info-v" id="dTrack">—</div></div>
      <div class="card"><div class="label">차량</div><div class="info-v" id="dCar">—</div></div>
      <div class="card"><div class="label">세션</div><div class="info-v" id="dSession">—</div></div>
      <div class="card"><div class="label">타이어</div><div class="info-v" id="dTyre">—</div></div>
    </div>
    <div class="row mid gap">
      <div class="panel">
        <div class="head"><h2 id="dLapTitle">현재 랩</h2><span class="chip" id="dValid" hidden>유효 랩</span></div>
        <div class="time" id="dTime">—</div>
        <div><span class="delta" id="dDelta"></span> <span class="label" id="dDeltaLabel" hidden>개인 최고 대비 (예상)</span></div>
        <div class="note" id="dHint" style="font-size:13px"></div>
        <div class="row cols3" style="margin-top:18px" id="dSectors"></div>
      </div>
      <div class="panel">
        <h2>기록</h2>
        <div class="label" style="margin-top:16px">이번 세션 최고</div><div class="big-v purple" id="dSessBest">—</div><div class="sub" id="dSessBestSub"></div>
        <div class="label" style="margin-top:14px">개인 최고</div><div class="big-v" id="dPb">—</div><div class="sub" id="dPbSub"></div>
        <div class="label" style="margin-top:14px">이번 세션 이론 최고</div><div class="big-v" id="dIdeal">—</div><div class="sub" id="dIdealSub"></div>
      </div>
    </div>
    <div class="panel gap"><h2 id="dLapsTitle">이번 세션 랩</h2><div id="dLaps"></div><div class="empty" id="dLapsEmpty">이번 세션에서 완주한 랩이 아직 없습니다.</div></div>
    <div class="panel gap" id="dFb" hidden>
      <div class="head"><h2 id="dFbTitle">방금 랩</h2><span class="fb-sum" id="dFbSum"></span></div>
      <div id="dFbList"></div>
    </div>`);
  const box = $('#dSectors', el);
  box.innerHTML = [1, 2, 3].map(i => `<div class="inner sector"><div class="label">S${i}</div><div class="t">—</div><div class="s"></div><div class="prog"><i></i></div></div>`).join('');
  const sectors = $$('.sector', box);
  let data = null, ctx = null;   // ctx = 지금 보여 주는 서킷·차량·세션

  async function load() {
    const q = ctx ? { track: ctx.track, car: ctx.car, session: ctx.sessionId ?? '' } : {};
    try { data = await api('drive', q); } catch { return; }
    if (!ctx && data.track) ctx = { track: data.track, car: data.car, sessionId: data.sessionId, last: true };
    $('#dSessBest', el).textContent = lap(data.best);
    $('#dSessBestSub', el).textContent = data.best != null ? `랩 ${data.bestLap}` : '';
    $('#dPb', el).textContent = lap(data.pb?.ms);
    $('#dPbSub', el).textContent = data.pb?.at || '';
    $('#dIdeal', el).textContent = lap(data.ideal);
    $('#dIdealSub', el).textContent = data.ideal == null ? '' : data.idealMini ? '미니 섹터 25개 최고의 합' : '섹터별 최고의 합';
    $('#dLapsTitle', el).textContent = data.lastSession && ctx?.last ? `지난 세션 랩 · ${data.lastSession}` : '이번 세션 랩';
    putTable($('#dLaps', el), LAP_COLS, data.laps.map(l => ({ cells: lapCells(l, data.best, data.bestSectors) })));
    $('#dLaps', el).hidden = !data.laps.length;
    $('#dLapsEmpty', el).hidden = !!data.laps.length;
    feedback(data.feedback);
    tick();
  }

  // 방금 끝난 랩: 개인 최고와 비교해 어느 코너에서 왜 잃었는지 (새 개인 최고면 어디서 줄였는지)
  function feedback(f) {
    const box = $('#dFb', el);
    box.hidden = !f;
    if (!f) return;
    $('#dFbTitle', el).textContent = `방금 랩 · 랩 ${f.lap}  ${lap(f.ms)}${f.valid ? '' : '  (무효)'}`;
    const sum = $('#dFbSum', el);
    sum.innerHTML = f.newPb
      ? `<span class="purple b">새 개인 최고</span> <span class="muted">이전 개인 최고 대비</span> <span class="mono b green">${delta(f.diff)}</span>`
      : `<span class="muted">${f.vs} ${lap(f.refMs)} 대비</span> <span class="mono b ${f.diff <= 0 ? 'green' : 'bad'}">${delta(f.diff)}</span>`;
    const list = $('#dFbList', el);
    if (!f.items.length) { list.innerHTML = `<div class="empty">${f.newPb ? '' : '코너에서 크게 잃은 곳이 없습니다. 직선이나 여러 곳에서 조금씩 차이가 났습니다.'}</div>`; return; }
    list.innerHTML = f.items.map(i => `
      <div class="fb-item">
        <div class="fb-c">${i.n}번 코너 <span class="muted">· ${i.left ? '좌' : '우'}</span></div>
        <div class="fb-t mono b ${f.newPb ? 'green' : 'bad'}">${f.newPb ? '−' : '+'}${(i.ms / 1000).toFixed(3)}</div>
        <div class="fb-r">${i.reasons.length ? esc(i.reasons.join(' · ')) : '<span class="dim">뚜렷한 원인 없음 (라인 차이일 수 있음)</span>'}</div>
      </div>`).join('') + `<div class="note">${f.newPb ? '이전 개인 최고보다 많이 줄인 코너입니다. 원인은 이전 최고 랩 쪽에서 본 것입니다.' : '개인 최고 랩보다 많이 잃은 코너와 그 까닭입니다. 자세한 건 비교 탭에서 볼 수 있습니다.'}</div>`;
  }

  function tick() {
    const s = live, driving = s.state === 'live' || s.state === 'pause';
    if (driving && s.track) {
      if (!ctx || ctx.last || ctx.track !== s.track || ctx.car !== s.car || (s.sessionId != null && ctx.sessionId !== s.sessionId)) {
        ctx = { track: s.track, car: s.car, sessionId: s.sessionId };
        load();
      }
    }
    $('#dTrack', el).textContent = driving ? s.trackName : data?.trackName || '—';
    $('#dCar', el).textContent = driving ? s.car : data?.car || '—';
    $('#dSession', el).textContent = driving ? s.session : '—';
    $('#dTyre', el).textContent = driving ? s.tyre : '—';
    $('#dLapTitle', el).textContent = driving ? `현재 랩 · 랩 ${s.lap}` : '현재 랩';
    const chip = $('#dValid', el);
    chip.hidden = !driving; chip.textContent = s.valid ? '유효 랩' : '무효 랩'; chip.classList.toggle('bad', !s.valid);
    const time = $('#dTime', el);
    time.textContent = driving ? lap(s.cur) : '—';
    time.style.color = driving && !s.valid ? C.invalid : '';
    $('#dHint', el).textContent = ({
      wait: 'ACC를 켜고 주행을 시작하면 자동으로 기록합니다.', menu: '메뉴에 있습니다. 주행을 시작하면 이어서 기록합니다.',
      replay: '리플레이는 기록하지 않습니다.', pause: '일시정지 중', off: 'PC 프로그램에 연결할 수 없습니다. PC에서 랩타임 기록기가 켜져 있는지 확인하세요.',
    })[s.state] || '';
    const dl = $('#dDelta', el);
    if (driving && s.delta != null) { dl.textContent = delta(s.delta); dl.style.color = s.delta <= 0 ? C.green : C.invalid; $('#dDeltaLabel', el).hidden = false; }
    else { dl.textContent = ''; $('#dDeltaLabel', el).hidden = true; }
    // 섹터 칸: 끝난 섹터는 그 시간, 지금 섹터는 흐르는 시간 + 진행 막대
    const splits = s.splits || [], best = data?.bestSectors || [];
    sectors.forEach((b, i) => {
      const prev = i === 0 ? 0 : (i - 1 < splits.length ? splits[i - 1] : -1);
      const pbSec = s.pbSectors?.[i] ?? null;
      let t = '—', sub = '', subColor = C.dim, cls = '', prog = null;
      if (driving && i < splits.length) {
        const sec = splits[i] - prev;
        const sessBest = s.valid && (best[i] == null || sec < best[i]);
        t = lap(sec); cls = sessBest ? 'best' : '';
        if (pbSec != null) { sub = delta(sec - pbSec); subColor = sec <= pbSec ? C.green : C.invalid; }
      } else if (driving && i === splits.length && i === s.sectorIndex && prev >= 0) {
        const run = Math.max(0, s.cur - prev);
        t = lap(run); cls = 'run'; sub = '진행 중';
        if (pbSec != null) prog = Math.min(1, run / pbSec);
      }
      b.className = 'inner sector ' + cls;
      const tt = $('.t', b); tt.textContent = t; tt.style.color = cls === 'run' ? '#CFE3FF' : cls === 'best' ? C.purpleInk : '';
      const ss = $('.s', b); ss.textContent = sub; ss.style.color = subColor; ss.style.fontFamily = cls === 'run' ? SANS : '';
      $('.prog', b).style.visibility = prog == null ? 'hidden' : 'visible';
      $('.prog i', b).style.width = `${(prog || 0) * 100}%`;
    });
  }
  return { el, load, tick };
})();

// ---------- 서킷·차량 조합 ----------
let combos = null;
async function loadCombos() { combos = await api('combos'); return combos; }
function comboItems() { return (combos?.list || []).map((c, i) => ({ value: i, text: c.label })); }
function findCombo(track, car) { return (combos?.list || []).findIndex(c => c.track === track && c.car === car); }

// ---------- 날짜별 성장 그래프 ----------
// 날마다 최고 기록(보라)과 빠른 5랩 평균(파랑). 가로는 달린 날만 같은 간격으로 놓는다.
class DayChart {
  constructor(cv) {
    this.cv = cv; this.days = []; this.hover = -1;
    watchSize(cv, () => this.draw());
    const move = e => {
      if (!this.days.length || !this.plot) return;
      const r = cv.getBoundingClientRect(), x = e.clientX - r.left, n = this.days.length;
      const i = n === 1 ? 0 : Math.round((x - this.plot.l) / this.plot.w * (n - 1));
      const h = x < this.plot.l - 20 || x > this.plot.l + this.plot.w + 20 ? -1 : Math.max(0, Math.min(n - 1, i));
      if (h !== this.hover) { this.hover = h; this.draw(); }
    };
    cv.addEventListener('pointermove', move); cv.addEventListener('pointerdown', move);
    cv.addEventListener('pointerleave', e => { if (e.pointerType === 'mouse') { this.hover = -1; this.draw(); } });
  }
  set(days) { this.days = days || []; this.hover = -1; this.draw(); }
  draw() {
    const { c, w, h } = prep(this.cv), days = this.days, n = days.length;
    const narrow = w < 560;
    this.plot = { l: narrow ? 64 : 76, t: 14, w: Math.max(10, w - (narrow ? 64 : 76) - 18), h: Math.max(10, h - 14 - 30) };
    const P = this.plot;
    if (!n) { text(c, '정상 랩 기록이 아직 없습니다.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' }); return; }
    const vals = days.flatMap(d => [d.best, d.top5]);
    let [lo, hi, st] = niceScale(Math.min(...vals), Math.max(...vals), 4);
    if (hi - lo < st) hi = lo + st;
    const X = i => n === 1 ? P.l + P.w / 2 : P.l + P.w * i / (n - 1), Y = v => P.t + P.h * (1 - (v - lo) / (hi - lo));
    for (let v = lo; v <= hi + st / 2; v += st) {
      const y = Math.round(Y(v)) + 0.5;
      c.strokeStyle = C.line; c.lineWidth = 1; c.beginPath(); c.moveTo(P.l, y); c.lineTo(P.l + P.w, y); c.stroke();
      text(c, lap(v), P.l - 8, y - 7, 11, C.dim, { mono: true, align: 'right' });
    }
    // 날짜 눈금: 겹치지 않게 건너뛴다
    let lastR = -Infinity;
    days.forEach((d, i) => {
      const tw = measure(c, d.label, 11), x = Math.max(P.l, Math.min(X(i) - tw / 2, P.l + P.w - tw));
      if (x < lastR + 10) return;
      text(c, d.label, x, P.t + P.h + 10, 11, C.dim); lastR = x + tw;
    });
    const line = (key, color) => {
      c.strokeStyle = color; c.lineWidth = 2; c.lineJoin = 'round'; c.beginPath();
      days.forEach((d, i) => i ? c.lineTo(X(i), Y(d[key])) : c.moveTo(X(i), Y(d[key]))); c.stroke();
      days.forEach((d, i) => { c.fillStyle = color; c.strokeStyle = C.panel; c.lineWidth = 2; c.beginPath(); c.arc(X(i), Y(d[key]), 4, 0, Math.PI * 2); c.fill(); c.stroke(); });
    };
    line('top5', C.blue); line('best', C.purple);
    if (this.hover >= 0) {
      const d = days[this.hover], x = Math.round(X(this.hover)) + 0.5;
      c.strokeStyle = C.muted; c.lineWidth = 1; c.beginPath(); c.moveTo(x, P.t); c.lineTo(x, P.t + P.h); c.stroke();
      const prev = this.hover > 0 ? days[this.hover - 1] : null;
      const lines = [
        { s: `${d.date} · 정상 랩 ${d.laps}개`, size: 12, color: C.muted },
        { s: `최고        ${lap(d.best)}`, size: 13, color: C.purpleInk, mono: true },
        { s: `빠른 ${d.topN}랩 평균 ${lap(d.top5)}`, size: 13, color: C.blue, mono: true },
      ];
      if (prev) lines.push({ s: `전날 대비 최고 ${delta(d.best - prev.best)} · 평균 ${delta(d.top5 - prev.top5)}`, size: 12, color: C.ink });
      tipBox(c, lines, x, P.t + P.h / 2, P.l + P.w, h);
    }
  }
}

// ---------- 트랙 이탈 지도 ----------
// 비교 탭 지도(서킷 이름·코너 번호·섹터·확대)를 그대로 쓰고, 길은 회색, 랩이 무효가 된 위치는 빨간 점.
class OffMap extends TrackMap {
  draw() {
    const { c, w, h } = prep(this.cv);
    if (!this.d || !this.hasShape()) {
      text(c, '주행 기록이 있는 정상 랩이 있어야 지도를 그릴 수 있습니다.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' });
      this.pts = []; return;
    }
    this.layout(c);
    const d = this.d, n = this.pts.length;
    c.lineJoin = 'round'; c.lineCap = 'round';
    c.strokeStyle = C.line; c.lineWidth = 12; this.poly(c, 0, n - 1); c.stroke();
    c.strokeStyle = '#3A4048'; c.lineWidth = 6; c.stroke();
    d.sectorIdx.forEach((si, i) => {
      const { p, n: nn } = this.across(si);
      this.bar(c, p, nn[0] * 11, nn[1] * 11, C.muted);
      text(c, `S${i + 2}`, p[0] + nn[0] * 22, p[1] + nn[1] * 22 - 7, 11, C.muted, { align: 'center' });
    });
    this.drawCorners(c);
    const { p: p0, n: n0 } = this.across(0);
    this.bar(c, p0, n0[0] * 13, n0[1] * 13, C.ink);
    this.drawArrow(c);
    for (const q of d.points) {
      const [x, y] = this.place(q.x, q.z);
      c.fillStyle = '#EF4444DD'; c.strokeStyle = C.panel; c.lineWidth = 1.5; c.beginPath(); c.arc(x, y, 5.5, 0, Math.PI * 2); c.fill(); c.stroke();
    }
    this.drawFlash(c);
    this.drawHeader(c);
    const touch = matchMedia('(pointer: coarse)').matches;
    const hint = (this.zoom > 1 ? `×${this.zoom.toFixed(1)}   ·   ` : '') + (touch ? '＋ − 버튼: 확대 · 끌기: 이동 · 두 번 탭: 원래 크기' : '오른쪽 위 ＋ − 버튼: 확대 · 끌기: 이동 · 두 번 클릭: 원래 크기');
    text(c, hint, w - 2, h - 16, 11, C.dim, { align: 'right' });
    ['+', '−', '↺'].forEach((g, i) => {
      const [x, y, bw, bh] = this.btnRect(i);
      const off = (i === 0 && this.zoom >= 10 - 1e-6) || (i !== 0 && this.zoom <= 1);
      roundRect(c, x, y, bw, bh, 6, C.inner, C.input);
      c.textBaseline = 'middle';
      text(c, g, x + bw / 2, y + bh / 2 + 1, i === 2 ? 15 : 18, off ? C.dim : C.ink, { bold: true, align: 'center' });
      c.textBaseline = 'top';
    });
    if (this.hover >= 0 && this.hover < n) this.drawTip(c, this.hover, w, h);
  }
  drawTip(c, i, w, h) {
    const p = this.pts[i], corner = this.cornerAt(i);
    c.fillStyle = C.ink; c.strokeStyle = C.panel; c.lineWidth = 2; c.beginPath(); c.arc(p[0], p[1], 5, 0, Math.PI * 2); c.fill(); c.stroke();
    const cnt = corner ? this.d.points.filter(q => q.n === corner.n).length : 0;
    tipBox(c, [
      { s: corner ? `${corner.n}번 코너 · ${corner.left ? '좌' : '우'}` : `진행 ${Math.round(i * 100 / this.pts.length)}%`, size: 12, color: C.muted },
      { s: `속도 ${Math.round(this.d.ta.speed[i])} km/h (베스트 랩)`, size: 13, color: C.ink, mono: true },
      ...(corner ? [{ s: cnt ? `이 코너 트랙 이탈 ${cnt}번` : '이 코너 트랙 이탈 없음', size: 12, color: cnt ? '#EF4444' : C.dim }] : []),
    ], p[0], p[1], w, h);
  }
}

// ---------- 이론 최고까지 · 코너별 꾸준함 · 트랙 이탈 (전체 기록 탭과 하루 탭이 같이 쓴다) ----------
const potHtml = (id, note) => `
      <div class="panel gap">
        <h2>이론 최고까지</h2>
        <div class="note">${note}</div>
        <div class="row cols3 gap" id="${id}Tiles"></div>
        <div id="${id}Tbl"></div><div class="empty" id="${id}Empty" hidden></div>
      </div>`;
function potFill(el, id, p, empty) {
  $(`#${id}Empty`, el).hidden = !!p; $(`#${id}Tbl`, el).hidden = !p; $(`#${id}Tiles`, el).hidden = !p;
  $(`#${id}Empty`, el).textContent = empty;
  if (!p) return;
  $(`#${id}Tiles`, el).innerHTML = `
    <div class="card"><div class="label">베스트 랩</div><div class="tile-v purple">${lap(p.best.ms)}</div><div class="sub">${esc(p.best.when)} · 랩 ${p.best.lap}</div></div>
    <div class="card"><div class="label">코너별 최고를 모으면</div><div class="tile-v green">−${(p.total / 1000).toFixed(3)}</div><div class="sub">코너 구간만</div></div>
    <div class="card"><div class="label">이론 최고 (미니 섹터 25개)</div><div class="tile-v">${lap(p.ideal)}</div><div class="sub">정상 랩 ${p.laps}개</div></div>`;
  putTable($(`#${id}Tbl`, el), [{ t: '코너' }, { t: '베스트 랩', r: 1 }, { t: '그 코너 최고', r: 1 }, { t: '줄일 수 있는 시간', r: 1 }, { t: '최고를 낸 랩' }],
    [...p.items].sort((x, y) => x.n - y.n).map(g => ({ cells: [
      { v: `${g.n}번 코너 · ${g.left ? '좌' : '우'}`, cls: 'muted' }, { v: (g.mine / 1000).toFixed(3), cls: 'mono' }, { v: (g.top / 1000).toFixed(3), cls: 'mono' },
      g.gain >= 5 ? { v: `−${(g.gain / 1000).toFixed(3)}`, cls: 'mono b green' } : { v: '—', cls: 'muted' },
      { v: g.gain < 5 ? '베스트 랩' : g.from ? `${g.from.when} · 랩 ${g.from.lap}` : '—', cls: 'muted' }] })));
}
const offHtml = id => `
      <div class="panel gap">
        <h2>트랙 이탈 위치</h2>
        <div class="note" id="${id}Note"></div>
        <canvas class="offmap" id="${id}Map" style="margin-top:24px"></canvas><div class="offtable" id="${id}Tbl"></div>
      </div>`;
function offFill(el, id, map, o, note) {
  map.set(o);
  const pts = o?.points || [];
  $(`#${id}Note`, el).textContent = note(o, pts);
  const count = new Map();
  for (const q of pts) count.set(q.n ?? null, (count.get(q.n ?? null) || 0) + 1);
  const list = [...count].sort((a, b) => b[1] - a[1]);
  putTable($(`#${id}Tbl`, el), [{ t: '위치' }, { t: '횟수', r: 1 }],
    list.map(([k, v]) => ({ n: k, cells: [{ v: k == null ? '직선 · 기타' : `${k}번 코너` }, { v: String(v), cls: 'mono b' }] })),
    row => { if (row.n != null) { $(`#${id}Map`, el).scrollIntoView({ behavior: 'smooth', block: 'center' }); setTimeout(() => map.flashCorner(row.n), 250); } });
  $(`#${id}Tbl`, el).hidden = !list.length;
}
const ymd = d => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const dayOf = s => new Date(s + 'T00:00:00');
const WD = '일월화수목금토';

// ---------- 달력 ----------
// 한 달 칸에 달린 날마다 랩 수를 적고, 많이 달린 날일수록 진하게 칠한다. 날을 누르면 onPick(날짜).
class Calendar {
  constructor(host, onPick) {
    this.host = host; this.onPick = onPick; this.days = new Map(); this.sel = null; this.month = null;
    host.addEventListener('click', e => {
      const b = e.target.closest('button'); if (!b || b.disabled) return;
      if (b.dataset.m) { this.month.setMonth(this.month.getMonth() + +b.dataset.m); this.draw(); }
      else if (b.dataset.d) this.onPick(b.dataset.d);
    });
  }
  set(dates, sel) {
    this.days = new Map(dates.map(x => [x.date, x]));
    const s = dayOf(sel);
    if (!this.month || this.sel !== sel) this.month = new Date(s.getFullYear(), s.getMonth(), 1);
    this.sel = sel; this.draw();
  }
  draw() {
    const m = this.month, today = ymd(new Date()), first = new Date(m.getFullYear(), m.getMonth(), 1);
    const n = new Date(m.getFullYear(), m.getMonth() + 1, 0).getDate();
    const max = Math.max(1, ...[...this.days.values()].map(x => x.laps));
    let cells = '';
    for (let i = 0; i < first.getDay(); i++) cells += '<i></i>';
    for (let d = 1; d <= n; d++) {
      const key = ymd(new Date(m.getFullYear(), m.getMonth(), d)), x = this.days.get(key);
      const bg = x && x.laps ? `background:rgba(76,154,255,${(0.16 + 0.5 * x.laps / max).toFixed(2)})` : '';
      const cls = [key === this.sel ? 'sel' : '', key === today ? 'today' : '', x?.laps ? 'run' : ''].join(' ');
      cells += `<button class="${cls}" data-d="${key}" style="${bg}" ${key > today ? 'disabled' : ''}><b>${d}</b><small>${x?.laps ? x.laps + '랩' : ''}</small></button>`;
    }
    const nextOff = new Date(m.getFullYear(), m.getMonth() + 1, 1) > new Date();
    this.host.innerHTML = `
      <div class="cal-head"><button class="btn sm" data-m="-1" title="이전 달">◀</button><span>${m.getFullYear()}년 ${m.getMonth() + 1}월</span><button class="btn sm" data-m="1" title="다음 달" ${nextOff ? 'disabled' : ''}>▶</button></div>
      <div class="cal-grid">${[...WD].map((w, i) => `<em class="${i === 0 ? 'sun' : ''}">${w}</em>`).join('')}${cells}</div>`;
  }
}

// ---------- 기록 ----------
tabs.records = (() => {
  const el = page('records', `
    <div class="filters"><span class="label">서킷 · 차량</span><select class="wide" id="rCombo"></select>
      <label class="check"><input type="checkbox" id="rAll"> 무효·피트 랩 포함</label></div>
    <div class="empty" id="rEmpty" hidden>아직 기록이 없습니다. ACC에서 랩을 완주하면 여기에 쌓입니다.</div>
    <div id="rBody">
      <div class="row cols5 gap">
        <div class="card"><div class="label">최고</div><div class="tile-v purple" id="rBest">—</div></div>
        <div class="card"><div class="label">평균</div><div class="tile-v" id="rMean">—</div></div>
        <div class="card"><div class="label">표준편차</div><div class="tile-v" id="rSd">—</div></div>
        <div class="card"><div class="label">이론 최고 (미니 섹터 최고 합)</div><div class="tile-v" id="rIdeal">—</div></div>
        <div class="card"><div class="label">유효 랩 / 전체</div><div class="tile-v" id="rCount">—</div></div>
      </div>
      <div class="panel gap"><h2>랩타임 추이</h2><canvas id="trend" style="margin-top:12px"></canvas></div>
      <div class="panel gap">
        <div class="head"><h2>성장 기록</h2><div style="font-size:12px" class="muted"><span class="swatch" style="background:var(--purple)"></span>그날 최고 &nbsp; <span class="swatch" style="background:var(--blue)"></span>그날 빠른 5랩 평균</div></div>
        <div class="note">달린 날마다 정상 랩의 최고와 빠른 5랩 평균. 날짜를 누르면 하루 탭에서 그날을 봅니다.</div>
        <canvas id="rDays" style="margin-top:12px;height:260px"></canvas>
        <div id="rDayTable"></div>
      </div>
      ${potHtml('rPot', '코너마다 내 최고 기록을 모으면 베스트 랩보다 줄일 수 있는 시간.')}
      ${offHtml('rOff')}
      <div class="panel gap"><h2>전체 랩</h2><div id="rTable"></div><div class="empty" id="rNote" hidden></div></div>
    </div>`);
  const sel = $('#rCombo', el), all = $('#rAll', el);
  const chart = new TrendChart($('#trend', el)), days = new DayChart($('#rDays', el)), off = new OffMap($('#rOffMap', el));
  let picked = null;
  sel.onchange = () => { picked = combos.list[+sel.value]; show2(); };
  all.onchange = () => show2();

  async function load() {
    await loadCombos();
    const items = comboItems();
    let i = picked ? findCombo(picked.track, picked.car) : -1;
    if (i < 0) i = 0;
    fillSelect(sel, items, i);
    picked = combos.list[i] || null;
    $('#rEmpty', el).hidden = !!picked; $('#rBody', el).hidden = !picked;
    if (picked) show2();
  }
  async function show2() {
    const d = await api('records', { track: picked.track, car: picked.car, all: all.checked ? 1 : 0 });
    const st = d.stats;
    $('#rBest', el).textContent = lap(st.best); $('#rMean', el).textContent = lap(st.mean); $('#rSd', el).textContent = sd(st.sd);
    $('#rIdeal', el).textContent = lap(d.ideal); $('#rCount', el).textContent = `${st.clean} / ${st.count}`;
    chart.set(d.laps);
    const MAX = 300, shown = [...d.laps].reverse().slice(0, MAX);
    putTable($('#rTable', el),
      [{ t: '날짜·시각' }, { t: '세션' }, { t: '랩' }, { t: '랩타임', r: 1 }, { t: 'S1', r: 1 }, { t: 'S2', r: 1 }, { t: 'S3', r: 1 }, { t: '상태' }],
      shown.map(l => { const c = lapCells(l, d.bestClean, st.bestSectors); return { cells: [{ v: l.at, cls: 'muted' }, { v: l.session, cls: 'muted' }, c[0], c[1], c[2], c[3], c[4], c[6]] }; }));
    const note = $('#rNote', el);
    note.hidden = d.laps.length <= MAX; note.textContent = `최근 ${MAX}개만 표시합니다 (전체 ${d.laps.length}개).`;
    // 전체 기간: 성장 기록 · 이론 최고까지 · 트랙 이탈
    const me = picked, o = await api('overall', { track: me.track, car: me.car });
    if (picked !== me) return;
    days.set(o.days);
    const rows = [...o.days].reverse();
    putTable($('#rDayTable', el), [{ t: '날짜' }, { t: '최고', r: 1 }, { t: '전날 대비', r: 1 }, { t: '빠른 5랩 평균', r: 1 }, { t: '정상 랩', r: 1 }],
      rows.slice(0, 30).map((x, k) => {
        const prev = rows[k + 1], dd = prev ? x.best - prev.best : null;
        return { d: x.date, cells: [{ v: x.date, cls: 'muted' }, { v: lap(x.best), cls: 'mono purple' },
          dd == null ? { v: '—', cls: 'muted' } : { v: delta(dd), cls: 'mono ' + (dd < 0 ? 'green' : dd > 0 ? 'bad' : 'muted') },
          { v: lap(x.top5), cls: 'mono' }, { v: String(x.laps), cls: 'mono' }] };
      }),
      row => tabs.analysis.goDate(me.track, me.car, row.d));
    potFill(el, 'rPot', o.potential, '주행 기록이 있는 정상 랩이 있어야 계산할 수 있습니다.');
    offFill(el, 'rOff', off, o.offtrack, (x, pts) => !x ? '' : pts.length
      ? `랩이 무효가 된 위치 ${pts.length}번${x.since ? ` (${x.since}부터)` : ''}` : '아직 기록된 트랙 이탈이 없습니다 (v0.14.0부터 기록).');
  }
  return { el, load };
})();

// ---------- 세션 ----------
tabs.sessions = (() => {
  const el = page('sessions', `
    <div class="filters"><span class="label">서킷</span><select id="sTrack"></select><span class="label">차량</span><select id="sCar"></select></div>
    <div class="panel gap"><h2>세션</h2><div id="sList"></div><div class="empty" id="sEmpty" hidden>세션이 없습니다.</div></div>
    <div class="panel gap" id="sDetail" hidden>
      <div class="head"><div><h2 id="sTitle"></h2><div class="muted" id="sSub" style="font-size:13px;margin-top:4px"></div></div>
        <div class="btns"><button class="btn primary" id="sCompare">이 세션 랩 비교하기</button><button class="btn danger" id="sDelete">세션 삭제</button></div></div>
      <div class="row cols4 gap">
        <div class="card"><div class="label">랩 (유효 / 전체)</div><div class="tile-v" id="sLaps">—</div></div>
        <div class="card"><div class="label">최고</div><div class="tile-v purple" id="sBest">—</div></div>
        <div class="card"><div class="label">평균</div><div class="tile-v" id="sMean">—</div></div>
        <div class="card"><div class="label">표준편차</div><div class="tile-v" id="sSd">—</div></div>
      </div>
      <h2 style="margin-top:20px">랩타임 그래프</h2>
      <canvas id="sTrend" style="margin-top:8px;height:260px"></canvas>
      <div id="sLapTable"></div>
      <div class="gap" id="sSpreadBox">
        <h2>코너별 꾸준함</h2>
        <div class="note" id="sSpreadNote"></div>
        <div id="sSpread"></div>
      </div>
    </div>`);
  const tSel = $('#sTrack', el), cSel = $('#sCar', el), sChart = new TrendChart($('#sTrend', el));
  let selected = null, list = [];
  tSel.onchange = cSel.onchange = () => load();
  $('#sDelete', el).hidden = !PC;
  $('#sCompare', el).onclick = () => { if (selected) { tabs.compare.preselect(selected); show('compare'); } };
  $('#sDelete', el).onclick = async () => {
    const s = selected; if (!s) return;
    if (!confirm(`${s.started} ${s.session} 세션과 랩 ${s.laps}개를 지울까요?\n지운 기록은 되돌릴 수 없습니다.`)) return;
    selected = null;
    await act('deleteSession', { id: s.id });
  };

  async function load() {
    const d = await api('sessions', { track: tSel.value, car: cSel.value });
    fillSelect(tSel, [{ value: '', text: '전체' }, ...d.tracks], tSel.value);
    fillSelect(cSel, [{ value: '', text: '전체' }, ...d.cars], cSel.value);
    list = d.sessions;
    const keep = list.find(s => s.id === selected?.id) || list[0] || null;
    putTable($('#sList', el),
      [{ t: '시작' }, { t: '세션' }, { t: '서킷' }, { t: '차량' }, { t: '랩 (유효)', r: 1 }, { t: '최고', r: 1 }, { t: '평균', r: 1 }],
      list.map(s => ({ s, sel: s.id === keep?.id, cells: [{ v: s.started }, { v: s.session, cls: 'muted' }, { v: s.trackName }, { v: s.car, cls: 'muted' },
        { v: `${s.laps} (${s.valid})`, cls: 'mono' }, { v: lap(s.best), cls: 'mono purple' }, { v: lap(s.mean), cls: 'mono' }] })),
      (row, tr) => { $$('tr.sel', el).forEach(r => r.classList.remove('sel')); tr.classList.add('sel'); detail(row.s); });
    $('#sEmpty', el).hidden = list.length > 0;
    if (keep) detail(keep); else { selected = null; $('#sDetail', el).hidden = true; }
  }
  async function detail(s) {
    selected = s;
    $('#sDetail', el).hidden = false;
    $('#sTitle', el).textContent = `${s.started} · ${s.session}`;
    $('#sSub', el).textContent = `${s.trackName} · ${s.car} · ${s.range}`;
    const d = await api('session', { id: s.id });
    if (selected !== s) return;
    const st = d.stats;
    $('#sLaps', el).textContent = `${st.clean} / ${st.count}`; $('#sBest', el).textContent = lap(st.best);
    $('#sMean', el).textContent = lap(st.mean); $('#sSd', el).textContent = sd(st.sd);
    sChart.set(d.laps);
    putTable($('#sLapTable', el), LAP_COLS, d.laps.map(l => ({ cells: lapCells(l, st.best, st.bestSectors) })));
    $('#sLapTable', el).style.marginTop = '16px';
    // 코너별 꾸준함: 랩마다 흔들림(±)이 큰 코너부터
    const rows = [...(d.spread || [])].sort((x, y) => y.sd - x.sd);
    $('#sSpreadNote', el).textContent = d.spreadLaps >= 3
      ? `주행 기록이 있는 정상 랩 ${d.spreadLaps}개로, 코너마다 걸린 시간이 랩마다 얼마나 흔들렸는지 봅니다. 흔들림이 큰 코너가 실수가 잦은 곳입니다. "평균 − 최고"는 매번 최고처럼 달리면 줄일 수 있는 시간입니다.`
      : '주행 기록이 있는 정상 랩이 3개 이상이어야 볼 수 있습니다.';
    const worst = rows.slice(0, 3).map(r => r.n);
    putTable($('#sSpread', el), [{ t: '코너' }, { t: '흔들림 (±)', r: 1 }, { t: '평균 − 최고', r: 1 }, { t: '브레이크 시점 흔들림', r: 1 }, { t: '최저 속도 흔들림', r: 1 }],
      rows.map(r => ({ cells: [
        { v: `${r.n}번 코너 · ${r.left ? '좌' : '우'}`, cls: worst.includes(r.n) ? 'b' : 'muted' },
        { v: `±${(r.sd / 1000).toFixed(3)}`, cls: 'mono ' + (worst.includes(r.n) ? 'b orange' : '') },
        { v: `${((r.mean - r.best) / 1000).toFixed(3)}`, cls: 'mono' },
        { v: r.brakeSd == null ? '—' : `±${Math.round(r.brakeSd)} m`, cls: 'mono' },
        { v: `±${r.minSd.toFixed(1)} km/h`, cls: 'mono' },
      ] })));
    $('#sSpread', el).hidden = !rows.length;
  }
  return { el, load };
})();

// ---------- 비교 ----------
tabs.compare = (() => {
  const el = page('compare', `
    <div class="filters"><span class="label">서킷 · 차량</span><select class="wide" id="cCombo"></select></div>
    <div class="empty" id="cEmpty" hidden>주행 기록이 저장된 랩이 두 개 이상 있어야 비교할 수 있습니다. (설정 → 주행 기록 저장)</div>
    <div id="cBody">
      <div class="row cols2 gap">
        <div class="card picker"><div><span class="swatch" style="background:var(--blue)"></span><span class="label">랩 A</span></div>
          <div class="label dim" style="margin:10px 0 4px">세션</div><select id="aSess"></select><div class="label dim" style="margin:10px 0 4px">랩</div><select id="aLap"></select></div>
        <div class="card picker"><div><span class="swatch" style="background:var(--orange)"></span><span class="label">랩 B</span></div>
          <div class="label dim" style="margin:10px 0 4px">세션</div><select id="bSess"></select><div class="label dim" style="margin:10px 0 4px">랩</div><select id="bLap"></select></div>
      </div>
      <div class="panel gap">
        <div class="result" id="cResult"></div><div class="muted" id="cResultSub" style="font-size:13px;margin-top:4px"></div>
        <div class="share"><i id="cShareA"></i><i id="cShareB"></i></div>
        <div class="head" style="font-size:12px"><span class="muted" id="cShareAText"></span><span class="muted" id="cShareBText"></span></div>
        <div id="cSectors" style="margin-top:4px"></div>
      </div>
      <div class="panel gap" id="cSumPanel">
        <h2 id="cSumTitle"></h2>
        <div class="note">시간을 가장 많이 잃은 코너 세 곳과 까닭입니다 (브레이크 시점 · 최저 속도 · 풀 스로틀 시점 · 탈출 속도 중 차이가 큰 것). 누르면 지도와 주행 데이터가 그 코너로 갑니다.</div>
        <div id="cSummary"></div>
      </div>
      <div class="panel gap" id="cMapPanel">
        <div class="head"><h2>트랙 도미넌스</h2><div style="font-size:12px" class="muted"><span class="swatch" style="background:var(--blue)"></span>랩 A가 빠른 구간 &nbsp; <span class="swatch" style="background:var(--orange)"></span>랩 B가 빠른 구간</div></div>
        <div class="note">구간마다 더 빨리 지나간 랩의 색으로 칠했습니다. 선 위를 가리키면 자세히 보입니다.</div>
        <canvas id="map" style="margin-top:24px"></canvas>
      </div>
      <div class="panel gap">
        <h2>코너별 비교</h2>
        <div class="note">코너 앞 제동 구간부터 탈출까지를 한 코너로 쳤습니다. 시간 차이는 그 코너에서 더 빨랐던 랩이 줄인 시간이고, 색이 누가 빨랐는지입니다 (파랑 = 랩 A, 주황 = 랩 B). 행을 누르면 지도에서 그 코너를 보여 주고, 아래 주행 데이터도 그 코너만 보여 줍니다.</div>
        <div id="cCorners"></div><div class="empty" id="cCornersEmpty" hidden>이 랩은 위치 좌표가 없어 코너를 찾을 수 없습니다.</div>
        <div class="filters" style="margin-top:12px" id="cMoreRow"><button class="btn" id="cMore"></button><span class="note" id="cMoreNote" style="margin:0"></span></div>
      </div>
      <div class="panel gap" id="cTelePanel">
        <h2>주행 데이터</h2>
        <div class="note">속도·시간 차이·스로틀·브레이크를 트랙 거리 순으로 겹쳐 봅니다. 가리킨 지점은 지도에도 표시됩니다. 섹터나 코너를 고르면 그 구간만 크게 보여 주고, 시간 차이는 그 구간 시작부터 다시 잽니다.</div>
        <div class="rangebar">
          <div class="seg" id="cRangeSeg"><button data-r="all" class="on">전체</button><button data-r="0">S1</button><button data-r="1">S2</button><button data-r="2">S3</button></div>
          <div class="cornerpick"><span class="label">코너</span><button class="btn sm" id="cPrev" title="이전 코너">◀</button><select id="cCornerSel"></select><button class="btn sm" id="cNext" title="다음 코너">▶</button></div>
        </div>
        <canvas id="tele" style="margin-top:12px"></canvas>
      </div>
    </div>`);
  const combo = $('#cCombo', el);
  const map = new TrackMap($('#map', el)), chart = new TelemetryChart($('#tele', el));
  map.onHover = i => chart.showAt(i); chart.onHover = i => map.showAt(i);

  // 주행 데이터 구간: 전체 / 섹터 하나 / 코너 하나
  const cornerSel = $('#cCornerSel', el);
  let range = 'all';   // 'all' | 0~2 (섹터) | 'c' + 코너 번호
  const corners = () => [...(chart.d?.corners || [])].sort((x, y) => x.n - y.n);
  function fillRangeBar() {
    const d = chart.d, cs = corners();
    $$('#cRangeSeg button', el).forEach(b => { if (b.dataset.r !== 'all') b.hidden = !d || d.sectorIdx.length < 2; });
    cornerSel.innerHTML = '<option value="">선택</option>' + cs.map(k => `<option value="${k.n}">${k.n}번 코너 · ${k.left ? '좌' : '우'}</option>`).join('');
    $('.cornerpick', el).hidden = !cs.length;
  }
  function setRange(r) {
    const d = chart.d; if (!d) return;
    const last = d.ta.time.length - 1;
    range = r;
    if (r === 'all') chart.setRange(0, last);
    else if (typeof r === 'number') {
      const b = [0, ...d.sectorIdx, last];
      chart.setRange(b[r], b[r + 1]);
    } else {
      const k = corners().find(x => 'c' + x.n === r);
      if (!k) { setRange('all'); return; }
      // 짧은 코너도 앞뒤가 보이게 최소 250 m는 보여 준다
      const minPts = d.lengthM > 0 ? 250 * last / d.lengthM : 30;
      const pad = Math.max(10, (k.end - k.start) * 0.3, (minPts - (k.end - k.start)) / 2);
      chart.setRange(k.start - pad, k.end + pad, [k.start, k.end]);
    }
    $$('#cRangeSeg button', el).forEach(b => b.classList.toggle('on', b.dataset.r === String(r)));
    cornerSel.value = typeof r === 'string' && r[0] === 'c' ? r.slice(1) : '';
  }
  function summary(d) {
    const sm = d.summary, items = sm?.items || [];
    $('#cSumPanel', el).hidden = !items.length;
    if (!items.length) return;
    const slow = sm.slow === 'A' ? '랩 A' : '랩 B';
    const t = $('#cSumTitle', el);
    t.textContent = `${slow}가 시간을 잃은 곳`; t.style.color = sm.slow === 'A' ? C.blue : C.orange;
    const box = $('#cSummary', el);
    box.innerHTML = items.map(i => `
      <div class="fb-item click" data-n="${i.n}">
        <div class="fb-c">${i.n}번 코너 <span class="muted">· ${i.left ? '좌' : '우'}</span></div>
        <div class="fb-t mono b ${sm.slow === 'A' ? 'blue' : 'orange'}">${(i.ms / 1000).toFixed(3)}초</div>
        <div class="fb-r">${i.reasons.length ? esc(i.reasons.join(' · ')) : '<span class="dim">뚜렷한 원인 없음 (라인 차이일 수 있음)</span>'}</div>
      </div>`).join('');
    $$('.fb-item', box).forEach(r => r.onclick = () => {
      const n = +r.dataset.n;
      $('#map', el).scrollIntoView({ behavior: 'smooth', block: 'center' });
      setTimeout(() => map.flashCorner(n), 250);
      setRange('c' + n);
    });
  }
  function stepCorner(dir) {
    const cs = corners(); if (!cs.length) return;
    let i = cs.findIndex(k => 'c' + k.n === range);
    if (i < 0) {   // 섹터·전체를 보던 중이면 보이는 구간의 첫(또는 마지막) 코너부터
      i = dir > 0 ? cs.findIndex(k => k.apex >= chart.r0) : cs.findLastIndex(k => k.apex <= chart.r1);
      if (i < 0) i = dir > 0 ? 0 : cs.length - 1;
    } else i = (i + dir + cs.length) % cs.length;
    setRange('c' + cs[i].n);
  }
  $$('#cRangeSeg button', el).forEach(b => b.onclick = () => setRange(b.dataset.r === 'all' ? 'all' : +b.dataset.r));
  cornerSel.onchange = () => setRange(cornerSel.value ? 'c' + cornerSel.value : 'all');
  $('#cPrev', el).onclick = () => stepCorner(-1);
  $('#cNext', el).onclick = () => stepCorner(1);
  let pickedCombo = null, list = null, pre = null, cornerRows = [], cornersAll = false, compareKey = '';
  const TOP = 10;

  // 랩 하나를 고르는 칸: 위에서 세션, 아래에서 그 세션의 랩
  function picker(sessSel, lapSel) {
    const p = {
      sessionId: null, lapId: null,
      fill(sessionId, lapId) {
        const all = list.laps, pb = pbMs();
        const items = [{ value: '', text: `모든 세션  ·  빠른 순 (${all.length}랩)` }];
        for (const s of list.sessions) {
          const laps = all.filter(l => l.sessionId === s.id);
          if (!laps.length) continue;
          const best = minClean(laps);
          items.push({ value: s.id, text: `${s.when}  ·  ${s.session} ${laps.length}랩  ·  최고 ${lap(best)}${best != null && best === pb ? '  ·  ★ 개인 최고' : ''}` });
        }
        fillSelect(sessSel, items, sessionId ?? '');
        this.fillLaps(lapId);
      },
      fillLaps(lapId) {
        const all = list.laps, pb = pbMs(), sid = sessSel.value === '' ? null : +sessSel.value;
        const tags = (l, sb) => !l.valid ? '  ·  무효' : l.pit ? '  ·  피트' : l.ms === pb ? '  ·  ★ 개인 최고' : l.ms === sb ? '  ·  세션 최고' : '';
        let items = [];
        if (sid == null) {
          const fastest = all.filter(l => l.clean).sort((a, b) => a.ms - b.ms)[0];
          if (fastest) items.push({ value: 'auto', id: fastest.id, text: `가장 빠른 랩 (자동)  ·  ${lap(fastest.ms)}  ·  ${fastest.when}` });
          [...all].sort((a, b) => (a.clean === b.clean ? a.ms - b.ms : a.clean ? -1 : 1))
            .forEach(l => items.push({ value: l.id, id: l.id, text: `${lap(l.ms)}  ·  ${l.when}  ·  랩 ${l.lap}${tags(l, null)}` }));
        } else {
          const laps = all.filter(l => l.sessionId === sid).sort((a, b) => a.lap - b.lap || a.id - b.id), sb = minClean(laps);
          laps.forEach(l => items.push({ value: l.id, id: l.id, text: `랩 ${l.lap}  ·  ${lap(l.ms)}${tags(l, sb)}` }));
        }
        lapSel.innerHTML = items.map(o => `<option value="${o.value}">${esc(o.text)}</option>`).join('');
        const pick = (lapId != null && items.find(o => o.value !== 'auto' && o.id === lapId)) || items.find(o => o.value === 'auto')
          || items.filter(o => all.find(l => l.id === o.id)?.clean).sort((a, b) => all.find(l => l.id === a.id).ms - all.find(l => l.id === b.id).ms)[0] || items[0];
        if (pick) lapSel.value = String(pick.value);
        this.items = items;
      },
      get selected() { const o = this.items?.find(o => String(o.value) === lapSel.value); return o ? o.id : null; },
    };
    sessSel.onchange = () => { p.fillLaps(null); run(); };
    lapSel.onchange = () => run();
    return p;
  }
  const pa = picker($('#aSess', el), $('#aLap', el)), pb = picker($('#bSess', el), $('#bLap', el));
  const minClean = laps => { const c = laps.filter(l => l.clean).map(l => l.ms); return c.length ? Math.min(...c) : null; };
  const pbMs = () => minClean(list.laps);

  combo.onchange = () => { pickedCombo = combos.list[+combo.value]; loadList(true); };

  /** 세션 탭에서 "이 세션 랩 비교하기": A = 세션 최고, B = 개인 최고(같으면 세션 2위). */
  function preselect(s) { pre = s; pickedCombo = { track: s.track, car: s.car }; tabs.compare.stale = true; }

  async function load() {
    await loadCombos();
    let i = pickedCombo ? findCombo(pickedCombo.track, pickedCombo.car) : -1;
    if (i < 0) i = combos.compare >= 0 ? combos.compare : 0;
    fillSelect(combo, comboItems(), i);
    pickedCombo = combos.list[i] || null;
    await loadList(true);
  }

  async function loadList(defaults) {
    list = pickedCombo ? await api('comparelist', { track: pickedCombo.track, car: pickedCombo.car }) : { laps: [], sessions: [] };
    const ok = list.laps.length >= 2;
    $('#cEmpty', el).hidden = ok; $('#cBody', el).hidden = !ok;
    if (!ok) { compareKey = ''; return; }
    const keepA = pa.selected, keepB = pb.selected, keepSa = $('#aSess', el).value, keepSb = $('#bSess', el).value;
    if (pre) {
      const inSession = list.laps.filter(l => l.sessionId === pre.id).sort((a, b) => a.ms - b.ms);
      if (inSession.length) {
        const a = inSession[0];
        let b = list.laps.filter(l => l.id !== a.id && l.clean).sort((x, y) => x.ms - y.ms)[0];
        if (b && b.ms > a.ms && inSession.length > 1) b = inSession[1];   // 세션 최고가 개인 최고이면 세션 2위와
        pa.fill(pre.id, a.id);
        if (b) pb.fill(b.sessionId, b.id); else pb.fill(null, null);
      }
      pre = null;
    } else if (defaults || !compareKey) {
      // 기본: A = 모든 세션의 가장 빠른 랩(자동), B = 방금 랩. 방금 랩이 가장 빠르면 그 전까지의 가장 빠른 랩과.
      const latest = list.laps[0], fastest = list.laps.filter(l => l.clean).sort((a, b) => a.ms - b.ms)[0];
      let other = latest;
      if (fastest && latest.id === fastest.id)
        other = list.laps.slice(1).filter(l => l.clean).sort((a, b) => a.ms - b.ms)[0] || list.laps[1];
      if (fastest) pa.fill(null, null); else pa.fill(latest.sessionId, latest.id);
      pb.fill(other?.sessionId ?? null, other?.id ?? null);
    } else {
      pa.fill(keepSa === '' ? null : +keepSa, keepA); pb.fill(keepSb === '' ? null : +keepSb, keepB);
    }
    compareKey = '';
    await run();
  }

  async function run() {
    const a = pa.selected, b = pb.selected;
    if (a == null || b == null) return;
    const key = `${a}|${b}`;
    if (key === compareKey) return;
    compareKey = key;
    const d = await api('compare', { a, b });
    if (compareKey !== key) return;
    if (!d.ok) { map.set(null); chart.set(null); fillRangeBar(); cornerRows = []; fillCorners(); $('#cSumPanel', el).hidden = true; return; }
    const res = $('#cResult', el);
    if (a === b) { res.textContent = '같은 랩입니다'; res.style.color = C.ink; }
    else if (d.dom.lapDiff === 0) { res.textContent = '두 랩의 기록이 같습니다'; res.style.color = C.ink; }
    else { const aw = d.dom.lapDiff < 0; res.textContent = `랩 ${aw ? 'A' : 'B'}가 ${(Math.abs(d.dom.lapDiff) / 1000).toFixed(3)}초 빠름`; res.style.color = aw ? C.blue : C.orange; }
    $('#cResultSub', el).textContent = `랩 A ${lap(d.a.ms)}   ·   랩 B ${lap(d.b.ms)}`;
    $('#cShareA', el).style.flex = Math.max(0.001, d.dom.shareA); $('#cShareB', el).style.flex = Math.max(0.001, 1 - d.dom.shareA);
    $('#cShareAText', el).textContent = `랩 A가 빠른 구간 ${Math.round(d.dom.shareA * 100)}%`;
    $('#cShareBText', el).textContent = `랩 B가 빠른 구간 ${Math.round((1 - d.dom.shareA) * 100)}%`;
    const secRow = (name, x, y) => ({ cells: [{ v: name, cls: 'muted' }, { v: lap(x), cls: 'mono' }, { v: lap(y), cls: 'mono' },
      x != null && y != null ? faster(x - y) : { v: '—', cls: 'muted' }] });
    putTable($('#cSectors', el), [{ t: '섹터' }, { t: '랩 A', r: 1 }, { t: '랩 B', r: 1 }, { t: '차이', r: 1 }],
      [0, 1, 2].map(i => secRow(`S${i + 1}`, d.a.s[i], d.b.s[i])).concat([secRow('랩', d.a.ms, d.b.ms)]));
    map.set(d); chart.set(d); fillRangeBar(); setRange('all');
    summary(d);
    cornerRows = d.cornerDiffs; cornersAll = false; fillCorners();
  }

  // 코너가 많은 서킷은 처음에 시간 차이가 큰 10개만 큰 순서로, 버튼을 누르면 전체를 코너 순서로
  function fillCorners() {
    const rows = cornerRows, many = rows.length > TOP + 2;
    const shown = many && !cornersAll ? [...rows].sort((x, y) => Math.abs(y.deltaMs) - Math.abs(x.deltaMs)).slice(0, TOP) : rows;
    $('#cCornersEmpty', el).hidden = rows.length > 0;
    $('#cMoreRow', el).hidden = !many;
    $('#cMore', el).textContent = cornersAll ? `시간 차이가 큰 ${TOP}개만` : `전체 코너 ${rows.length}개 보기`;
    $('#cMoreNote', el).textContent = cornersAll ? '코너 순서로 전부 보여 줍니다.' : `코너가 많아 시간 차이가 큰 ${TOP}개를 큰 순서로 먼저 보여 줍니다.`;
    putTable($('#cCorners', el), [{ t: '코너' }, { t: '최저 속도 A', r: 1 }, { t: '최저 속도 B', r: 1 }, { t: '브레이크 시작', r: 1 }, { t: '시간 차이', r: 1 }],
      shown.map(r => {
        const m = r.brakeLaterM;
        const brake = m == null ? '—' : Math.abs(m) < 3 ? '같음' : `${m > 0 ? 'A' : 'B'}가 ${Math.round(Math.abs(m))}m 늦게`;
        return { n: r.n, cells: [
          { v: `${r.n}번 코너 · ${r.left ? '좌' : '우'}`, cls: 'muted' },
          { v: `${Math.round(r.minA)} km/h`, cls: 'mono ' + (r.minA > r.minB + 0.5 ? 'b' : '') },
          { v: `${Math.round(r.minB)} km/h`, cls: 'mono ' + (r.minB > r.minA + 0.5 ? 'b' : '') },
          { v: brake, cls: m != null && Math.abs(m) >= 3 ? (m > 0 ? 'blue' : 'orange') : 'muted' },
          faster(r.deltaMs),
        ] };
      }),
      row => {
        $('#map', el).scrollIntoView({ behavior: 'smooth', block: 'center' });
        setTimeout(() => map.flashCorner(row.n), 250);
        setRange('c' + row.n);
      });
  }
  $('#cMore', el).onclick = () => { cornersAll = !cornersAll; fillCorners(); };
  return { el, load, preselect };
})();

// ---------- 하루 ----------
tabs.analysis = (() => {
  const el = page('analysis', `
    <div class="adate"><span id="aDate"></span><span class="adate-note" id="aNoToday" hidden>오늘은 아직 기록 없음</span></div>
    <div class="filters"><span class="label">서킷 · 차량</span><select class="wide" id="aCombo"></select></div>
    <div class="empty" id="aEmpty" hidden>아직 기록이 없습니다. ACC에서 랩을 완주하면 여기에 쌓입니다.</div>
    <div id="aBody">
      <div class="row daytop gap">
        <div class="panel">
          <div class="cal-quick"><button class="btn sm" id="aToday">오늘</button><button class="btn sm" id="aYday">어제</button>
            <span class="sp"></span><button class="btn sm" id="aPrevRun" title="지난번 달린 날">◀ 지난번</button><button class="btn sm" id="aNextRun" title="다음 달린 날">다음 ▶</button></div>
          <div class="cal" id="aCal"></div>
        </div>
        <div class="panel">
          <h2 id="aDayTitle"></h2>
          <div class="row cols2 gap" id="aTiles"></div>
          <div class="note" id="aPrevNote" style="margin-top:12px"></div>
        </div>
      </div>
      <div class="panel gap"><h2>이날 랩</h2><div id="aDayLaps" style="margin-top:8px"></div><div class="empty" id="aDayEmpty" hidden>이날은 달린 랩이 없습니다.</div></div>
      ${potHtml('aPot', '이날 랩들로, 코너마다 이날 최고 기록을 모으면 이날 베스트 랩보다 줄일 수 있는 시간.')}
      <div class="panel gap">
        <h2>코너별 꾸준함</h2>
        <div class="note" id="aSpreadNote"></div>
        <div id="aSpread"></div>
      </div>
      ${offHtml('aOff')}
    </div>`);
  const sel = $('#aCombo', el), off = new OffMap($('#aOffMap', el));
  const cal = new Calendar($('#aCal', el), d => { date = d; show2(); });
  let picked = null, date = '', runDays = [];   // date: '' = 기본 (오늘, 오늘 기록이 없으면 마지막으로 달린 날)
  sel.onchange = () => { picked = combos.list[+sel.value]; show2(); };
  $('#aToday', el).onclick = () => { date = ymd(new Date()); show2(); };
  $('#aYday', el).onclick = () => { const y = new Date(); y.setDate(y.getDate() - 1); date = ymd(y); show2(); };
  $('#aPrevRun', el).onclick = () => { const x = runDays.filter(d => d < cur).pop(); if (x) { date = x; show2(); } };
  $('#aNextRun', el).onclick = () => { const x = runDays.find(d => d > cur); if (x) { date = x; show2(); } };
  let cur = '';
  async function load() {
    await loadCombos();
    let i = picked ? findCombo(picked.track, picked.car) : -1;
    if (i < 0) i = 0;
    fillSelect(sel, comboItems(), i);
    picked = combos.list[i] || null;
    $('#aEmpty', el).hidden = !!picked; $('#aBody', el).hidden = !picked;
    if (picked) show2();
  }
  // 다른 탭(전체 기록의 성장 기록 표)에서 날짜를 눌러 들어올 때
  function goDate(track, car, d) { picked = { track, car }; date = d; tabs.analysis.stale = true; show('analysis'); }
  async function show2() {
    const d = await api('day', { track: picked.track, car: picked.car, date });
    const t = d.day, td = dayOf(t.date);
    cur = t.date; runDays = d.dates.filter(x => x.laps > 0).map(x => x.date);
    $('#aDate', el).innerHTML = `${td.getFullYear()}년 ${td.getMonth() + 1}월 ${td.getDate()}일 <span class="wd">${WD[td.getDay()]}요일</span>`;
    $('#aNoToday', el).hidden = !d.noToday;
    cal.set(d.dates, t.date);
    $('#aPrevRun', el).disabled = !runDays.some(x => x < cur); $('#aNextRun', el).disabled = !runDays.some(x => x > cur);
    const w = t.today ? '오늘' : '이날', pv = d.prev;
    $('#aDayTitle', el).textContent = t.today ? '오늘 기록' : `${td.getMonth() + 1}월 ${td.getDate()}일 기록`;
    const vs = (v, p) => v == null || p == null ? '' : `<div class="sub">지난번 대비 <span class="mono b ${v < p ? 'green' : v > p ? 'bad' : ''}">${delta(v - p)}</span></div>`;
    $('#aTiles', el).innerHTML = `
      <div class="card"><div class="label">${w} 달린 랩</div><div class="tile-v mono">${t.all}</div><div class="sub">무효 랩 포함 · 아웃·인 랩 제외</div></div>
      <div class="card"><div class="label">${w} 정상 랩</div><div class="tile-v mono green">${t.clean}</div></div>
      <div class="card"><div class="label">${w} 최고</div><div class="tile-v mono purple">${lap(t.best)}</div>${vs(t.best, pv?.best)}</div>
      <div class="card"><div class="label">빠른 ${t.topN || 5}랩 평균</div><div class="tile-v mono">${lap(t.top5)}</div>${vs(t.top5, pv?.top5)}</div>`;
    if (pv) { const q = dayOf(pv.date); $('#aPrevNote', el).textContent = `지난번에 달린 날 ${q.getMonth() + 1}월 ${q.getDate()}일 (${WD[q.getDay()]}): 최고 ${lap(pv.best)} · 빠른 ${pv.topN}랩 평균 ${lap(pv.top5)}`; }
    else $('#aPrevNote', el).textContent = '이전에 달린 날이 없습니다.';
    const bs = [0, 1, 2].map(i => { const v = t.laps.filter(l => l.valid && l.s[i] != null).map(l => l.s[i]); return v.length ? Math.min(...v) : null; });
    putTable($('#aDayLaps', el), [{ t: '시각' }, { t: '세션' }, { t: '랩' }, { t: '랩타임', r: 1 }, { t: 'S1', r: 1 }, { t: 'S2', r: 1 }, { t: 'S3', r: 1 }, { t: '최고 대비', r: 1 }, { t: '상태' }],
      t.laps.map(l => { const c = lapCells(l, t.best, bs); return { cells: [{ v: l.at.slice(11), cls: 'muted' }, { v: l.session, cls: 'muted' }, ...c] }; }));
    $('#aDayLaps', el).hidden = !t.laps.length; $('#aDayEmpty', el).hidden = !!t.laps.length;
    potFill(el, 'aPot', d.potential, '이날 주행 기록이 있는 정상 랩이 없습니다.');
    // 코너별 꾸준함: 흔들림(±)이 큰 코너부터
    const rows = [...(d.spread || [])].sort((x, y) => y.sd - x.sd), worst = rows.slice(0, 3).map(r => r.n);
    $('#aSpreadNote', el).textContent = d.spreadLaps >= 3
      ? `이날 정상 랩 ${d.spreadLaps}개로, 코너마다 걸린 시간이 랩마다 얼마나 흔들렸는지. 흔들림이 큰 코너가 실수가 잦은 곳입니다.`
      : '이날 주행 기록이 있는 정상 랩이 3개 이상이어야 볼 수 있습니다.';
    putTable($('#aSpread', el), [{ t: '코너' }, { t: '흔들림 (±)', r: 1 }, { t: '평균 − 최고', r: 1 }, { t: '브레이크 시점 흔들림', r: 1 }, { t: '최저 속도 흔들림', r: 1 }],
      rows.map(r => ({ cells: [
        { v: `${r.n}번 코너 · ${r.left ? '좌' : '우'}`, cls: worst.includes(r.n) ? 'b' : 'muted' },
        { v: `±${(r.sd / 1000).toFixed(3)}`, cls: 'mono ' + (worst.includes(r.n) ? 'b orange' : '') },
        { v: `${((r.mean - r.best) / 1000).toFixed(3)}`, cls: 'mono' },
        { v: r.brakeSd == null ? '—' : `±${Math.round(r.brakeSd)} m`, cls: 'mono' },
        { v: `±${r.minSd.toFixed(1)} km/h`, cls: 'mono' },
      ] })));
    $('#aSpread', el).hidden = !rows.length;
    offFill(el, 'aOff', off, d.offtrack, (o, pts) => !o ? '' : pts.length ? `이날 랩이 무효가 된 위치 ${pts.length}번` : '이날 기록된 트랙 이탈이 없습니다.');
  }
  return { el, load, goDate };
})();

// ---------- 설정 ----------
tabs.settings = (() => {
  const el = page('settings', `
    <div class="readonly" id="stRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 설정을 바꾸려면 PC의 랩타임 기록기 창에서 하세요.</div>
    <div class="panel"><h2>기록 파일</h2>
      <div class="note" style="margin:4px 0 12px">랩 기록이 저장되는 SQLite 파일입니다. 클라우드 폴더로 옮기면 여러 PC에서 이어 쓸 수 있습니다.</div>
      <div class="inner mono" id="stDb" style="font-size:13px;word-break:break-all"></div>
      <div class="btns pc" style="margin-top:12px"><button class="btn" data-do="changeDb">변경…</button><button class="btn" data-do="openFolder">폴더 열기</button></div></div>
    <div class="panel gap"><h2>기록과 화면</h2>
      ${opt('saveTraces', '주행 기록 저장', '랩마다 위치별 시간·속도를 함께 저장합니다 (랩당 약 24KB). 비교 탭의 트랙 도미넌스에 필요합니다.')}
      ${opt('alwaysOnTop', '항상 위에 표시', '게임을 창 모드로 띄워 두고 옆에 이 창을 둘 때 편합니다.')}
      ${opt('widget', '타이밍 위젯', '게임 위에 띄우는 중계 화면 스타일 타이밍: 순위·이름·타이어, 현재 랩 시간, 목표 기록(세션 최고), 섹터 색 보라(세션 최고)·초록(직전 랩보다 빠름)·노랑(느림). 게임이 전체 화면이어도 위에 뜹니다 (안 보이면 게임을 창 모드(테두리 없음)로 바꿔 주세요).')}
      ${opt('autoStart', 'Windows 시작 시 자동 실행', '켜 두면 게임을 시작할 때 따로 실행하지 않아도 기록됩니다.')}
      ${opt('pbSound', '개인 최고 갱신 시 알림음', '', '<button class="btn pc" data-do="chime">미리 듣기</button>')}
      ${opt('purpleSound', '퍼플 섹터 알림음', '이번 세션에서 가장 빠른 섹터를 달리면 짧게 울립니다.', '<button class="btn pc" data-do="purple">미리 듣기</button>')}
    </div>
    <div class="panel gap"><h2>휴대폰·태블릿 연결</h2>
      ${opt('dashEnabled', '다른 기기에서 접속 허용', '같은 와이파이의 휴대폰·태블릿에서 레이싱 대시보드(변속 표시등, 기어·속도, 타이어, 델타, 섹터, TC·ABS·BB, 연료, 트랙 지도)와 이 앱 화면을 볼 수 있습니다.')}
      <div class="warn" id="stLanError" hidden></div>
      <div id="stLan" hidden>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">휴대폰 대시보드 (가로로 눕혀 쓰기)</div><div class="url" id="stDash"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stDash">주소 복사</button><button class="btn pc" data-do="openDash">이 PC에서 열어 보기</button></div>
        </div><div class="qr"><img id="stQrDash" alt="대시보드 QR 코드"></div></div></div>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">앱 화면 (태블릿·휴대폰에서 기록·세션·비교 보기)</div><div class="url" id="stApp"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stApp">주소 복사</button><button class="btn pc" data-do="newKey">접속 키 새로 만들기</button></div>
        </div><div class="qr"><img id="stQrApp" alt="앱 화면 QR 코드"></div></div></div>
        <div class="warn" id="stMore" hidden></div>
        <div class="muted" id="stClients" style="font-size:13px;margin-top:10px"></div>
        <div class="filters pc" style="margin-top:14px"><span class="muted">포트</span><input type="number" id="stPort" min="1024" max="65535" style="width:96px"><button class="btn" id="stPortApply">적용</button></div>
        <div class="tips">· 휴대폰과 이 PC가 같은 와이파이(공유기)에 있어야 합니다.<br>
          · 처음 켤 때 Windows 방화벽 창이 뜨면 "개인 네트워크"에 체크하고 "액세스 허용"을 누르세요. (집 와이파이가 공용 네트워크로 잡혀 있으면 공용도 체크)<br>
          · 대시보드: 좌우로 밀면 주행 화면 ↔ 트랙 화면이 바뀝니다. 화면을 한 번 누르면 꺼지지 않게 유지합니다.<br>
          · 안드로이드: 화면을 한 번 누르면 전체 화면이 됩니다.<br>
          · 아이폰·아이패드: Safari 공유 → "홈 화면에 추가"로 열면 앱처럼 주소창 없이 볼 수 있습니다 (Safari 전체 화면은 쓸어올리면 풀립니다).<br>
          · 주소가 바뀌지 않게 하려면: Windows 모바일 핫스팟을 켜고 기기를 그 와이파이에 연결하세요. PC 주소가 항상 192.168.137.1입니다.<br>
          · 다른 기기에서는 보기만 할 수 있습니다 (설정 변경·삭제는 이 PC에서만).</div>
      </div>
    </div>
    <div class="panel gap"><h2>업데이트</h2>
      <div class="opt" style="margin-top:14px"><div><div class="t" id="stVersion"></div><div class="d" id="stUpdate"></div></div><button class="btn pc" id="stUpdateBtn" data-do="update">업데이트 확인</button></div>
      ${opt('autoUpdate', '자동 업데이트', '켜 두면 새 버전을 알아서 받아 설치합니다. 주행 중에는 설치하지 않고, 설치가 끝나면 프로그램이 다시 켜집니다.')}
    </div>
    <div class="panel gap"><h2>정보</h2><div class="opt" style="margin-top:14px"><div class="muted">ACC 공유 메모리</div><div id="stConn"></div></div></div>`, true);

  function opt(name, title, desc, extra = '') {
    return `<div class="opt"><div><div class="t">${title}</div>${desc ? `<div class="d">${desc}</div>` : ''}</div>${extra}
      <label class="switch"><input type="checkbox" data-set="${name}" aria-label="${title}"><span></span></label></div>`;
  }
  $('#stRemote', el).hidden = PC;
  for (const b of $$('.pc', el)) if (!PC) b.hidden = true;
  for (const i of $$('input[data-set]', el)) {
    i.disabled = !PC;
    i.onchange = async () => { await set(i.dataset.set, i.checked); load(); };
  }
  for (const b of $$('[data-do]', el)) b.onclick = async () => { b.disabled = true; await act(b.dataset.do); b.disabled = false; load(); };
  for (const b of $$('[data-copy]', el)) b.onclick = async () => {
    const t = $('#' + b.dataset.copy, el).textContent;
    try { await navigator.clipboard.writeText(t); toast('주소를 복사했습니다.'); }
    catch { if (PC) { await act('copy', { text: t }); toast('주소를 복사했습니다.'); } }
  };
  $('#stPortApply', el).onclick = async () => { await set('port', $('#stPort', el).value); load(); };

  async function load() {
    const s = settings = await api('settings');
    $('#stDb', el).textContent = s.dbPath;
    for (const i of $$('input[data-set]', el)) {
      const v = s[i.dataset.set];
      i.checked = !!v;
      if (i.dataset.set === 'autoStart' && v == null) i.disabled = true;
    }
    const lanErr = $('#stLanError', el); lanErr.hidden = !s.lanError; lanErr.textContent = s.lanError;
    $('#stLan', el).hidden = !s.lan;
    if (s.lan) {
      $('#stDash', el).textContent = s.lan.dash; $('#stApp', el).textContent = s.lan.app;
      $('#stQrDash', el).src = s.lan.qrDash; $('#stQrApp', el).src = s.lan.qrApp;
      const more = $('#stMore', el); more.hidden = !s.lan.more.length; more.innerHTML = s.lan.more.map(esc).join('<br>');
      $('#stClients', el).textContent = s.lan.clients > 0 ? `접속한 기기 ${s.lan.clients}대` : '접속한 기기 없음';
    }
    if (document.activeElement !== $('#stPort', el)) $('#stPort', el).value = s.port;
    $('#stVersion', el).textContent = `현재 버전 ${s.version}`;
    const u = $('#stUpdate', el); u.textContent = s.update.status || '아직 확인하지 않았습니다.'; u.style.color = s.update.available ? C.green : '';
    const ub = $('#stUpdateBtn', el);
    ub.textContent = s.update.available ? `${s.update.available}으로 업데이트` : '업데이트 확인';
    ub.classList.toggle('primary', !!s.update.available); ub.disabled = s.update.busy;
    tick();
    requestAnimationFrame(() => requestAnimationFrame(() => el.classList.add('anim')));   // 처음 채울 때는 스위치가 움직이지 않게
  }
  function tick() {
    const c = $('#stConn', el), st = live.state;
    c.textContent = ({ wait: '연결 안 됨 (ACC 대기 중)', menu: '연결됨 · 메뉴', replay: '연결됨 · 리플레이', pause: '연결됨 · 일시정지', live: '연결됨 · 주행 중', off: 'PC 프로그램과 연결 끊김' })[st] || '';
    c.style.color = st === 'wait' || st === 'off' ? C.muted : C.green;
  }
  return { el, load, tick };
})();

// ---------- 실시간 ----------
function setStatus() {
  const [t, dot, bg, border] = ({
    live: ['ACC 연결됨 · 주행 중', '#3FB97A', '#142019', '#2E3A33'],
    pause: ['ACC 연결됨 · 일시정지', '#E0B84C', '#1F1C13', '#3A3527'],
    menu: ['ACC 연결됨 · 메뉴에서 대기 중', '#4C9AFF', '#141B24', '#2A3442'],
    replay: ['ACC 연결됨 · 리플레이', '#4C9AFF', '#141B24', '#2A3442'],
    off: ['PC 연결 끊김', '#F0A6A6', '#241A1B', '#4A2F33'],
  })[live.state] || ['ACC 대기 중', '#8A9099', '#1B1F24', '#333941'];
  const p = $('#status');
  $('span', p).textContent = t; $('i', p).style.background = dot; p.style.background = bg; p.style.borderColor = border; p.title = t;
  $('#widgetBtn').classList.toggle('on', !!live.widget);
}
let lastState = null;
function onLive() {
  if (live.state !== lastState) { lastState = live.state; setStatus(); }
  $('#widgetBtn').classList.toggle('on', !!live.widget);
  if (current === 'drive') tabs.drive.tick();
  if (current === 'settings') tabs.settings.tick();
}
function connect() {
  const es = new EventSource(`/api/live?k=${encodeURIComponent(KEY)}`);
  es.onmessage = e => { live = JSON.parse(e.data); onLive(); };
  es.addEventListener('changed', () => markStale());
  es.onopen = () => { if (lastState === 'off') markStale(); };
  es.onerror = () => {
    if (live.state !== 'off') { live = { state: 'off' }; onLive(); }
    if (es.readyState === EventSource.CLOSED) setTimeout(connect, 3000);
  };
}

// ---------- 전체 화면 (태블릿·휴대폰) ----------
function canFullscreen() { const d = document.documentElement; return !PC && !STANDALONE && !!(d.requestFullscreen || d.webkitRequestFullscreen); }
function goFullscreen() {
  const d = document.documentElement;
  if (document.fullscreenElement || document.webkitFullscreenElement) return;
  try { (d.requestFullscreen ? d.requestFullscreen({ navigationUI: 'hide' }) : d.webkitRequestFullscreen())?.catch?.(() => { }); } catch { }
}
function setupFullscreen() {
  const isFs = () => !!(document.fullscreenElement || document.webkitFullscreenElement);
  // 전체 화면이 아닐 때만 다시 켜는 버튼을 보여 준다 (실수로 빠져나왔을 때)
  const fsBtn = $('#fsBtn');
  const mark = () => {
    fsBtn.hidden = !canFullscreen() || isFs();
    if (IOS) document.body.classList.toggle('fs-ios', isFs());
  };
  fsBtn.onclick = goFullscreen;
  document.addEventListener('fullscreenchange', mark);
  document.addEventListener('webkitfullscreenchange', mark);
  mark();
  if (canFullscreen() && matchMedia('(pointer: coarse)').matches) {
    // 첫 터치에서 한 번 전체 화면으로 (브라우저는 사용자 동작이 있어야 전체 화면을 허락한다)
    document.addEventListener('click', e => { if (!e.target.closest('#fsBtn')) goFullscreen(); }, { once: true, capture: true });
  }
  // 아이폰·아이패드: Safari 전체 화면은 쓸어올리면 풀리므로, 홈 화면에 추가해 앱처럼 쓰도록 한 번 안내한다
  if (IOS && !STANDALONE && !localStorage.getItem('homeHintDone')) {
    const h = $('#hint');
    h.innerHTML = '<div>앱처럼 쓰려면: Safari 공유 버튼(□↑) → <b>홈 화면에 추가</b> → 홈 화면의 아이콘으로 여세요. 주소창 없이 열리고 쓸어올려도 풀리지 않습니다.' +
      '<br><span class="dim">PC 주소가 바뀌면 아이콘을 다시 추가해야 합니다. PC 모바일 핫스팟으로 연결하면 주소가 192.168.137.1로 고정됩니다.</span></div><button class="btn">닫기</button>';
    h.hidden = false;
    $('button', h).onclick = () => { h.hidden = true; localStorage.setItem('homeHintDone', '1'); };
  }
}

// ---------- 시작 ----------
for (const b of $$('#tabs button')) b.onclick = () => show(b.dataset.tab);
$('#gearBtn').onclick = () => show('settings');
const wb = $('#widgetBtn');
wb.hidden = !PC;
wb.onclick = async () => { await set('widget', !live.widget); };
if (!KEY) main.innerHTML = '<div class="page"><div class="panel">접속 키가 없습니다. PC의 랩타임 기록기 설정에 있는 주소나 QR 코드로 접속하세요.</div></div>';
else {
  setStatus();
  connect();
  const names = ['drive', 'records', 'sessions', 'compare', 'analysis', 'settings'];
  const first = Q.get('tab') || (!PC && localStorage.getItem('appTab'));
  show(names.includes(first) ? first : 'drive');
  setupFullscreen();
}
