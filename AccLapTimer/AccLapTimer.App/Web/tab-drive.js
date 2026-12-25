'use strict';
// ---------- 주행 ----------
// 게임을 안 할 때(대기·메뉴·리플레이)는 메인 화면: 지난 세션 요약 · 목표 · 이번 주 연습 · 자주 달린 조합 · 도감 추천.
// 트랙에 나가면(주행·일시정지) 실시간 화면으로 바뀐다.
tabs.drive = (() => {
  const el = page('drive', `
    <div id="dHome" hidden>
      <div class="empty" id="dHomeEmpty" hidden>아직 기록이 없습니다. ACC를 켜고 주행을 시작하면 자동으로 기록합니다.</div>
      <div class="panel" id="dLast" hidden>
        <div class="head"><div><h2>지난 세션</h2><div class="note" id="dLastSub" style="margin-top:4px"></div></div>
          <div class="btns"><button class="btn sm" id="dLastDay">하루 탭에서 자세히</button><button class="btn sm" id="dLastCmp">이 세션 랩 비교</button></div></div>
        <div class="row cols4 gap" id="dLastTiles"></div>
        <div class="sess-note" id="dLastNote" hidden></div>
      </div>
      <div class="panel gap" id="dGoals" hidden><div class="head"><h2>목표까지</h2></div><div id="dGoalsTbl"></div></div>
      <div class="panel gap" id="dCalc" hidden>
        <div class="head"><h2>레이스 연료 계산</h2><div class="filters" style="margin:0"><select id="dCalcT" aria-label="서킷"></select><select id="dCalcC" aria-label="차량"></select></div></div>
        <div class="fuelin">
          <label><span class="label">레이스 시간</span><span><input type="number" id="dCalcMin" min="1" max="1440"> 분</span></label>
          <div><span class="label">랩타임</span><span><input type="number" id="dCalcLm" min="0" max="59" aria-label="랩타임 분"> : <input type="number" id="dCalcLs" min="0" max="59.9" step="0.1" aria-label="랩타임 초"></span></div>
          <label><span class="label">랩당 연료</span><span><input type="number" id="dCalcPer" min="0.1" max="30" step="0.01"> L</span></label>
          <div><span class="label">여유 랩</span><span class="seg" id="dCalcSp">${[0, 1, 2, 3].map(n => `<button data-n="${n}">${n}</button>`).join('')}</span></div>
          <div class="fuelout" aria-live="polite"><span class="label">넣을 연료</span><div class="tile-v" id="dCalcOut">—</div><div class="sub" id="dCalcSub"></div></div>
        </div>
      </div>
      <div id="dWeekSlot"></div>
      <div class="panel gap" id="dFav" hidden><div class="head"><h2>자주 달린 조합</h2></div><div class="row cols4 gap favs" id="dFavCards"></div></div>
      <div class="tipline gap" id="dTip" hidden></div>
    </div>
    <div id="dLive">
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
        <div id="dGoalBox" hidden><div class="label" style="margin-top:14px">목표 랩타임</div><div class="big-v" id="dGoal">—</div><div class="sub" id="dGoalSub"></div></div>
      </div>
    </div>
    <div class="panel gap" id="dFuel" hidden><h2>레이스 연료</h2><div class="row cols4 gap" id="dFuelTiles"></div></div>
    <div class="panel gap"><h2 id="dLapsTitle">이번 세션 랩</h2><div id="dLaps"></div><div class="empty" id="dLapsEmpty">이번 세션에서 완주한 랩이 아직 없습니다.</div></div>
    <div class="panel gap" id="dFb" hidden>
      <div class="head"><h2 id="dFbTitle">방금 랩</h2><span class="fb-sum" id="dFbSum"></span></div>
      <div id="dFbList"></div>
    </div>
    </div>
    <div class="panel gap" id="dWeek">
      <div class="head"><h2 id="dWkTitle">이번 주 연습</h2>
        <div class="btns"><button class="btn sm" id="dWkPrev" title="지난주">◀</button><button class="btn sm" id="dWkNext" title="다음 주">▶</button></div></div>
      <div class="note" id="dWkRange"></div>
      <div class="row cols4 gap" id="dWkTiles"></div>
      <div class="wkdays" id="dWkDays"></div>
      <div id="dWkTbl"></div>
    </div>`);
  const box = $('#dSectors', el);
  box.innerHTML = [1, 2, 3].map(i => `<div class="inner sector"><div class="label">S${i}</div><div class="t">—</div><div class="s"></div><div class="prog"><i></i></div></div>`).join('');
  const sectors = $$('.sector', box);
  // 이번 주 연습은 메인 화면의 목표 아래로 옮긴다 (실시간 화면에서는 숨김)
  $('#dWeekSlot', el).append($('#dWeek', el));
  let home = null, homeMode = null, homeReq = 0;   // homeMode: 지금 메인 화면인지 (null = 아직 모름)
  $('#dLastDay', el).onclick = () => { const s = home?.last; if (s) tabs.analysis.goDate(s.track, s.car, s.date); };
  $('#dLastCmp', el).onclick = () => { const s = home?.last; if (s) { tabs.compare.preselect({ id: s.id, track: s.track, car: s.car }); show('compare'); } };
  const goCombo = c => { choose({ track: c.track, car: c.car }); tabs.records.stale = true; show('records'); };
  let data = null, ctx = null;   // ctx = 지금 보여 주는 서킷·차량·세션
  let wkBack = 0, wkReq = 0;      // 한 주 요약: 몇 주 전을 보는지
  $('#dWkPrev', el).onclick = () => { wkBack++; week(); };
  $('#dWkNext', el).onclick = () => { if (wkBack > 0) { wkBack--; week(); } };
  const mins = m => m >= 60 ? `${Math.floor(m / 60)}시간 ${m % 60}분` : `${m}분`;
  const minsU = m => m >= 60 ? `${Math.floor(m / 60)}<span class="u">시간</span> ${m % 60}<span class="u">분</span>` : `${m}<span class="u">분</span>`;
  /** 한 주 연습 요약 (월~일): 달린 날·랩·시간, 개인 최고를 갈아 치운 횟수, 서킷·차량별 표. */
  async function week() {
    const my = ++wkReq;
    let w; try { w = await api('week', { back: wkBack }); } catch { return; }
    if (my !== wkReq) return;
    const md = s => { const d = dayOf(s); return `${d.getMonth() + 1}월 ${d.getDate()}일`; };
    $('#dWkTitle', el).textContent = w.current ? '이번 주 연습' : wkBack === 1 ? '지난주 연습' : `${wkBack}주 전 연습`;
    $('#dWkRange', el).textContent = `${md(w.from)} (월) ~ ${md(w.to)} (일)`;
    $('#dWkPrev', el).disabled = !w.older; $('#dWkNext', el).disabled = wkBack === 0;
    const s = w.sum, p = w.prev;
    const vs = (a, b, unit = '') => b ? `<div class="sub">지난주 ${b}${unit} · <span class="${a > b ? 'green' : a < b ? 'bad' : ''}">${a > b ? '+' : a < b ? '−' : '±'}${Math.abs(a - b)}${unit}</span></div>` : '<div class="sub">지난주 기록 없음</div>';
    $('#dWkTiles', el).innerHTML = `
      <div class="card"><div class="label">달린 날</div><div class="tile-v">${s.days} <span class="dim" style="font-size:15px">/ 7</span></div>${vs(s.days, p.days, '일')}</div>
      <div class="card"><div class="label">달린 랩</div><div class="tile-v">${s.laps}</div>${vs(s.laps, p.laps, '랩')}</div>
      <div class="card"><div class="label">주행 시간</div><div class="tile-v">${minsU(s.minutes)}</div><div class="sub">유효 랩 ${s.clean}개</div></div>
      <div class="card"><div class="label">개인 최고 갱신</div><div class="tile-v ${w.pbs ? 'purple' : ''}">${w.pbs}<span class="u">번</span></div><div class="sub">${w.combos.filter(c => c.first).length ? `처음 달린 조합 ${w.combos.filter(c => c.first).length}개` : ''}</div></div>`;
    const top = Math.max(1, ...w.days.map(d => d.minutes));
    $('#dWkDays', el).innerHTML = w.days.map((d, i) => `<div class="wkday${d.future ? ' future' : ''}" title="${md(d.date)} · ${d.laps}랩 · ${mins(d.minutes)}">
      <div class="wkbar"><i style="height:${d.minutes ? Math.max(6, d.minutes / top * 100) : 0}%"></i></div>
      <b>${'월화수목금토일'[i]}</b><span>${d.laps ? `${d.laps}랩` : '—'}</span></div>`).join('');
    const box = $('#dWkTbl', el);
    if (!w.combos.length) { box.innerHTML = `<div class="empty">${w.current ? '이번 주에는 아직 달린 기록이 없습니다.' : '이 주에는 달린 기록이 없습니다.'}</div>`; return; }
    putTable(box, [{ t: '서킷 · 차량' }, { t: '랩', r: 1 }, { t: '유효', r: 1 }, { t: '이 주 최고', r: 1 }, { t: '개인 최고', r: 1 }],
      w.combos.map(c => {
        const gain = c.before != null && c.best != null ? c.best - c.before : null;
        return { c, cells: [{ v: `${trackKo(c.track, c.trackName)} · ${carName(c.car)}` }, { v: String(c.laps), cls: 'mono' }, { v: String(c.clean), cls: 'mono' },
          { v: lap(c.best), cls: 'mono ' + (c.pbs || c.first ? 'purple b' : '') },
          c.first ? { v: c.pbs ? `처음 달림 (${c.pbs}번 갱신)` : '처음 달림', cls: 'muted' } : gain != null && gain < 0 ? { v: `${delta(gain)} (${c.pbs}번 갱신)`, cls: 'mono green' } : { v: '그대로', cls: 'muted' }] };
      }), row => { choose(row.c); tabs.records.stale = true; show('records'); });
    box.insertAdjacentHTML('beforeend', '<div class="note">개인 최고 칸은 이 주가 시작되기 전 최고에서 얼마나 줄였는지입니다. 행을 누르면 전체 기록 탭으로 갑니다.</div>');
  }

  // ---- 출발 전 연료 계산기 ----
  // 랩타임과 랩당 연료는 최근 기록에서 채우고 고칠 수 있다. 기록에 연료가 없으면 전에 적은 값을 쓴다.
  let fc = null, fcSpare = 1, fcReq = 0, fcKey = null;
  const fcEl = { min: $('#dCalcMin', el), lm: $('#dCalcLm', el), ls: $('#dCalcLs', el), per: $('#dCalcPer', el) };
  const fcPick = comboPicker($('#dCalcT', el), $('#dCalcC', el), c => { choose(c); fuelFill(c); });
  fcEl.min.value = localStorage.getItem('fuelMin') || 60;
  function fuelCalc() {
    $$('#dCalcSp button', el).forEach(b => { b.classList.toggle('on', +b.dataset.n === fcSpare); b.setAttribute('aria-pressed', +b.dataset.n === fcSpare); });
    const min = +fcEl.min.value, ms = (+fcEl.lm.value * 60 + +fcEl.ls.value) * 1000, per = +fcEl.per.value;
    const out = $('#dCalcOut', el), sub = $('#dCalcSub', el);
    if (!(min > 0) || !(ms >= 10000) || !(per > 0)) { out.textContent = '—'; sub.textContent = !(min > 0) ? '레이스 시간을 적으세요' : !(ms >= 10000) ? '랩타임을 적으세요' : '랩당 연료를 적으세요'; return; }
    const laps = Math.ceil(min * 60000 / ms - 1e-9);
    out.innerHTML = `${Math.ceil((laps + fcSpare) * per - 1e-6)}<span class="u">L</span>`;
    sub.textContent = `${laps}랩${fcSpare ? ` + 여유 ${fcSpare}랩` : ''}`;
  }
  async function fuelFill(c) {
    const my = ++fcReq, key = `${c.track}|${c.car}`;
    let d; try { d = await api('fuel', { track: c.track, car: c.car }); } catch { return; }
    if (my !== fcReq) return;
    fc = c; if (PC || fcKey == null) fcSpare = d.spare;
    const now = `${key}|${d.lapMs}|${d.per}`;
    if (now !== fcKey) {      // 같은 기록이면 적어 둔 값을 지우지 않는다
      fcKey = now;
      const t = d.lapMs == null ? null : Math.round(d.lapMs / 100);
      fcEl.lm.value = t == null ? '' : Math.floor(t / 600); fcEl.ls.value = t == null ? '' : (t % 600 / 10).toFixed(1);
      fcEl.per.value = d.per ?? localStorage.getItem('fuelPer:' + key) ?? '';
    }
    fuelCalc();
  }
  for (const i of Object.values(fcEl)) i.oninput = () => {
    if (i === fcEl.min) localStorage.setItem('fuelMin', i.value);
    if (i === fcEl.per && fc) localStorage.setItem(`fuelPer:${fc.track}|${fc.car}`, i.value);
    fuelCalc();
  };
  $$('#dCalcSp button', el).forEach(b => b.onclick = () => { fcSpare = +b.dataset.n; fuelCalc(); if (PC) set('fuelSpare', fcSpare); });

  /** 레이스 중: 완주까지 필요한 연료. */
  let fuelHtml = '';
  function fuelLive(f) {
    $('#dFuel', el).hidden = !f;
    if (!f) return;
    const L = '<span class="u">L</span>', ink = f.end < 0 ? 'bad' : f.add > 0 ? '' : 'green';
    const card = (t, v, sub, cls = '') => `<div class="card"><div class="label">${t}</div><div class="tile-v ${cls}">${v}</div><div class="sub">${sub}</div></div>`;
    const h = card('남은 연료', f.now.toFixed(1) + L, `랩당 ${f.per.toFixed(2)}L`)
      + card('완주까지', f.laps.toFixed(1) + '<span class="u">랩</span>', `${f.need.toFixed(1)}L 필요`)
      + card('완주 때 남을 연료', f.end.toFixed(1).replace('-', '−') + L, f.end < 0 ? '모자람' : '', ink)
      + card('더 넣을 연료', f.add + L, f.spare ? `여유 ${f.spare}랩 포함` : '', ink);
    if (h !== fuelHtml) $('#dFuelTiles', el).innerHTML = fuelHtml = h;
  }

  /** 메인 화면 채우기. */
  async function loadHome() {
    const my = ++homeReq;
    let h; try { [h] = await Promise.all([api('home'), loadCombos()]); } catch { return; }
    if (my !== homeReq) return;
    home = h;
    $('#dCalc', el).hidden = !combos?.list.length;
    { const c = fcPick.set(chosenIndex()); if (c) fuelFill(c); }
    const s = h.last;
    $('#dHomeEmpty', el).hidden = !!s; $('#dLast', el).hidden = !s;
    $('#dLastCmp', el).hidden = !s || s.clean < 2;   // 비교하려면 유효 랩이 두 개는 있어야
    if (s) {
      $('#dLastSub', el).textContent = `${s.when} · ${trackKo(s.track, s.trackName)} · ${carName(s.car)} · ${s.session}`;
      const pbSub = s.newPb ? '<div class="sub purple b">이 세션에서 새 개인 최고</div>'
        : s.best != null && s.pb != null ? `<div class="sub">개인 최고 대비 <span class="mono">${delta(s.best - s.pb)}</span></div>` : '';
      $('#dLastTiles', el).innerHTML = `
        <div class="card"><div class="label">세션 최고</div><div class="tile-v purple">${lap(s.best)}</div>${pbSub}</div>
        <div class="card"><div class="label">${s.topN > 1 ? `빠른 ${s.topN}랩 평균` : '빠른 랩 평균'}</div><div class="tile-v">${s.topN > 1 ? lap(s.top5) : '—'}</div>${s.topN > 1 ? '' : '<div class="sub">유효 랩 2개부터</div>'}</div>
        <div class="card"><div class="label">유효 랩 / 달린 랩</div><div class="tile-v">${s.clean} <span class="dim" style="font-size:15px">/ ${s.laps}</span></div>
          ${s.aborts ? `<div class="sub">다시 시작 ${s.aborts}번</div>` : ''}</div>
        <div class="card"><div class="label">개인 최고</div><div class="tile-v">${lap(s.pb)}</div><div class="sub">${s.pbWhen || ''}</div></div>`;
      const note = $('#dLastNote', el); note.hidden = !s.note; note.textContent = s.note || '';
    }
    // 목표까지: 정해 둔 목표마다 개인 최고에서 남은 시간
    $('#dGoals', el).hidden = !h.goals.length;
    putTable($('#dGoalsTbl', el), [{ t: '서킷 · 차량' }, { t: '남은 시간', r: 1 }, { t: '목표', r: 1 }, { t: '개인 최고', r: 1 }],
      h.goals.map(g => {
        const gap = g.pb != null ? g.pb - g.target : null;
        return { g, cells: [{ v: `${trackKo(g.track, g.trackName)} · ${carName(g.car)}`, cls: 'wrapcell' },
          gap == null ? { v: '—', cls: 'muted' } : gap <= 0 ? { v: '달성', cls: 'green b' } : { v: `${(gap / 1000).toFixed(3)}초`, h: `${(gap / 1000).toFixed(3)}<span class="u">초</span>`, cls: 'mono b' },
          { v: lap(g.target), cls: 'mono' }, { v: lap(g.pb), cls: 'mono purple' }] };
      }), row => goCombo(row.g));
    // 자주 달린 조합: 누르면 그 조합의 전체 기록
    $('#dFav', el).hidden = !h.favorites.length;
    $('#dFavCards', el).innerHTML = h.favorites.map((f, i) => `<button class="card fav" data-i="${i}">
      <div class="label">${esc(trackKo(f.track, f.trackName))}</div><div class="fav-car">${esc(carName(f.car))}</div>
      <div class="tile-v purple" style="font-size:20px">${lap(f.best)}</div><div class="sub">${f.laps}랩 · 마지막 ${esc(f.when)}</div></button>`).join('');
    $$('.fav', el).forEach(b => b.onclick = () => goCombo(h.favorites[+b.dataset.i]));
    // 도감 추천: 아직 안 달려 본 서킷 하나 (날마다 바뀜)
    const tip = $('#dTip', el);
    const driven = new Set((combos?.list || []).map(c => c.track));
    const fresh = typeof WIKI === 'undefined' ? [] : Object.keys(WIKI).filter(k => !driven.has(k));
    tip.hidden = !fresh.length;
    if (fresh.length) {
      const k = fresh[Math.floor(Date.now() / 86400000) % fresh.length];
      tip.innerHTML = `<span class="muted">아직 안 달려 본 서킷</span> <b>${esc(WIKI[k].ko)}</b> <span class="muted">· ${esc(WIKI[k].one)}</span> <button class="btn sm">도감에서 보기</button>`;
      $('button', tip).onclick = () => tabs.wiki.goTrack(k);
    }
    week();
  }

  async function load() {
    if (homeMode) return loadHome();
    const q = ctx ? { track: ctx.track, car: ctx.car, session: ctx.sessionId ?? '' } : {};
    try { data = await api('drive', q); } catch { return; }
    if (!ctx && data.track) ctx = { track: data.track, car: data.car, sessionId: data.sessionId, last: true };
    $('#dSessBest', el).textContent = lap(data.best);
    $('#dSessBestSub', el).textContent = data.best != null ? `랩 ${data.bestLap}` : '';
    $('#dPb', el).textContent = lap(data.pb?.ms);
    $('#dPbSub', el).textContent = data.pb?.at || '';
    $('#dIdeal', el).textContent = lap(data.ideal);
    $('#dIdealSub', el).textContent = data.ideal == null ? '' : data.idealMini ? '미니 섹터 25개 최고의 합' : '섹터별 최고의 합';
    $('#dGoalBox', el).hidden = data.target == null;
    if (data.target != null) {
      $('#dGoal', el).textContent = lap(data.target);
      const g = data.pb ? data.pb.ms - data.target : null;
      $('#dGoalSub', el).innerHTML = g == null ? '' : g <= 0 ? '<span class="green">개인 최고로 달성</span>' : `개인 최고에서 <span class="mono">${(g / 1000).toFixed(3)}</span>초 남음`;
    }
    $('#dLapsTitle', el).textContent = data.lastSession && ctx?.last ? `지난 세션 랩 · ${data.lastSession}` : '이번 세션 랩';
    // 다시 시작한 랩(시간 없음)도 일어난 순서대로 끼운다 (최근이 위)
    const rows = [...data.laps, ...(data.aborts || []).map(a => ({ ...a, abort: true }))]
      .sort((a, b) => b.ts < a.ts ? -1 : b.ts > a.ts ? 1 : (b.lap || 0) - (a.lap || 0));
    putTable($('#dLaps', el), LAP_COLS, rows.map(l => ({ cells: l.abort ? abortCells(l) : lapCells(l, data.best, data.bestSectors) })));
    $('#dLaps', el).hidden = !rows.length;
    $('#dLapsEmpty', el).hidden = !!rows.length;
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
    const names = cornerNames(data.track, f.corners);
    list.innerHTML = f.items.map(i => `
      <div class="fb-item click" data-n="${i.n}">
        <div class="fb-c">${esc(cornerLabel(i.n, names))} <span class="muted">· ${i.left ? '좌' : '우'}</span></div>
        <div class="fb-t mono b ${f.newPb ? 'green' : 'bad'}">${f.newPb ? '−' : '+'}${(i.ms / 1000).toFixed(3)}</div>
        <div class="fb-r">${i.reasons.length ? esc(i.reasons.join(' · ')) : '<span class="dim">뚜렷한 원인 없음 (라인 차이일 수 있음)</span>'}</div>
      </div>`).join('') + `<div class="note">${f.newPb ? '이전 개인 최고보다 많이 줄인 코너입니다. 원인은 이전 최고 랩 쪽에서 본 것입니다. 코너를 누르면 비교 탭에서 두 랩의 그 코너를 보여 줍니다.' : '개인 최고 랩보다 많이 잃은 코너와 그 까닭입니다. 코너를 누르면 비교 탭에서 두 랩의 그 코너를 보여 줍니다.'}</div>`;
    $$('.fb-item', list).forEach(r => r.onclick = () => tabs.compare.openPair({ track: data.track, car: data.car, a: f.refId, b: f.lapId, n: +r.dataset.n }));
  }

  function tick() {
    const s = live, driving = s.state === 'live' || s.state === 'pause';
    // 트랙에 나가면 실시간 화면, 아니면 메인 화면 (바뀌는 순간 새로 채운다: 세션을 끝내고 나오면 방금 세션 요약)
    if (homeMode !== !driving) {
      homeMode = !driving;
      $('#dHome', el).hidden = !homeMode; $('#dLive', el).hidden = homeMode;
      if (homeMode) { ctx = null; loadHome(); } else load();
    }
    if (homeMode) return;
    if (driving && s.track) {
      if (!ctx || ctx.last || ctx.track !== s.track || ctx.car !== s.car || (s.sessionId != null && ctx.sessionId !== s.sessionId)) {
        ctx = { track: s.track, car: s.car, sessionId: s.sessionId };
        load();
      }
    }
    $('#dTrack', el).textContent = driving ? trackKo(s.track, s.trackName) : data?.track ? trackKo(data.track, data.trackName) : '—';
    $('#dCar', el).textContent = driving ? carName(s.car) : data?.car ? carName(data.car) : '—';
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
      replay: '리플레이는 기록하지 않습니다.', pause: '일시정지 중', off: 'PC 프로그램에 연결할 수 없습니다. PC에서 URIGG 랩노트가 켜져 있는지 확인하세요.',
    })[s.state] || '';
    const dl = $('#dDelta', el);
    if (driving && s.delta != null) { dl.textContent = delta(s.delta); dl.style.color = s.delta <= 0 ? C.green : C.invalid; $('#dDeltaLabel', el).hidden = false; }
    else { dl.textContent = ''; $('#dDeltaLabel', el).hidden = true; }
    fuelLive(driving ? s.fuel : null);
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
