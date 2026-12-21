'use strict';
// 캔버스 그림: 트랙 지도, 주행 데이터, 랩타임 추이, 성장 기록, 트랙 이탈 지도, 달력, 여러 탭이 같이 쓰는 칸.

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
    let [fn, fo, ff] = this.headerFonts();
    const lines = { name: trackKo(d.circuit.id, d.circuit.name), official: d.circuit.official, facts: facts.join('  ·  ') };
    const room = this.btnRect(0)[0] - 10;   // 긴 정식 이름이 확대 버튼 밑으로 들어가지 않게
    while (fo > 8 && measure(c, lines.official, fo) > room) fo -= 0.5;
    const w = Math.max(measure(c, lines.name, fn, true), measure(c, lines.official, fo), measure(c, lines.facts, ff));
    const top = Math.ceil(fn * 0.2);
    const h = top + fn * 1.3 + 2 + (lines.official ? fo * 1.35 : 0) + 4 + ff * 1.35;
    return { ...lines, w, h, fn, fo, ff, top };
  }
  /** 맨 아래 조작 안내 글. */
  hint() {
    const touch = matchMedia('(pointer: coarse)').matches;
    return (this.zoom > 1 ? `×${this.zoom.toFixed(1)}   ·   ` : '') + (touch ? '＋ − 버튼: 확대 · 끌기: 이동 · 두 번 탭: 원래 크기' : '오른쪽 위 ＋ − 버튼: 확대 · 끌기: 이동 · 두 번 클릭: 원래 크기');
  }
  layout(c) {
    this.fit(c, 0);
    // 길이 머리글이나 확대 버튼과 겹치면 그 아래에만 그린다
    {
      const hd = this.header(c), [bx, by, , bh] = this.btnRect(0), t = this.tf;
      const a = this.d.ta, hit = a.x.some((x, i) => {
        const px = t.ox + x * t.s + t.shift, py = t.oy + a.z[i] * t.s;
        return (hd && px < hd.w + 16 && py < hd.h + 8) || (px > bx - 10 && py < by + bh + 10);
      });
      if (hit) this.fit(c, Math.max(hd?.h ?? 0, by + bh) + 12);
    }
    if (this.zoom !== 1 || this.off[0] || this.off[1])
      this.pts = this.pts.map(p => [p[0] * this.zoom + this.off[0], p[1] * this.zoom + this.off[1]]);
  }
  /** 길 전체가 화면에 들어오게 맞춘다. top: 위쪽에 비워 둘 높이. */
  fit(c, top) {
    const a = this.d.ta, W = this.W, H = this.H;
    const minX = Math.min(...a.x), maxX = Math.max(...a.x), minZ = Math.min(...a.z), maxZ = Math.max(...a.z);
    const P = W < 560 ? 14 : 28;
    const w = Math.max(10, W - P * 2), h = Math.max(10, H - top - P - 40);   // 아래 40px는 안내문과 번호 자리
    const s = Math.min(w / Math.max(1, maxX - minX), h / Math.max(1, maxZ - minZ));
    // 북쪽이 위: 게임 좌표는 x가 동쪽, z가 남쪽으로 커진다 (몬차를 공개 지도와 맞춰 확인)
    const ox = P + (w - (maxX - minX) * s) / 2 - minX * s, oy = top + P + (h - (maxZ - minZ) * s) / 2 - minZ * s;
    this.pts = a.x.map((x, i) => [ox + x * s, oy + a.z[i] * s]);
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
  }
  place(x, z) { const t = this.tf; return [(t.ox + x * t.s + t.shift) * this.zoom + this.off[0], (t.oy + z * t.s) * this.zoom + this.off[1]]; }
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
    text(c, this.hint(), w - 2, h - 16, 11, C.dim, { align: 'right' });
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
    // 지도 밖, 머리글(서킷 이름), 확대 버튼, 안내문 자리에는 번호를 두지 않는다
    const hd = this.header(c), [bx] = this.btnRect(0), hw = measure(c, this.hint(), 11);
    const blocked = q => q[0] < 8 || q[0] > this.W - 8 || q[1] < 8 || q[1] > this.H - 8 || (q[1] > this.H - 26 && q[0] > this.W - hw - 12)
      || (hd && q[0] < hd.w + 12 && q[1] < hd.h + 10) || (q[0] > bx - 12 && q[1] < 44);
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
    const label = cornerLabel(k.n, namesOf(this.d)), tw = measure(c, label, 14, true), th = 19;
    let bx = a[0] - tw / 2 - 8, by = a[1] - 26 - th - 12;
    if (by < 0) by = a[1] + 32;
    roundRect(c, bx, by, tw + 16, th + 6, 4, C.ink);
    text(c, label, bx + 8, by + 4, 14, C.panel, { bold: true });
  }
  drawHeader(c) {
    const hd = this.header(c); if (!hd) return;
    // 한글 큰 글씨는 위쪽이 글자 상자보다 조금 높이 올라가 캔버스 맨 위에서 잘리므로 조금 내려 그린다
    const top = hd.top;
    text(c, hd.name, 0, top, hd.fn, C.ink, { bold: true, halo: 4 });
    let y = top + hd.fn * 1.3 + 2;
    if (hd.official) { text(c, hd.official, 1, y, hd.fo, C.muted, { halo: 4 }); y += hd.fo * 1.35; }
    y += 4;
    text(c, hd.facts, 1, y, hd.ff, C.dim, { halo: 4 });
  }
  drawTip(c, i, w, h) {
    const p = this.pts[i], d = this.d, k = this.miniAt(i), dd = d.dom.delta[k];
    c.fillStyle = C.ink; c.strokeStyle = C.panel; c.lineWidth = 2; c.beginPath(); c.arc(p[0], p[1], 5, 0, Math.PI * 2); c.fill(); c.stroke();
    const corner = this.cornerAt(i);
    tipBox(c, [
      { s: corner ? `${cornerLabel(corner.n, namesOf(d))} · 구간 ${k + 1} / ${d.dom.mini}` : `구간 ${k + 1} / ${d.dom.mini} · 진행 ${Math.round(i * 100 / this.pts.length)}%`, size: 12, color: C.muted },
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
      if (k === 1) title = `${this.full ? title : '시간 차이 (이 구간 시작부터)'} · 아래 = 랩 A가 앞섬`;   // 설명을 제목 칸에 넣어 선과 겹치지 않게
      const L = this.lane(k), tw = measure(c, title, 11);
      c.fillStyle = C.panel; c.fillRect(L.l + 4, L.t + 2, tw + 8, 15);
      text(c, title, L.l + 8, L.t + 3, 11, C.muted);
    });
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
    const where = (this.d.lengthM > 0 ? `${Math.round(this.d.lengthM * i / (n - 1))} m` : `${Math.round(i * 100 / n)}%`) + (corner ? ` · ${cornerLabel(corner.n, namesOf(this.d))}` : '');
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
    // 세로 범위: 유효 랩 기준 (피트 랩처럼 훨씬 느린 랩은 가장자리에 붙인다)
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
    text(c, '↑ 위로 갈수록 빠름', P.l, P.t + P.h + 8, 11, C.dim, { halo: 4 });
    // 세션 경계
    let lastRight = -Infinity;
    c.setLineDash([3, 3]);
    L.forEach((l, i) => {
      if (i > 0 && l.sessionId === L[i - 1].sessionId) return;
      const x = i === 0 ? P.l : (this.X(i - 1) + this.X(i)) / 2;
      if (i > 0) { c.strokeStyle = C.line; c.beginPath(); c.moveTo(x, P.t - 6); c.lineTo(x, P.t + P.h); c.stroke(); }
      const lbl = this.timeLabels ? `${hm(l.at)} ${l.session}` : `${l.at.slice(5, 10)} ${l.session}`, tw = measure(c, lbl, 11);
      if (x + 4 > lastRight && x + 4 + tw < w) { text(c, lbl, x + 4, P.t - 22, 11, C.muted); lastRight = x + 4 + tw + 8; }
    });
    c.setLineDash([]);
    const clean = L.filter(l => l.clean);
    if (clean.length) {
      const pb = Math.min(...clean.map(l => l.ms)), y = this.Y(pb);
      c.setLineDash([4, 3]); c.strokeStyle = C.purple; c.lineWidth = 1.5; c.beginPath(); c.moveTo(P.l, y); c.lineTo(P.l + P.w, y); c.stroke(); c.setLineDash([]);
      text(c, `${this.bestLabel || '개인 최고'} ${lap(pb)}`, P.l + P.w, y - 16, 11, C.purpleInk, { align: 'right', halo: 4 });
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
    if (!n) { text(c, '유효 랩 기록이 아직 없습니다.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' }); return; }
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
        { s: `${d.date} · 유효 랩 ${d.laps}개`, size: 12, color: C.muted },
        { s: `최고        ${lap(d.best)}`, size: 13, color: C.purpleInk, mono: true },
        { s: `빠른 ${d.topN}랩 평균 ${lap(d.top5)}`, size: 13, color: C.blue, mono: true },
      ];
      if (prev) lines.push({ s: `지난번 대비 최고 ${delta(d.best - prev.best)} · 평균 ${delta(d.top5 - prev.top5)}`, size: 12, color: C.ink });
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
      text(c, '주행 기록이 있는 유효 랩이 있어야 지도를 그릴 수 있습니다.', w / 2, h / 2 - 8, 13, C.dim, { align: 'center' });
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
    text(c, this.hint(), w - 2, h - 16, 11, C.dim, { align: 'right' });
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
      { s: corner ? `${cornerLabel(corner.n, namesOf(this.d))} · ${corner.left ? '좌' : '우'}` : `진행 ${Math.round(i * 100 / this.pts.length)}%`, size: 12, color: C.muted },
      { s: `속도 ${Math.round(this.d.ta.speed[i])} km/h (가장 빠른 랩)`, size: 13, color: C.ink, mono: true },
      ...(corner ? [{ s: cnt ? `이 코너 트랙 이탈 ${cnt}번` : '이 코너 트랙 이탈 없음', size: 12, color: cnt ? '#EF4444' : C.dim }] : []),
    ], p[0], p[1], w, h);
  }
}

/** 코너 줄을 눌렀을 때: 그 지도로 화면을 옮기고 코너를 깜빡인다. */
function goCorner(map, n) {
  map.cv.scrollIntoView({ behavior: 'smooth', block: 'center' });
  setTimeout(() => map.flashCorner(n), 250);
}

// ---------- 이론 최고까지 · 코너별 꾸준함 · 트랙 이탈 (전체 기록 탭과 하루 탭이 같이 쓴다) ----------
const potHtml = (id, note) => `
      <div class="panel gap">
        <h2>코너별로 줄일 수 있는 시간</h2>
        <div class="note">${note}</div>
        <div class="row cols3 tiles3 gap" id="${id}Tiles"></div>
        <div id="${id}Tbl"></div><div class="empty" id="${id}Empty" hidden></div>
      </div>`;
function potFill(el, id, p, empty, map) {
  $(`#${id}Empty`, el).hidden = !!p; $(`#${id}Tbl`, el).hidden = !p; $(`#${id}Tiles`, el).hidden = !p;
  $(`#${id}Empty`, el).textContent = empty;
  if (!p) return;
  $(`#${id}Tiles`, el).innerHTML = `
    <div class="card"><div class="label">가장 빠른 랩</div><div class="tile-v purple">${lap(p.best.ms)}</div><div class="sub">${esc(p.best.when)} · 랩 ${p.best.lap}</div></div>
    <div class="card"><div class="label">코너 최고를 모으면</div><div class="tile-v green">−${(p.total / 1000).toFixed(3)}</div><div class="sub">코너 구간만</div></div>
    <div class="card"><div class="label">이론 최고 (미니 섹터 25개 합)</div><div class="tile-v">${lap(p.ideal)}</div><div class="sub">유효 랩 ${p.laps}개</div></div>`;
  putTable($(`#${id}Tbl`, el), [{ t: '코너' }, { t: '가장 빠른 랩에서', r: 1 }, { t: '그 코너 최고', r: 1 }, { t: '줄일 수 있는 시간', r: 1 }, { t: '최고를 낸 랩' }],
    [...p.items].sort((x, y) => x.n - y.n).map(g => ({ n: g.n, cells: [
      { v: `${cornerLabel(g.n, namesOf(map.d))} · ${g.left ? '좌' : '우'}`, cls: 'muted' }, { v: (g.mine / 1000).toFixed(3), cls: 'mono' }, { v: (g.top / 1000).toFixed(3), cls: 'mono' },
      g.gain >= 5 ? { v: `−${(g.gain / 1000).toFixed(3)}`, cls: 'mono b green' } : { v: '—', cls: 'muted' },
      { v: g.gain < 5 ? '가장 빠른 랩' : g.from ? `${g.from.when} · 랩 ${g.from.lap}` : '—', cls: 'muted' }] })), row => goCorner(map, row.n));
}
const offHtml = id => `
      <div class="panel gap">
        <h2>코너별 무효 분석</h2>
        <div class="note" id="${id}Note"></div>
        <canvas class="offmap" id="${id}Map" style="margin-top:24px"></canvas><div class="offtable" id="${id}Tbl"></div>
      </div>`;
function offFill(el, id, map, o, note) {
  map.set(o);
  const pts = o?.points || [];
  $(`#${id}Note`, el).textContent = note(o, pts);
  const list = o?.why || [];
  const why = w => w.reasons.length ? { v: w.reasons.join(' · '), cls: 'wrapcell' }
    : { v: !w.ns.length ? '—' : w.traced < 3 ? '비교할 무효 랩이 아직 적음' : !o.enoughValid ? '비교할 유효 랩이 아직 적음' : '뚜렷한 차이 없음 (라인 차이일 수 있음)', cls: 'wrapcell dim' };
  putTable($(`#${id}Tbl`, el), [{ t: '코너' }, { t: '무효', r: 1 }, { t: '유효 랩과 다른 점' }, { t: '벗어난 곳' }],
    list.map(w => ({ n: w.ns[0], cells: [{ v: !w.ns.length ? '직선 · 기타' : cornersLabel(w.ns, namesOf(o)), cls: 'wrapcell' },
      { h: `<b>${w.count}</b><span class="u">번</span> <span class="muted">${Math.round(w.count / pts.length * 100)}%</span>`, cls: 'mono' }, why(w), { v: w.where || '—', cls: 'muted' }] })),
    row => { if (row.n != null) goCorner(map, row.n); });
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
      const on = x && (x.laps || x.aborts);   // 다시 시작한 랩만 있는 날도 달린 날
      const bg = on ? `background:rgba(76,154,255,${(0.16 + 0.5 * x.laps / max).toFixed(2)})` : '';
      const cls = [key === this.sel ? 'sel' : '', key === today ? 'today' : '', on ? 'run' : ''].join(' ');
      cells += `<button class="${cls}" data-d="${key}" style="${bg}" ${key > today ? 'disabled' : ''}><b>${d}</b><small>${x?.laps ? x.laps + '랩' : on ? '재시작' : ''}</small></button>`;
    }
    const nextOff = new Date(m.getFullYear(), m.getMonth() + 1, 1) > new Date();
    this.host.innerHTML = `
      <div class="cal-head"><button class="btn sm" data-m="-1" title="이전 달">◀</button><span>${m.getFullYear()}년 ${m.getMonth() + 1}월</span><button class="btn sm" data-m="1" title="다음 달" ${nextOff ? 'disabled' : ''}>▶</button></div>
      <div class="cal-grid">${[...WD].map((w, i) => `<em class="${i === 0 ? 'sun' : ''}">${w}</em>`).join('')}${cells}</div>`;
  }
}
