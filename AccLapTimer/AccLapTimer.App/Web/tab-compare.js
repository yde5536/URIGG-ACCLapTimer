'use strict';
// ---------- 비교 ----------
tabs.compare = (() => {
  const el = page('compare', `
    <div class="filters"><span class="label">서킷</span><select class="trk" id="cTrack"></select><span class="label">차량</span><select class="wide" id="cCombo"></select></div>
    <div class="empty" id="cEmpty" hidden>주행 기록이 저장된 랩이 두 개 이상 있어야 비교할 수 있습니다. (설정 → 주행 기록 저장)</div>
    <div id="cBody">
      <div class="row cols2 gap">
        <div class="card picker"><div><span class="swatch" style="background:var(--blue)"></span><span class="label">랩 A</span></div>
          <div class="label dim" style="margin:10px 0 4px">세션</div><select id="aSess"></select><div class="label dim" style="margin:10px 0 4px">랩</div><select id="aLap"></select></div>
        <div class="card picker"><div class="head"><div><span class="swatch" style="background:var(--orange)"></span><span class="label">랩 B</span></div><label class="check" style="font-size:12px"><input type="checkbox" id="bOther"> 같은 서킷의 다른 차 랩도</label></div>
          <div class="label dim" style="margin:10px 0 4px">세션</div><select id="bSess"></select><div class="label dim" style="margin:10px 0 4px">랩</div><select id="bLap"></select></div>
      </div>
      <div class="panel gap">
        <div class="result" id="cResult"></div><div class="muted" id="cResultSub" style="font-size:13px;margin-top:4px"></div>
        <div class="share"><i id="cShareA"></i><i id="cShareB"></i></div>
        <div class="head" style="font-size:12px"><span class="muted" id="cShareAText"></span><span class="muted" id="cShareBText"></span></div>
        <div id="cSectors" style="margin-top:4px"></div>
      </div>
      <div class="panel gap" id="cCondPanel" hidden>
        <h2>달린 조건</h2>
        <div class="note" id="cCondNote"></div>
        <div id="cCond"></div>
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
    cornerSel.innerHTML = '<option value="">선택</option>' + cs.map(k => `<option value="${k.n}">${esc(cornerLabel(k.n, namesOf(d)))} · ${k.left ? '좌' : '우'}</option>`).join('');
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
        <div class="fb-c">${esc(cornerLabel(i.n, namesOf(d)))} <span class="muted">· ${i.left ? '좌' : '우'}</span></div>
        <div class="fb-t mono b ${sm.slow === 'A' ? 'blue' : 'orange'}">${(i.ms / 1000).toFixed(3)}초</div>
        <div class="fb-r">${i.reasons.length ? esc(i.reasons.join(' · ')) : '<span class="dim">뚜렷한 원인 없음 (라인 차이일 수 있음)</span>'}</div>
      </div>`).join('');
    $$('.fb-item', box).forEach(r => r.onclick = () => {
      const n = +r.dataset.n;
      goCorner(map, n);
      setRange('c' + n);
    });
  }
  /** 두 랩의 기온 · 노면 · 연료 · 공기압: 기록 차이가 운전 때문인지 조건 때문인지 가늠하게. */
  function conditions(d) {
    const a = d.a.cond, b = d.b.cond;
    $('#cCondPanel', el).hidden = !a && !b;
    if (!a && !b) return;
    $('#cCondNote', el).textContent = (a && b ? '공기압과 타이어 온도는 달리는 동안의 평균입니다.' : `조건은 1.13.0부터 저장합니다. 랩 ${a ? 'B' : 'A'}는 그 전에 달려서 조건이 없습니다.`);
    const num = (name, get, u, k) => {
      const x = a && get(a), y = b && get(b), c = v => v == null ? { v: '—', cls: 'muted' } : { h: `${v.toFixed(k)}<span class="u">${u}</span>`, cls: 'mono' };
      if (x == null && y == null) return null;
      const df = x != null && y != null ? +(x.toFixed(k) - y.toFixed(k)).toFixed(k) : null;   // 보이는 값끼리 뺀다
      return { cells: [{ v: name, cls: 'muted' }, c(x), c(y), { v: df == null ? '—' : df === 0 ? '같음' : `${df > 0 ? '+' : '−'}${Math.abs(df).toFixed(k)}`, cls: df ? 'mono' : 'muted' }] };
    };
    const word = (name, get) => {
      const x = a && get(a), y = b && get(b);
      return !x && !y ? null : { cells: [{ v: name, cls: 'muted' }, { v: x || '—' }, { v: y || '—' }, { v: x && y ? (x === y ? '같음' : '다름') : '—', cls: x && y && x !== y ? '' : 'muted' }] };
    };
    putTable($('#cCond', el), [{ t: '조건' }, { t: '랩 A', r: 1 }, { t: '랩 B', r: 1 }, { t: 'A − B', r: 1 }], [
      num('기온', c => c.air, '°C', 0), num('노면 온도', c => c.road, '°C', 0), word('노면 상태', c => c.grip), word('타이어', c => c.tyre),
      num('출발 연료', c => c.fuel, 'L', 1), num('쓴 연료', c => c.used, 'L', 2),
      num('공기압 앞', c => avg2(c.psi, 0), 'psi', 1), num('공기압 뒤', c => avg2(c.psi, 2), 'psi', 1),
      num('타이어 온도 앞', c => avg2(c.temp, 0), '°C', 0), num('타이어 온도 뒤', c => avg2(c.temp, 2), '°C', 0),
    ].filter(Boolean));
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
  let pickedCombo = null, list = null, pre = null, pair = null, cornerRows = [], cornersAll = false, compareKey = '';
  const TOP = 10;

  // 랩 하나를 고르는 칸: 위에서 세션, 아래에서 그 세션의 랩
  // src = 이 칸이 고를 랩 목록 (랩 B는 "다른 차 랩도"를 켜면 같은 서킷의 모든 차)
  const carTag = c => pickedCombo && c && c !== pickedCombo.car ? `  ·  ${carName(c)}` : '';
  function picker(sessSel, lapSel, src) {
    const p = {
      sessionId: null, lapId: null,
      fill(sessionId, lapId) {
        const all = src().laps, pb = pbMs();
        const items = [{ value: '', text: `모든 세션  ·  빠른 순 (${all.length}랩)` }];
        for (const s of src().sessions) {
          const laps = all.filter(l => l.sessionId === s.id);
          if (!laps.length) continue;
          const best = minClean(laps);
          items.push({ value: s.id, text: `${s.when}  ·  ${s.session} ${laps.length}랩  ·  최고 ${lap(best)}${carTag(s.car) || (best != null && best === pb ? '  ·  ★ 개인 최고' : '')}` });
        }
        fillSelect(sessSel, items, sessionId ?? '');
        this.fillLaps(lapId);
      },
      fillLaps(lapId) {
        const all = src().laps, pb = pbMs(), sid = sessSel.value === '' ? null : +sessSel.value;
        const tags = (l, sb) => carTag(l.car) + (!l.valid ? '  ·  무효' : l.pit ? '  ·  피트' : l.ms === pb && !carTag(l.car) ? '  ·  ★ 개인 최고' : l.ms === sb ? '  ·  세션 최고' : '');
        let items = [];
        if (sid == null) {
          const fastest = all.filter(l => l.clean).sort((a, b) => a.ms - b.ms)[0];
          if (fastest) items.push({ value: 'auto', id: fastest.id, text: `가장 빠른 랩 (자동)  ·  ${lap(fastest.ms)}  ·  ${fastest.when}${carTag(fastest.car)}` });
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
  let listB = null;
  const otherCb = $('#bOther', el);
  const pa = picker($('#aSess', el), $('#aLap', el), () => list), pb = picker($('#bSess', el), $('#bLap', el), () => listB);
  otherCb.onchange = () => loadList(false);
  const minClean = laps => { const c = laps.filter(l => l.clean).map(l => l.ms); return c.length ? Math.min(...c) : null; };
  const pbMs = () => minClean(list.laps);

  const comboPick = comboPicker($('#cTrack', el), combo, c => { pickedCombo = c; choose(c); loadList(true); });

  /** 하루 탭에서 "이 세션 랩 비교": A = 세션 최고, B = 개인 최고(같으면 세션 2위). */
  function preselect(s) { pre = s; choose({ track: s.track, car: s.car }); tabs.compare.stale = true; }

  /** 주행 탭의 "방금 랩" 코너에서: 랩 a와 b를 비교하고 그 코너를 보여 준다. */
  function openPair(p) { pair = p; pre = null; choose({ track: p.track, car: p.car }); tabs.compare.stale = true; show('compare'); }

  async function load() {
    await loadCombos();
    let i = chosen ? findCombo(chosen.track, chosen.car) : -1;
    if (i < 0) i = combos.compare >= 0 ? combos.compare : 0;
    pickedCombo = comboPick.set(i);
    await loadList(true);
  }

  async function loadList(defaults) {
    const me = pickedCombo;
    list = me ? await api('comparelist', { track: me.track, car: me.car }) : { laps: [], sessions: [] };
    listB = me && otherCb.checked ? await api('comparelist', { track: me.track, car: me.car, other: 1 }) : list;
    if (me !== pickedCombo) return;
    const ok = list.laps.length >= 2 || (list.laps.length >= 1 && listB.laps.length >= 2);
    $('#cEmpty', el).hidden = ok; $('#cBody', el).hidden = !ok;
    if (!ok) { compareKey = ''; return; }
    const keepA = pa.selected, keepB = pb.selected, keepSa = $('#aSess', el).value, keepSb = $('#bSess', el).value;
    const want = pair; pair = null;
    const wa = want && list.laps.find(l => l.id === want.a), wb = want && listB.laps.find(l => l.id === want.b);
    if (wa && wb) {
      pa.fill(wa.sessionId, wa.id); pb.fill(wb.sessionId, wb.id);
    } else if (pre) {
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
      // 기본: B = 가장 최근 유효 랩 (새 랩을 완주하면 그 랩으로 바뀐다. 무효·아웃·인 랩은 건너뜀),
      // A = 가장 빠른 랩(자동). 가장 최근 유효 랩이 가장 빠른 랩이면 A는 나머지 중 가장 빠른 랩.
      const clean = list.laps.filter(l => l.clean), byMs = (a, b) => a.ms - b.ms;   // list.laps는 최근 랩부터
      const recent = clean[0] || list.laps[0], fastest = [...clean].sort(byMs)[0];
      if (fastest && fastest.id !== recent.id) pa.fill(null, null);
      else {
        const a = clean.filter(l => l.id !== recent.id).sort(byMs)[0] || list.laps.find(l => l.id !== recent.id);
        pa.fill(null, a?.id ?? null);
      }
      pb.fill(recent.sessionId, recent.id);
    } else {
      pa.fill(keepSa === '' ? null : +keepSa, keepA); pb.fill(keepSb === '' ? null : +keepSb, keepB);
    }
    compareKey = '';
    await run();
    if (wa && wb) { goCorner(map, want.n); setRange('c' + want.n); }
  }

  async function run() {
    const a = pa.selected, b = pb.selected;
    if (a == null || b == null) return;
    const key = `${a}|${b}`;
    if (key === compareKey) return;
    compareKey = key;
    const d = await api('compare', { a, b });
    if (compareKey !== key) return;
    if (!d.ok) { $('#cCondPanel', el).hidden = true; map.set(null); chart.set(null); fillRangeBar(); cornerRows = []; fillCorners(); $('#cSumPanel', el).hidden = true; return; }
    const res = $('#cResult', el);
    if (a === b) { res.textContent = '같은 랩입니다'; res.style.color = C.ink; }
    else if (d.dom.lapDiff === 0) { res.textContent = '두 랩의 기록이 같습니다'; res.style.color = C.ink; }
    else { const aw = d.dom.lapDiff < 0; res.textContent = `랩 ${aw ? 'A' : 'B'}가 ${(Math.abs(d.dom.lapDiff) / 1000).toFixed(3)}초 빠름`; res.style.color = aw ? C.blue : C.orange; }
    const cars = d.a.car !== d.b.car;
    $('#cResultSub', el).textContent = `랩 A ${lap(d.a.ms)}${cars ? ` (${carName(d.a.car)})` : ''}   ·   랩 B ${lap(d.b.ms)}${cars ? ` (${carName(d.b.car)})` : ''}`;
    $('#cShareA', el).style.flex = Math.max(0.001, d.dom.shareA); $('#cShareB', el).style.flex = Math.max(0.001, 1 - d.dom.shareA);
    $('#cShareAText', el).textContent = `랩 A가 빠른 구간 ${Math.round(d.dom.shareA * 100)}%`;
    $('#cShareBText', el).textContent = `랩 B가 빠른 구간 ${Math.round((1 - d.dom.shareA) * 100)}%`;
    const secRow = (name, x, y) => ({ cells: [{ v: name, cls: 'muted' }, { v: lap(x), cls: 'mono' }, { v: lap(y), cls: 'mono' },
      x != null && y != null ? faster(x - y) : { v: '—', cls: 'muted' }] });
    putTable($('#cSectors', el), [{ t: '섹터' }, { t: '랩 A', r: 1 }, { t: '랩 B', r: 1 }, { t: '차이', r: 1 }],
      [0, 1, 2].map(i => secRow(`S${i + 1}`, d.a.s[i], d.b.s[i])).concat([secRow('랩', d.a.ms, d.b.ms)]));
    map.set(d); chart.set(d); fillRangeBar(); setRange('all');
    summary(d); conditions(d);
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
          { v: `${cornerLabel(r.n, namesOf(map.d))} · ${r.left ? '좌' : '우'}`, cls: 'muted' },
          { v: `${Math.round(r.minA)} km/h`, cls: 'mono ' + (r.minA > r.minB + 0.5 ? 'b' : '') },
          { v: `${Math.round(r.minB)} km/h`, cls: 'mono ' + (r.minB > r.minA + 0.5 ? 'b' : '') },
          { v: brake, cls: m != null && Math.abs(m) >= 3 ? (m > 0 ? 'blue' : 'orange') : 'muted' },
          faster(r.deltaMs),
        ] };
      }),
      row => {
        goCorner(map, row.n);
        setRange('c' + row.n);
      });
  }
  $('#cMore', el).onclick = () => { cornersAll = !cornersAll; fillCorners(); };
  return { el, load, preselect, openPair, combo: true };
})();
