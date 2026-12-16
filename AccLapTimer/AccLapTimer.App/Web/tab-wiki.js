'use strict';
// ---------- 도감 ----------
// 서킷을 카드로 늘어놓고, 누르면 그 서킷 문서를 보여 준다. 지도는 비교·하루 탭과 같은 그리기 코드를 쓴다.
class WikiMap extends OffMap {
  constructor(cv) {
    super(cv);
    this.onCorner = null;
    let from = null;
    cv.addEventListener('pointerdown', e => { from = this.pos(e); });
    cv.addEventListener('click', e => {
      const p = this.pos(e);
      if (!this.pts.length || this.buttonAt(p) != null || (from && Math.hypot(p[0] - from[0], p[1] - from[1]) > 6)) return;
      let best = null, bd = 46;   // 코너 번호는 코너에서 최대 44px 떨어져 있다
      for (const k of this.d.corners) { const q = this.pts[k.apex], d = Math.hypot(q[0] - p[0], q[1] - p[1]); if (d < bd) { bd = d; best = k; } }
      if (best) this.onCorner?.(best.n);
    });
  }
  drawTip(c, i, w, h) {
    const p = this.pts[i], k = this.cornerAt(i);
    c.fillStyle = C.ink; c.strokeStyle = C.panel; c.lineWidth = 2; c.beginPath(); c.arc(p[0], p[1], 5, 0, Math.PI * 2); c.fill(); c.stroke();
    tipBox(c, k ? [{ s: k.name === `${k.n}번 코너` ? (k.left ? '좌' : '우') : `${k.n}번 코너 · ${k.left ? '좌' : '우'}`, size: 12, color: C.muted }, { s: k.name, size: 14, color: C.ink, bold: true }]
      : [{ s: `출발선에서 ${(i * this.d.lengthM / this.pts.length / 1000).toFixed(2)} km`, size: 12, color: C.muted }], p[0], p[1], w, h);
  }
}

tabs.wiki = (() => {
  const el = page('wiki', `
    <div id="wList">
      <div class="adate">서킷 도감</div>
      <div class="wcards" id="wCards"></div>
    </div>
    <div id="wDoc" hidden>
      <button class="btn sm" id="wBack">◀ 목록</button>
      <div class="adate" style="margin-top:14px"><span id="wTitle"></span><span class="wd" id="wSub"></span></div>
      <div class="row wtop">
        <div class="panel"><p class="wlead" id="wOne"></p><div class="wtext" id="wIntro"></div></div>
        <div class="panel"><h2>개요</h2><div id="wInfo"></div></div>
      </div>
      <div class="panel gap">
        <div class="head"><h2>트랙 지도</h2><span class="note" style="margin:0">지도의 코너나 아래 표의 행을 누르면 그 코너 설명이 나옵니다.</span></div>
        <canvas class="offmap" id="wMap" style="margin-top:24px"></canvas>
        <div class="inner wcorner" id="wCorner"></div>
      </div>
      <div class="panel gap"><h2>코너</h2><div id="wCorners"></div></div>
      <div class="panel gap"><h2>내 기록</h2><div id="wMine"></div></div>
      <div id="wSecs"></div>
      <div class="note" style="margin-top:16px">트랙 모양: © OpenStreetMap 기여자 (ODbL), f1-circuits (MIT). 글은 위키백과 등의 자료로 사실을 확인해 새로 썼습니다.</div>
    </div>`);
  const map = new WikiMap($('#wMap', el));
  let id = null, sel = 1;
  const rich = s => esc(s).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>');
  const paras = a => a.map(s => `<p>${rich(s)}</p>`).join('');

  /** 카드에 넣는 작은 트랙 모양. */
  function shape(t) {
    const x = t.x, y = t.z, x0 = Math.min(...x), y0 = Math.min(...y);
    const w = Math.max(...x) - x0, h = Math.max(...y) - y0, k = Math.min(200 / w, 110 / h), ox = (220 - w * k) / 2, oy = (130 - h * k) / 2;
    const pts = x.filter((_, i) => i % 4 === 0).map((v, i) => `${((v - x0) * k + ox).toFixed(1)},${((y[i * 4] - y0) * k + oy).toFixed(1)}`).join(' ');
    return `<svg viewBox="0 0 220 130"><polygon points="${pts}" fill="none" stroke="#E8EAED" stroke-width="2.6" stroke-linejoin="round"/></svg>`;
  }
  function list() {
    $('#wList', el).hidden = false; $('#wDoc', el).hidden = true; id = null;
    $('#wCards', el).innerHTML = Object.values(WIKI).sort((a, b) => a.name.localeCompare(b.name)).map(t => {
      const run = combos.list.some(c => c.track === t.id);
      return `<button class="card wcard" data-id="${t.id}">${shape(t)}<b>${esc(t.ko)}</b><span>${esc(t.country)} · ${t.km.toFixed(2)} km · 코너 ${t.corners.length}개</span>
        <small class="${run ? 'green' : 'dim'}">${run ? '달린 서킷' : '아직 안 달림'}</small></button>`;
    }).join('');
  }
  function pick(n, move) {
    const t = WIKI[id], k = t.corners.find(c => c.n === n); if (!k) return;
    sel = n;
    $('#wCorner', el).innerHTML = `<div class="head"><div><b class="wcn">${k.name === `${n}번 코너` ? '' : `${n}번 코너 · `}${esc(k.name)}</b> <span class="muted">${esc(k.orig)} · ${k.left ? '좌' : '우'}</span></div>
      <div class="btns"><button class="btn sm" data-d="-1" title="이전 코너">◀</button><button class="btn sm" data-d="1" title="다음 코너">▶</button></div></div>
      <p>${esc(k.about)}</p><p><span class="chip">공략</span> ${esc(k.tip)}</p>`;
    $$('#wCorners tr[data-i]', el).forEach((r, i) => r.classList.toggle('sel', t.corners[i].n === n));
    if (move === 'scroll') goCorner(map, n); else if (move) map.flashCorner(n);
  }
  $('#wCorner', el).addEventListener('click', e => {
    const b = e.target.closest('button[data-d]'); if (!b) return;
    const n = WIKI[id].corners.length; pick((sel - 1 + +b.dataset.d + n) % n + 1, true);
  });
  map.onCorner = n => pick(n, true);
  $('#wCards', el).addEventListener('click', e => { const b = e.target.closest('[data-id]'); if (b) open(b.dataset.id); });
  $('#wBack', el).onclick = () => { list(); main.scrollTop = 0; };

  function open(track) {
    const t = WIKI[track]; id = track;
    $('#wList', el).hidden = true; $('#wDoc', el).hidden = false; main.scrollTop = 0;
    $('#wTitle', el).textContent = t.ko; $('#wSub', el).textContent = t.official;
    $('#wOne', el).textContent = t.one; $('#wIntro', el).innerHTML = paras(t.intro);
    $('#wInfo', el).innerHTML = `<table class="winfo">${t.info.map(([a, b]) => `<tr><th>${esc(a)}</th><td>${esc(b)}</td></tr>`).join('')}</table>`;
    map.set({ ta: { x: t.x, z: t.z, speed: t.x.map(() => 0) }, corners: t.corners, sectorIdx: t.sector || [], lengthM: t.km * 1000, points: [],
      circuit: { name: t.name, official: t.official, country: t.country } });
    putTable($('#wCorners', el), [{ t: '번호' }, { t: '이름' }, { t: '원래 이름' }, { t: '방향' }, { t: '출발선에서', r: 1 }],
      t.corners.map(k => ({ n: k.n, cells: [{ v: `${k.n}번`, cls: 'muted' }, { v: k.name, cls: 'b' }, { v: k.orig, cls: 'muted' }, { v: k.left ? '좌' : '우' },
        { v: `${(k.apex * t.km / t.x.length).toFixed(2)} km`, cls: 'mono muted' }] })),
      row => pick(row.n, 'scroll'));
    $('#wSecs', el).innerHTML = t.sec.map(([h, p]) => `<details class="panel gap wsec"><summary>${esc(h)}</summary><div class="wtext">${paras(p)}</div></details>`).join('');
    pick(1);
    mine(track);
  }
  async function mine(track) {
    const cs = combos.list.filter(c => c.track === track), box = $('#wMine', el);
    if (!cs.length) { box.innerHTML = '<div class="empty">아직 달린 적이 없는 서킷입니다. 한 바퀴 돌면 여기에 차량별 최고 기록이 나옵니다.</div>'; return; }
    const rows = await Promise.all(cs.map(async c => ({ c, r: await api('records', { track: c.track, car: c.car, all: 0 }) })));
    if (id !== track) return;
    putTable(box, [{ t: '차량' }, { t: '개인 최고', r: 1 }, { t: '유효 랩', r: 1 }], rows.sort((a, b) => (a.r.bestClean ?? 1e9) - (b.r.bestClean ?? 1e9))
      .map(({ c, r }) => ({ cells: [{ v: c.car }, { v: lap(r.bestClean), cls: 'mono purple b' }, { v: String(r.stats.clean), cls: 'mono' }] })));
  }
  async function load() { await loadCombos(); if (id) mine(id); else list(); }
  return { el, load };
})();
