'use strict';
// ---------- 도감 ----------
// 서킷과 차량을 카드로 늘어놓고, 누르면 그 문서를 보여 준다. 지도는 비교·하루 탭과 같은 그리기 코드를 쓴다.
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
      <div class="seg wkind" id="wKind"><button data-k="track">서킷</button><button data-k="car">차량</button></div>
      <div class="seg wkind" id="wCls"><button data-c="GT3">GT3</button><button data-c="GT4">GT4</button><button data-c="GT2">GT2</button><button data-c="컵카">컵카</button></div>
      <div class="filters wfind"><input type="text" id="wQ" placeholder="이름으로 찾기" autocomplete="off"><label class="check"><input type="checkbox" id="wNew"> <span id="wNewText"></span></label></div>
      <div class="adate" id="wHead"></div>
      <div class="wtext wclass" id="wClass"></div>
      <div class="wcards" id="wCards"></div>
    </div>
    <div id="wCar" hidden>
      <button class="btn sm" id="vBack">◀ 목록</button>
      <div class="adate" style="margin-top:14px"><span id="vTitle"></span><span class="wd" id="vSub"></span></div>
      <div class="row wtop">
        <figure class="wphoto" id="vPhoto"></figure>
        <div class="panel wspec"><p class="wlead" id="vOne"></p><div id="vInfo"></div></div>
      </div>
      <div class="panel gap"><h2>소개</h2><div class="wtext" id="vIntro" style="margin-top:10px"></div></div>
      <div class="panel gap"><h2>운전 특징</h2><div class="wtext wdrive" id="vDrive" style="margin-top:10px"></div></div>
      <div class="panel gap"><h2>내 기록</h2><div id="vMine"></div></div>
      <div id="vSecs"></div>
      <div class="note" style="margin-top:16px"><span id="vBop">출력과 무게는 경기마다 정하는 BoP(성능 조정)에 따라 달라집니다. </span>글은 제조사 발표와 위키백과 등의 자료로 사실을 확인해 새로 썼습니다.</div>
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
  let id = null, sel = 1, car = null, kind = 'track', cls = 'GT3';
  const CLS = {
    'GT3': 'ACC의 중심이 되는 클래스입니다. 도로용 스포츠카를 바탕으로 만든 경주차에 강한 다운포스와 ABS, 트랙션 컨트롤을 갖췄습니다. 엔진 크기와 위치는 제각각이지만 BoP(성능 조정)로 랩 타임을 비슷하게 맞춰 함께 달립니다.',
    'GT4': 'GT4는 도로용 스포츠카에 가까운 입문용 GT 클래스입니다. GT3보다 힘과 다운포스가 적어 느리지만, 그만큼 차의 무게 움직임이 잘 느껴집니다. 엔진도 크기도 제각각인 차들이 BoP로 성능을 맞춰 함께 달립니다.',
    'GT2': 'GT3보다 힘은 세고 다운포스는 적은 클래스입니다. 아마추어 드라이버를 위해 만들어졌고, 직선에서는 GT3보다 빠르지만 코너에서는 더 일찍 줄여야 합니다.',
    '컵카': '한 제조사의 똑같은 차로만 겨루는 원메이크 시리즈의 경주차입니다. 차의 성능이 모두 같아 실력 차이가 그대로 드러납니다. ACC 안에서는 GTC와 TCX 클래스로 나옵니다.',
  };
  /** 한 문서에 묶인 차량 이름들: [[이름, 세대]]. 세대가 하나뿐인 차는 세대를 비워 둔다. */
  const vers = carVers;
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
    $('#wList', el).hidden = false; $('#wDoc', el).hidden = $('#wCar', el).hidden = true; id = car = null;
    $$('#wKind button', el).forEach(b => b.classList.toggle('on', b.dataset.k === kind));
    // 찾는 말이 있으면 클래스와 상관없이 모든 차에서 찾는다
    const q = norm($('#wQ', el).value), onlyNew = $('#wNew', el).checked;
    $('#wCls', el).hidden = kind !== 'car' || !!q; $$('#wCls button', el).forEach(b => b.classList.toggle('on', b.dataset.c === cls));
    $('#wNewText', el).textContent = kind === 'car' ? '아직 안 타 본 차만' : '아직 안 달려 본 서킷만';
    $('#wClass', el).innerHTML = kind === 'car' && !q ? paras([CLS[cls]]) : '';
    let cards;
    if (kind === 'car') {
      const all = Object.entries(CARS).map(([k, v]) => ({ k, v, run: combos.list.some(c => vers(k).some(a => a[0] === c.car)) }));
      const pool = q ? all.filter(x => hit(q, x.v.ko, x.v.official, x.v.short, x.v.country, x.v.cls, ...vers(x.k).map(a => a[0]))) : all.filter(x => x.v.cls === cls);
      cards = pool.filter(x => !onlyNew || !x.run).sort((a, b) => a.v.ko.localeCompare(b.v.ko, 'ko')).map(({ k, v, run }) =>
        `<button class="card wcard" data-id="${k}"><img src="car-${k}.jpg?k=${encodeURIComponent(KEY)}" alt="" loading="lazy"><b>${esc(v.ko)}</b><span>${q ? `${esc(v.cls)} · ` : ''}${esc(v.country)} · ${esc(v.short)}</span>
          <small class="${run ? 'green' : 'dim'}">${run ? '타 본 차' : '아직 안 타 봄'}</small></button>`);
      $('#wHead', el).innerHTML = `차량 도감 <span class="wd">${q ? '찾은 차 중' : esc(cls)} 타 본 차 ${pool.filter(x => x.run).length} / ${pool.length}</span>`;
    } else {
      const all = Object.values(WIKI).map(t => ({ t, run: combos.list.some(c => c.track === t.id) }));
      cards = all.filter(x => (!q || hit(q, x.t.ko, x.t.name, x.t.official, x.t.country, x.t.id)) && (!onlyNew || !x.run))
        .sort((a, b) => a.t.ko.localeCompare(b.t.ko, 'ko')).map(({ t, run }) =>
          `<button class="card wcard" data-id="${t.id}">${shape(t)}<b>${esc(t.ko)}</b><span>${esc(t.country)} · ${t.km.toFixed(2)} km · 코너 ${t.corners.length}개</span>
          <small class="${run ? 'green' : 'dim'}">${run ? '달린 서킷' : '아직 안 달림'}</small></button>`);
      $('#wHead', el).innerHTML = `서킷 도감 <span class="wd">달려 본 서킷 ${all.filter(x => x.run).length} / ${all.length}</span>`;
    }
    $('#wCards', el).innerHTML = cards.length ? cards.join('')
      : `<div class="empty">${onlyNew && !q ? (kind === 'car' ? '이 클래스의 차는 모두 타 봤습니다.' : '모든 서킷을 달려 봤습니다.') : '찾는 이름이 없습니다.'}</div>`;
  }
  const norm = s => s.toLowerCase().replace(/[\s\-·_.()]/g, '');
  const hit = (q, ...xs) => xs.some(x => x && norm(String(x)).includes(q));
  $('#wQ', el).oninput = () => list();
  $('#wNew', el).onchange = () => list();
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
  $('#wCards', el).addEventListener('click', e => { const b = e.target.closest('[data-id]'); if (b) (kind === 'car' ? openCar : open)(b.dataset.id); });
  $('#wKind', el).addEventListener('click', e => { const b = e.target.closest('[data-k]'); if (b) { kind = b.dataset.k; list(); } });
  $('#wCls', el).addEventListener('click', e => { const b = e.target.closest('[data-c]'); if (b) { cls = b.dataset.c; list(); } });
  $('#wBack', el).onclick = $('#vBack', el).onclick = () => { list(); main.scrollTop = 0; };

  function open(track) {
    const t = WIKI[track]; id = track;
    $('#wList', el).hidden = true; $('#wDoc', el).hidden = false; main.scrollTop = 0;
    $('#wTitle', el).textContent = t.ko; $('#wSub', el).textContent = t.official;
    $('#wOne', el).textContent = t.one; $('#wIntro', el).innerHTML = paras(t.intro);
    $('#wInfo', el).innerHTML = `<table class="winfo">${t.info.map(([a, b]) => `<tr><th>${esc(a)}</th><td>${esc(b)}</td></tr>`).join('')}</table>`;
    map.set({ ta: { x: t.x, z: t.z, speed: t.x.map(() => 0) }, corners: t.corners, sectorIdx: t.sector || [], lengthM: t.km * 1000, points: [],
      circuit: { name: t.ko, official: t.official, country: t.country } });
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
      .map(({ c, r }) => ({ c, cells: [{ v: carName(c.car) }, { v: lap(r.bestClean), cls: 'mono purple b' }, { v: String(r.stats.clean), cls: 'mono' }] })), goRecords);
    box.insertAdjacentHTML('beforeend', '<div class="note">행을 누르면 전체 기록 탭에서 그 차량의 기록을 봅니다.</div>');
  }
  /** 내 기록 행: 그 서킷·차량의 전체 기록 탭으로. */
  function goRecords(row) { choose(row.c); tabs.records.stale = true; show('records'); }
  function openCar(k) {
    const v = CARS[k], p = v.photo; car = k;
    $('#wList', el).hidden = true; $('#wCar', el).hidden = false; main.scrollTop = 0;
    $('#vTitle', el).textContent = v.ko; $('#vSub', el).textContent = v.official;
    $('#vPhoto', el).classList.toggle('wide', !!p.wide);
    $('#vPhoto', el).innerHTML = `<img src="car-${k}.jpg?k=${encodeURIComponent(KEY)}" alt="${esc(v.ko)}"><figcaption>${esc(p.cap)} · 사진: <a href="${esc(p.url)}" target="_blank" rel="noopener">${esc(p.by)}</a>, <a href="${esc(p.lu)}" target="_blank" rel="noopener">${esc(p.lic)}</a> (위키미디어 공용, 크기를 줄임)</figcaption>`;
    $('#vOne', el).textContent = v.one; $('#vIntro', el).innerHTML = paras(v.intro);
    $('#vInfo', el).innerHTML = `<table class="winfo">${v.info.map(([a, b]) => `<tr><th>${esc(a)}</th><td>${esc(b)}</td></tr>`).join('')}</table>`;
    $('#vDrive', el).innerHTML = [['강점', v.good], ['약점', v.weak], ['공략', v.tip]].map(([a, b]) => `<p><span class="chip">${a}</span>${esc(b)}</p>`).join('');
    $('#vBop', el).hidden = v.cls === '컵카';
    $('#vSecs', el).innerHTML = v.sec.map(([h, q]) => `<details class="panel gap wsec"><summary>${esc(h)}</summary><div class="wtext">${paras(q)}</div></details>`).join('');
    mineCar(k);
  }
  async function mineCar(k) {
    const vs = vers(k), cs = combos.list.filter(c => vs.some(a => a[0] === c.car)), box = $('#vMine', el);
    if (!cs.length) { box.innerHTML = '<div class="empty">아직 타 본 적이 없는 차입니다. 한 바퀴 돌면 여기에 서킷별 최고 기록이 나옵니다.</div>'; return; }
    const rows = await Promise.all(cs.map(async c => ({ c, r: await api('records', { track: c.track, car: c.car, all: 0 }) })));
    if (car !== k) return;
    putTable(box, [{ t: '서킷' }, ...(vs.length > 1 ? [{ t: '세대' }] : []), { t: '개인 최고', r: 1 }, { t: '유효 랩', r: 1 }], rows.sort((a, b) => b.r.stats.clean - a.r.stats.clean)
      .map(({ c, r }) => ({ c, cells: [{ v: WIKI[c.track]?.ko ?? c.track }, ...(vs.length > 1 ? [{ v: vs.find(a => a[0] === c.car)[1] }] : []), { v: lap(r.bestClean), cls: 'mono purple b' }, { v: String(r.stats.clean), cls: 'mono' }] })), goRecords);
    box.insertAdjacentHTML('beforeend', '<div class="note">행을 누르면 전체 기록 탭에서 그 서킷의 기록을 봅니다.</div>');
  }
  async function load() { await loadCombos(); if (id) mine(id); else if (car) mineCar(car); else list(); }
  /** 다른 탭(주행 탭 메인 화면의 추천)에서 서킷 하나를 바로 연다. */
  function goTrack(t) { id = t; car = null; show('wiki'); open(t); }
  return { el, load, goTrack };
})();
