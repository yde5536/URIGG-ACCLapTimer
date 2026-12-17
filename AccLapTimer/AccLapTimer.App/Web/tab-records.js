'use strict';
// ---------- 전체 기록 ----------
// 고른 서킷·차량의 전체 기간: 요약 → 기록 추이(날짜별·랩별) → 코너별로 줄일 수 있는 시간 → 트랙 이탈 → 전체 랩(접어 둠)
tabs.records = (() => {
  const el = page('records', `
    <div class="filters"><span class="label">서킷 · 차량</span><select class="wide" id="rCombo"></select>
      <label class="check"><input type="checkbox" id="rAll"> 무효·피트 랩 포함</label>
      <span class="sp"></span><button class="btn sm" id="rCsv">CSV로 내보내기</button></div>
    <div class="empty" id="rEmpty" hidden>아직 기록이 없습니다. ACC에서 랩을 완주하면 여기에 쌓입니다.</div>
    <div id="rBody">
      <div class="row cols5 gap">
        <div class="card"><div class="label">개인 최고</div><div class="tile-v purple" id="rBest">—</div></div>
        <div class="card"><div class="label">평균</div><div class="tile-v" id="rMean">—</div></div>
        <div class="card"><div class="label">표준편차</div><div class="tile-v" id="rSd">—</div></div>
        <div class="card"><div class="label">이론 최고 (미니 섹터 25개 합)</div><div class="tile-v" id="rIdeal">—</div></div>
        <div class="card"><div class="label">유효 랩 / 전체</div><div class="tile-v" id="rCount">—</div></div>
      </div>
      <div class="panel gap goal">
        <div class="head"><h2>목표 랩타임</h2>
          ${PC ? `<div class="filters goalin" style="margin:0">
            <input type="number" id="rGoalM" min="0" max="59" placeholder="분" aria-label="분"><span>:</span>
            <input type="number" id="rGoalS" min="0" max="59" placeholder="초" aria-label="초"><span>.</span>
            <input type="text" id="rGoalF" inputmode="numeric" maxlength="3" placeholder="000" aria-label="1000분의 1초">
            <button class="btn sm" id="rGoalSet">정하기</button><button class="btn sm" id="rGoalClr">지우기</button></div>` : ''}</div>
        <div id="rGoal"></div>
      </div>
      <div class="panel gap">
        <div class="head"><h2>기록 추이</h2><div class="seg" id="rTrendSeg"><button data-v="day" class="on">날짜별</button><button data-v="lap">랩별</button></div></div>
        <div class="note" id="rTrendNote"></div>
        <div id="rDayBox">
          <div style="font-size:12px;margin-top:8px" class="muted"><span class="swatch" style="background:var(--purple)"></span>그날 최고 &nbsp; <span class="swatch" style="background:var(--blue)"></span>그날 빠른 5랩 평균</div>
          <canvas id="rDays" style="margin-top:8px;height:280px"></canvas>
          <div id="rDayTable"></div>
        </div>
        <div id="rLapBox" hidden><canvas id="trend" style="margin-top:12px"></canvas></div>
      </div>
      ${potHtml('rPot', '코너마다 내가 낸 최고 기록을 모으면 가장 빠른 랩보다 줄일 수 있는 시간. 행을 누르면 아래 지도에서 그 코너를 보여 줍니다.')}
      ${offHtml('rOff')}
      <div class="panel gap">
        <div class="head"><h2>전체 랩</h2><button class="btn sm" id="rLapsBtn"></button></div>
        <div id="rTable" hidden></div><div class="empty" id="rNote" hidden></div>
      </div>
    </div>`);
  const sel = $('#rCombo', el), all = $('#rAll', el);
  const chart = new TrendChart($('#trend', el)), days = new DayChart($('#rDays', el)), off = new OffMap($('#rOffMap', el));
  let picked = null, trend = 'day', lapsOpen = false, lapCount = 0;
  sel.onchange = () => { picked = combos.list[+sel.value]; choose(picked); show2(); };
  all.onchange = () => show2();
  const trendNote = { day: '달린 날마다 유효 랩의 최고와 빠른 5랩 평균. 날짜를 누르면 하루 탭에서 그날을 봅니다.', lap: '랩 하나하나를 달린 순서대로. 점선은 세션 경계입니다.' };
  function setTrend(v) {
    trend = v;
    $$('#rTrendSeg button', el).forEach(b => b.classList.toggle('on', b.dataset.v === v));
    $('#rDayBox', el).hidden = v !== 'day'; $('#rLapBox', el).hidden = v !== 'lap';
    $('#rTrendNote', el).textContent = trendNote[v];
  }
  $$('#rTrendSeg button', el).forEach(b => b.onclick = () => setTrend(b.dataset.v));
  setTrend('day');
  function lapsButton() {
    $('#rLapsBtn', el).textContent = lapsOpen ? '접기' : `펼쳐 보기 (${lapCount}개)`;
    $('#rTable', el).hidden = !lapsOpen; $('#rNote', el).hidden = !lapsOpen || lapCount <= 300;
  }
  $('#rLapsBtn', el).onclick = () => { lapsOpen = !lapsOpen; lapsButton(); };
  if (PC) {
    // 목표 랩타임: 분 · 초 · 1000분의 1초를 따로 적는다 (소수점 자리는 "5"면 0.500초)
    const gm = $('#rGoalM', el), gs = $('#rGoalS', el), gf = $('#rGoalF', el);
    gf.oninput = () => { gf.value = gf.value.replace(/\D/g, '').slice(0, 3); };
    const setGoal = async v => { if (picked && await act('setTarget', { track: picked.track, car: picked.car, value: v })) { goalFilled = null; show2(); } };
    const submit = () => {
      const m = gm.value === '' ? 0 : +gm.value, s = gs.value === '' ? NaN : +gs.value, f = (gf.value || '0').padEnd(3, '0');
      if (!Number.isInteger(m) || m < 0 || !Number.isInteger(s) || s < 0 || s > 59) { toast('초는 0~59 사이로 적어 주세요.'); return; }
      setGoal(`${m}:${String(s).padStart(2, '0')}.${f}`);
    };
    $('#rGoalSet', el).onclick = submit;
    for (const i of [gm, gs, gf]) i.onkeydown = e => { if (e.key === 'Enter') submit(); };
    $('#rGoalClr', el).onclick = () => setGoal('');
  }
  // CSV: PC 창은 저장 창을 띄우고, 다른 기기는 브라우저로 내려받는다
  $('#rCsv', el).onclick = async () => {
    if (!picked) return;
    const q = { track: picked.track, car: picked.car, trackName: trackKo(picked.track), carName: carName(picked.car) };
    if (PC) { await act('exportCsv', q); return; }
    const r = await api('csv', { track: q.track, car: q.car, tn: q.trackName, cn: q.carName });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob(['\uFEFF' + r.csv], { type: 'text/csv;charset=utf-8' })); a.download = r.name;
    document.body.append(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
  };
  /** 목표 랩타임: 개인 최고·이론 최고와 비교. */
  let goalFilled = null;   // 입력 칸에 채워 둔 목표 (서킷·차량|ms): 바뀔 때만 다시 채운다 (적는 중에 지우지 않게)
  function goal(d) {
    const t = d.target, pb = d.bestClean, box = $('#rGoal', el);
    if (PC) {
      const key = `${picked.track}|${picked.car}|${t}`;
      if (goalFilled !== key) {
        goalFilled = key;
        $('#rGoalM', el).value = t == null ? '' : Math.floor(t / 60000);
        $('#rGoalS', el).value = t == null ? '' : String(Math.floor(t % 60000 / 1000)).padStart(2, '0');
        $('#rGoalF', el).value = t == null ? '' : String(t % 1000).padStart(3, '0');
      }
    }
    if (t == null) { box.innerHTML = `<div class="note">${PC ? '이 서킷·차량으로 닿고 싶은 랩타임을 적어 두면 개인 최고와 얼마나 남았는지 보여 줍니다. 주행 탭에도 나옵니다.' : '목표 랩타임은 PC의 랩타임 기록기 창에서 정할 수 있습니다.'}</div>`; return; }
    const gap = pb == null ? null : pb - t, done = gap != null && gap <= 0;
    const ideal = d.ideal != null && pb != null && !done
      ? (d.ideal <= t ? `이론 최고 ${lap(d.ideal)}로는 이미 닿는 기록입니다. 코너별 최고를 한 랩에 모으면 됩니다.` : `이론 최고 ${lap(d.ideal)}로도 ${((d.ideal - t) / 1000).toFixed(3)}초 모자랍니다. 코너마다 더 줄여야 합니다.`) : '';
    box.innerHTML = `<div class="row cols3 tiles3 gap" style="margin-top:4px">
      <div class="card"><div class="label">목표</div><div class="tile-v">${lap(t)}</div></div>
      <div class="card"><div class="label">개인 최고</div><div class="tile-v purple">${lap(pb)}</div></div>
      <div class="card"><div class="label">${done ? '목표 달성' : '목표까지'}</div><div class="tile-v ${done ? 'green' : ''}">${gap == null ? '—' : done ? `−${(-gap / 1000).toFixed(3)}` : `${(gap / 1000).toFixed(3)}초`}</div>
        <div class="sub">${done ? '목표보다 빠른 기록을 냈습니다. 새 목표를 정해 보세요.' : ''}</div></div></div>
      ${ideal ? `<div class="note" style="margin-top:10px">${ideal}</div>` : ''}`;
  }

  async function load() {
    await loadCombos();
    const i = chosenIndex();
    fillSelect(sel, comboItems(), i);
    picked = combos.list[i] || null;
    $('#rEmpty', el).hidden = !!picked; $('#rBody', el).hidden = !picked;
    if (picked) show2();
  }
  async function show2() {
    const me = picked;
    const d = await api('records', { track: me.track, car: me.car, all: all.checked ? 1 : 0 });
    if (picked !== me) return;
    const st = d.stats;
    $('#rBest', el).textContent = lap(d.bestClean); $('#rMean', el).textContent = lap(st.mean); $('#rSd', el).textContent = sd(st.sd);
    $('#rIdeal', el).textContent = lap(d.ideal); $('#rCount', el).textContent = `${st.clean} / ${st.count}`;
    goal(d);
    chart.set(d.laps);
    const MAX = 300, shown = [...d.laps].reverse().slice(0, MAX);
    putTable($('#rTable', el),
      [{ t: '날짜·시각' }, { t: '세션' }, { t: '랩' }, { t: '랩타임', r: 1 }, { t: 'S1', r: 1 }, { t: 'S2', r: 1 }, { t: 'S3', r: 1 }, { t: '상태' }],
      shown.map(l => { const c = lapCells(l, d.bestClean, st.bestSectors); return { cells: [{ v: l.at, cls: 'muted' }, { v: l.session, cls: 'muted' }, c[0], c[1], c[2], c[3], c[4], c[6]] }; }));
    $('#rNote', el).textContent = `최근 ${MAX}개만 표시합니다 (전체 ${d.laps.length}개).`;
    lapCount = d.laps.length; lapsButton();
    // 전체 기간: 성장 기록 · 코너별로 줄일 수 있는 시간 · 트랙 이탈
    const o = await api('overall', { track: me.track, car: me.car });
    if (picked !== me) return;
    days.set(o.days);
    const rows = [...o.days].reverse();
    putTable($('#rDayTable', el), [{ t: '날짜' }, { t: '최고', r: 1 }, { t: '지난번 대비', r: 1 }, { t: '빠른 5랩 평균', r: 1 }, { t: '유효 랩', r: 1 }],
      rows.slice(0, 30).map((x, k) => {
        const prev = rows[k + 1], dd = prev ? x.best - prev.best : null;
        return { d: x.date, cells: [{ v: x.date, cls: 'muted' }, { v: lap(x.best), cls: 'mono purple' },
          dd == null ? { v: '—', cls: 'muted' } : { v: delta(dd), cls: 'mono ' + (dd < 0 ? 'green' : dd > 0 ? 'bad' : 'muted') },
          { v: lap(x.top5), cls: 'mono' }, { v: String(x.laps), cls: 'mono' }] };
      }),
      row => tabs.analysis.goDate(me.track, me.car, row.d));
    // 지도를 먼저 채운다: 코너 이름(namesOf)을 지도 데이터로 붙이므로
    offFill(el, 'rOff', off, o.offtrack, (x, pts) => !x ? '' : pts.length
      ? `랩이 무효가 된 위치 ${pts.length}번${x.since ? ` (${x.since}부터)` : ''}${x.aborted ? ` · 그중 다시 시작한 랩 ${x.aborted}번` : ''}` : '아직 기록된 트랙 이탈이 없습니다 (v0.14.0부터 기록).');
    potFill(el, 'rPot', o.potential, '주행 기록이 있는 유효 랩이 있어야 계산할 수 있습니다.', off);
  }
  return { el, load, combo: true };
})();
