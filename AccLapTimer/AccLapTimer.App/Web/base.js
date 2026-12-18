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
// 트랙을 벗어난 뒤 완주하지 않고 다시 시작한 랩: 시간은 없고 했다는 표시만
function abortCells(a) {
  return [
    { v: a.lap, cls: 'dim' },
    { v: '기록 없음', cls: 'muted' },
    { v: '—', cls: 'muted' }, { v: '—', cls: 'muted' }, { v: '—', cls: 'muted' },
    { v: '—', cls: 'muted' },
    { v: '무효 · 다시 시작', cls: 'bad' },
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

// ---------- 화면 틀 ----------
const main = $('#main');
const tabs = {};
let current = null;
let live = { state: 'wait' };
let settings = null;

function show(name) {
  for (const b of $$('#tabs button')) b.classList.toggle('on', b.dataset.tab === name);
  // 좁은 화면에서 탭 줄이 넘치면 고른 탭이 다 보이게 탭 줄만 옆으로 민다
  requestAnimationFrame(() => {
    const nav = $('#tabs'), b = $('#tabs button.on'); if (!b) return;
    if (b.offsetLeft < nav.scrollLeft) nav.scrollLeft = b.offsetLeft;
    else if (b.offsetLeft + b.offsetWidth > nav.scrollLeft + nav.clientWidth) nav.scrollLeft = b.offsetLeft + b.offsetWidth - nav.clientWidth;
  });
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

// ---------- 서킷·차량 조합 ----------
let combos = null;
async function loadCombos() { combos = await api('combos'); return combos; }
// 원래 아세토코르사(AC1) 차·서킷: id가 "ac:"로 시작한다. 보이는 이름은 PC 프로그램이 게임 폴더에서 읽어 둔 것 (/api/names).
let NAMES = {};
async function loadNames() { try { NAMES = await api('names') || {}; } catch { } }
const isAc = id => typeof id === 'string' && id.startsWith('ac:');
// AC1 기본 서킷: 도감에 같은 서킷이 있으면 그 한국어 이름과 코너 이름을 쓴다
const AC_WIKI = { monza: 'monza', spa: 'spa', imola: 'imola', ks_silverstone: 'silverstone', ks_brands_hatch: 'brands_hatch', ks_barcelona: 'barcelona',
  ks_nurburgring: 'nurburgring', ks_laguna_seca: 'laguna_seca', ks_red_bull_ring: 'red_bull_ring', ks_zandvoort: 'zandvoort' };
const AC_KO = { mugello: '무겔로', magione: '마조네', ks_vallelunga: '발레룽가', ks_nordschleife: '뉘르부르크링 노르트슐라이페', ks_black_cat_county: '블랙 캣 카운티',
  ks_highlands: '하이랜즈', 'trento-bondone': '트렌토-본도네', ks_drag: '드래그 스트립', drift: '드리프트 코스', ks_monza66: '몬차 1966' };
const acParts = id => { const [base, config = ''] = id.slice(3).split('/'); return { base, config }; };
const prettyId = s => { s = s.replace(/^ks_/, '').replace(/^layout_/, '').replace(/[_-]+/g, ' ').trim(); return s.length <= 3 ? s.toUpperCase() : s[0].toUpperCase() + s.slice(1); };
/** 코너 이름을 빌려 올 도감 서킷 (AC1은 레이아웃이 도감과 같을 때만). */
function wikiId(id) {
  if (!isAc(id)) return id;
  const { base, config } = acParts(id);
  return AC_WIKI[base] && (config === '' || /^(layout_)?gp$/.test(config)) ? AC_WIKI[base] : null;
}
// 화면에 보이는 이름: 도감(wiki-tracks.js, wiki-cars.js)의 한국어 이름을 쓰고, 도감에 없으면 원래 이름 그대로.
function trackKo(id, en) {
  if (isAc(id)) {
    const { base, config } = acParts(id);
    const ko = (AC_WIKI[base] && typeof WIKI !== 'undefined' && WIKI[AC_WIKI[base]]?.ko) || AC_KO[base];
    if (!ko) return NAMES[id] || en || prettyId(base);
    const lay = config && prettyId(config) !== prettyId(base) ? prettyId(config) : '';
    return lay ? `${ko} · ${lay}` : ko;
  }
  return (typeof WIKI !== 'undefined' && WIKI[id]?.ko) || en || id;
}
const carVers = k => CARS[k].ver ?? [[k, '']];
function carName(id) {
  if (isAc(id)) return NAMES[id] || prettyId(id.slice(3));
  if (typeof CARS === 'undefined') return id;
  for (const k in CARS) { const v = carVers(k).find(a => a[0] === id); if (v) return CARS[k].ko + (v[1] ? ` · ${v[1]}` : ''); }
  return id;
}
/**
 * 앱이 주행 기록에서 찾은 코너(번호 n · 한 바퀴 중 위치 f · 좌우)에 도감의 코너 이름을 붙인다.
 * 위치가 가깝고(한 바퀴의 2.5% 안) 방향이 같은 도감 코너를 가까운 것부터 하나씩 짝짓는다.
 * 도감에서 이름 없이 번호로만 부르는 코너는 이름을 붙이지 않는다. 돌려주는 값: Map(n → 이름).
 */
function cornerNames(track, list) {
  const w = wikiId(track), t = w && typeof WIKI !== 'undefined' && WIKI[w], out = new Map();
  if (!t || !list?.length) return out;
  const pairs = [];
  for (const c of list) for (const k of t.corners) {
    if (k.left !== c.left) continue;
    const g = Math.abs(k.apex / 1000 - c.f), d = Math.min(g, 1 - g);
    if (d <= 0.025) pairs.push({ c, k, d });
  }
  const usedC = new Set(), usedK = new Set();
  for (const p of pairs.sort((a, b) => a.d - b.d)) {
    if (usedC.has(p.c.n) || usedK.has(p.k.n)) continue;
    usedC.add(p.c.n); usedK.add(p.k.n);
    if (!/^\d+번 코너$/.test(p.k.name)) out.set(p.c.n, p.k.name);
  }
  return out;
}
/** 지도 데이터(코너 + 주행 기록 점)로 코너 이름표: 같은 데이터는 한 번만 계산한다. */
const _cnCache = new WeakMap();
function namesOf(d) {
  if (!d?.corners) return new Map();
  if (!_cnCache.has(d)) {
    const N = d.ta?.x?.length || 1000;
    _cnCache.set(d, cornerNames(d.circuit?.id, d.corners.map(k => ({ n: k.n, f: k.apex / N, left: k.left }))));
  }
  return _cnCache.get(d);
}
/** "3번 코너" 또는 이름이 있으면 "3번 코너 (쿠르바 그란데)". names = Map(n → 이름). */
const cornerLabel = (n, names) => names?.get(n) ? `${n}번 코너 (${names.get(n)})` : `${n}번 코너`;

function carCls(id) {
  if (isAc(id)) return '';
  if (typeof CARS === 'undefined') return '';
  for (const k in CARS) if (carVers(k).some(a => a[0] === id)) return CARS[k].cls;
  return '';
}
/**
 * 서킷 · 차량 두 칸 (전체 기록 · 하루 · 비교 탭).
 * 서킷 칸은 최근에 달린 서킷부터, 차량 칸은 그 서킷에서 타 본 차만 최근에 탄 차부터 (combos.list가 최근 순).
 * 서킷을 바꾸면 그 서킷에서 마지막으로 탄 차가 골라진다. allLabel을 주면 차량 칸 맨 위에 "전체" 칸이 생긴다.
 * onPick(조합, 전체인지): 전체일 때 조합은 그 서킷에서 마지막으로 탄 차 (다른 탭이 따라가도록).
 */
function comboPicker(tSel, cSel, onPick, allLabel) {
  const list = () => combos?.list || [];
  let all = false;
  function fillCars(track, i) {
    const items = list().map((c, k) => ({ c, k })).filter(x => x.c.track === track)
      .map(x => ({ value: x.k, text: carName(x.c.car) + (x.c.best != null ? ` · ${lap(x.c.best)}` : '') }));
    if (allLabel) items.unshift({ value: 'all', text: allLabel });
    fillSelect(cSel, items, all ? 'all' : i);
  }
  /** 칸을 채운다. keepAll이 아니면 "전체"를 풀고 차 하나로 (다른 탭에서 서킷·차량을 바꿔 들어왔을 때). */
  function set(i, keepAll) {
    if (!keepAll) all = false;
    const c = list()[i];
    if (!c) { tSel.innerHTML = cSel.innerHTML = ''; return null; }
    const seen = new Set();
    const tracks = list().filter(x => !seen.has(x.track) && seen.add(x.track))
      .map(x => ({ value: x.track, text: trackKo(x.track, x.label.split(' · ')[0]), ac: isAc(x.track) }));
    // 두 게임 기록이 다 있으면 서킷을 게임별로 묶는다
    if (tracks.some(t => t.ac) && tracks.some(t => !t.ac)) {
      const opts = g => g.map(o => `<option value="${esc(o.value)}">${esc(o.text)}</option>`).join('');
      tSel.innerHTML = `<optgroup label="ACC">${opts(tracks.filter(t => !t.ac))}</optgroup><optgroup label="아세토코르사">${opts(tracks.filter(t => t.ac))}</optgroup>`;
      tSel.value = c.track;
    } else fillSelect(tSel, tracks, c.track);
    fillCars(c.track, i);
    return c;
  }
  tSel.onchange = () => {
    const i = list().findIndex(c => c.track === tSel.value);
    fillCars(tSel.value, i);
    onPick(list()[i], all);
  };
  cSel.onchange = () => {
    all = cSel.value === 'all';
    onPick(all ? list().find(c => c.track === tSel.value) : list()[+cSel.value], all);
  };
  /** 차 하나를 고른다 ("전체"에서 표의 행을 눌렀을 때). */
  function pick(i) { all = false; const c = set(i); if (c) onPick(c, false); }
  return { set, pick, get all() { return all; } };
}
function findCombo(track, car) { return (combos?.list || []).findIndex(c => c.track === track && c.car === car); }

// 지금 고른 서킷·차량: 전체 기록·하루·비교 탭이 같이 쓴다. 주행을 시작하면 그 서킷·차량으로 바뀐다 (main.js).
let chosen = (() => { try { return JSON.parse(localStorage.getItem('combo')); } catch { return null; } })();
function chosenIndex() { const i = chosen ? findCombo(chosen.track, chosen.car) : -1; return i < 0 ? 0 : i; }
function choose(c) {
  if (!c || (chosen && chosen.track === c.track && chosen.car === c.car)) return false;
  chosen = { track: c.track, car: c.car };
  localStorage.setItem('combo', JSON.stringify(chosen));
  for (const [n, t] of Object.entries(tabs)) if (n !== current && t.combo) t.stale = true;
  return true;
}
// "2026-12-14 21:15" → "오후 9:15"
function hm(at) { const h = +at.slice(11, 13); return `${h < 12 ? '오전' : '오후'} ${h % 12 || 12}:${at.slice(14, 16)}`; }
