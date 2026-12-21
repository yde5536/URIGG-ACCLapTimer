'use strict';
// ---------- 하루 ----------
tabs.analysis = (() => {
  const el = page('analysis', `
    <div class="adate"><span id="aDate"></span><span class="adate-note" id="aNoToday" hidden>오늘은 아직 기록 없음</span></div>
    <div class="filters"><span class="label">서킷</span><select class="trk" id="aTrack"></select><span class="label">차량</span><select class="wide" id="aCombo"></select></div>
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
      <div class="panel gap">
        <h2>이날 랩</h2>
        <div id="aDayHas"><canvas id="aTrend" style="margin-top:12px;height:220px"></canvas><div id="aSess"></div></div>
        <div class="empty" id="aDayEmpty" hidden>이날은 달린 랩이 없습니다.</div>
      </div>
      ${potHtml('aPot', '이날 랩들로: 코너마다 이날 최고 기록을 모으면 이날 가장 빠른 랩보다 줄일 수 있는 시간. 행을 누르면 아래 지도에서 그 코너를 보여 줍니다.')}
      <div class="panel gap">
        <h2>코너별 꾸준함</h2>
        <div class="note" id="aSpreadNote"></div>
        <div id="aSpread"></div>
      </div>
      ${offHtml('aOff')}
    </div>`);
  const sel = $('#aCombo', el), off = new OffMap($('#aOffMap', el)), trendChart = new TrendChart($('#aTrend', el));
  trendChart.timeLabels = true; trendChart.bestLabel = '이날 최고';
  // 세션마다: 한 줄로 접혀 있고 줄을 누르면 랩 표가 펼쳐진다. 버튼은 비교하기 · 삭제 (삭제는 PC에서만)
  const openSess = new Set();   // 펼친 세션 (새 랩이 들어와 다시 그려도 유지)
  $('#aSess', el).addEventListener('click', async e => {
    const b = e.target.closest('button[data-sid]');
    if (!b) {
      const s = e.target.closest('.sess-head')?.parentElement; if (!s) return;
      const open = s.classList.toggle('open'), key = s.dataset.key;
      open ? openSess.add(key) : openSess.delete(key);
      return;
    }
    const id = +b.dataset.sid;
    if (b.dataset.act === 'note') {
      const v = prompt('세션 메모 (세팅을 바꾼 것, 날씨·타이어 상태 등). 비우면 지웁니다.', notes[id] ?? '');
      if (v != null && await act('setNote', { id, note: v.slice(0, 500) })) show2();
      return;
    }
    if (b.dataset.act === 'cmp') { tabs.compare.preselect({ id, track: picked.track, car: picked.car }); show('compare'); return; }
    if (!confirm(`${b.dataset.title} 세션과 랩 ${b.dataset.n}개를 지울까요?\n지운 기록은 되돌릴 수 없습니다.`)) return;
    await act('deleteSession', { id });
  });
  const cal = new Calendar($('#aCal', el), d => { date = d; show2(); });
  let picked = null, date = '', runDays = [];   // date: '' = 기본 (오늘, 오늘 기록이 없으면 마지막으로 달린 날)
  const picker = comboPicker($('#aTrack', el), sel, c => { picked = c; choose(c); show2(); });
  $('#aToday', el).onclick = () => { date = ymd(new Date()); show2(); };
  $('#aYday', el).onclick = () => { const y = new Date(); y.setDate(y.getDate() - 1); date = ymd(y); show2(); };
  $('#aPrevRun', el).onclick = () => { const x = runDays.filter(d => d < cur).pop(); if (x) { date = x; show2(); } };
  $('#aNextRun', el).onclick = () => { const x = runDays.find(d => d > cur); if (x) { date = x; show2(); } };
  let cur = '';
  async function load() {
    await loadCombos();
    picked = picker.set(chosenIndex());
    $('#aEmpty', el).hidden = !!picked; $('#aBody', el).hidden = !picked;
    if (picked) show2();
  }
  // 다른 탭(전체 기록의 성장 기록 표)에서 날짜를 눌러 들어올 때
  function goDate(track, car, d) { choose({ track, car }); date = d; tabs.analysis.stale = true; show('analysis'); }
  let req = 0, notes = {};   // 날짜를 빨리 여러 번 바꾸면 늦게 온 옛 응답이 새 화면을 덮지 않게
  async function show2() {
    const my = ++req;
    const d = await api('day', { track: picked.track, car: picked.car, date });
    if (my !== req) return;
    const t = d.day, td = dayOf(t.date);
    notes = d.notes || {};
    cur = t.date; runDays = d.dates.filter(x => x.laps > 0 || x.aborts > 0).map(x => x.date);
    $('#aDate', el).innerHTML = `${td.getFullYear()}년 ${td.getMonth() + 1}월 ${td.getDate()}일 <span class="wd">${WD[td.getDay()]}요일</span>`;
    $('#aNoToday', el).hidden = !d.noToday;
    cal.set(d.dates, t.date);
    $('#aPrevRun', el).disabled = !runDays.some(x => x < cur); $('#aNextRun', el).disabled = !runDays.some(x => x > cur);
    const w = t.today ? '오늘' : '이날', pv = d.prev, ab = d.aborts || [];
    $('#aDayTitle', el).textContent = t.today ? '오늘 기록' : `${td.getMonth() + 1}월 ${td.getDate()}일 기록`;
    const vs = (v, p) => v == null || p == null ? '' : `<div class="sub">지난번 대비 <span class="mono b ${v < p ? 'green' : v > p ? 'bad' : ''}">${delta(v - p)}</span></div>`;
    $('#aTiles', el).innerHTML = `
      <div class="card"><div class="label">${w} 달린 랩</div><div class="tile-v mono">${t.all}</div><div class="sub">무효 랩 포함 · 아웃·인 랩 제외${ab.length ? ` · 다시 시작한 랩 ${ab.length}번 별도` : ''}</div></div>
      <div class="card"><div class="label">${w} 유효 랩</div><div class="tile-v mono green">${t.clean}</div></div>
      <div class="card"><div class="label">${w} 최고</div><div class="tile-v mono purple">${lap(t.best)}</div>${vs(t.best, pv?.best)}</div>
      <div class="card"><div class="label">빠른 ${t.topN || 5}랩 평균</div><div class="tile-v mono">${lap(t.top5)}</div>${vs(t.top5, pv?.top5)}</div>`;
    if (pv) { const q = dayOf(pv.date); $('#aPrevNote', el).textContent = `지난번에 달린 날 ${q.getMonth() + 1}월 ${q.getDate()}일 (${WD[q.getDay()]}): 최고 ${lap(pv.best)} · 빠른 ${pv.topN}랩 평균 ${lap(pv.top5)}`; }
    else $('#aPrevNote', el).textContent = '이전에 달린 날이 없습니다.';
    // 이날 랩: 그래프 + 세션별로 묶은 표
    const has = t.laps.length > 0 || ab.length > 0;
    $('#aDayHas', el).hidden = !has; $('#aDayEmpty', el).hidden = has;
    trendChart.set(t.laps);
    const bs = [0, 1, 2].map(i => { const v = t.laps.filter(l => l.valid && l.s[i] != null).map(l => l.s[i]); return v.length ? Math.min(...v) : null; });
    const groups = [];
    // 다시 시작한 랩(시간 없음)도 일어난 순서대로 끼운다
    const items = [...t.laps, ...ab.map(a => ({ ...a, abort: true }))].sort((x, y) => x.ts < y.ts ? -1 : x.ts > y.ts ? 1 : 0);
    for (const l of items) {
      const g = groups.at(-1);
      if (g && g.id === l.sessionId) (l.abort ? g.ab : g.laps).push(l), g.rows.push(l);
      else groups.push({ id: l.sessionId, laps: l.abort ? [] : [l], ab: l.abort ? [l] : [], rows: [l] });
    }
    const box = $('#aSess', el);
    box.innerHTML = groups.map((g, k) => {
      const f = g.rows[0], clean = g.laps.filter(l => l.clean), best = clean.length ? Math.min(...clean.map(l => l.ms)) : null;
      const title = `${hm(f.at)} ${f.session}`;
      const btns = g.id == null ? '' : `<div class="btns"><button class="btn sm" data-act="cmp" data-sid="${g.id}">이 세션 랩 비교</button>` +
        (PC ? `<button class="btn sm" data-act="note" data-sid="${g.id}">${notes[g.id] ? '메모 고치기' : '메모'}</button><button class="btn sm danger" data-act="del" data-sid="${g.id}" data-n="${g.laps.length}" data-title="${esc(title)}">세션 삭제</button>` : '') + '</div>';
      const key = `${t.date}|${g.id ?? k}`, open = openSess.has(key) || groups.length === 1;
      return `<div class="sess${open ? ' open' : ''}" data-key="${key}"><div class="sess-head"><div><i class="sess-arrow">▸</i><b>${esc(title)}</b> <span class="muted">· 랩 ${g.laps.length} · 유효 ${clean.length}${g.ab.length ? ` · 다시 시작 ${g.ab.length}` : ''}${best != null ? ` · 최고 <span class="mono purple">${lap(best)}</span>` : ''}</span></div>${btns}</div>${g.id != null && notes[g.id] ? `<div class="sess-note">${esc(notes[g.id])}</div>` : ''}<div class="sess-tbl" data-k="${k}"></div></div>`;
    }).join('');
    groups.forEach((g, k) => {
      const cond = g.laps.some(l => l.cond);   // 조건을 저장하기 전(1.13.0 전)의 세션은 칸을 만들지 않는다
      putTable($(`.sess-tbl[data-k="${k}"]`, box), [{ t: '시각' }, ...LAP_COLS, ...(cond ? COND_COLS : [])],
        g.rows.map(l => ({ cells: [{ v: l.at.slice(11), cls: 'muted' }, ...(l.abort ? abortCells(l) : lapCells(l, t.best, bs)), ...(cond ? condCells(l.cond) : [])] })));
    });
    // 지도를 먼저 채운다: 코너 이름(namesOf)을 지도 데이터로 붙이므로
    offFill(el, 'aOff', off, d.offtrack, (o, pts) => !o ? '' : pts.length ? `이날 랩이 무효가 된 위치 ${pts.length}번${o.aborted ? ` (다시 시작한 랩 ${o.aborted}번 포함)` : ''}. 까닭은 무효가 되기 전까지의 주행을 유효 랩과 견줘, 무효 랩 대부분에서 되풀이된 차이만 적습니다. 행을 누르면 지도에서 그 코너를 보여 줍니다.` : '이날 기록된 트랙 이탈이 없습니다.');
    potFill(el, 'aPot', d.potential, '이날 주행 기록이 있는 유효 랩이 없습니다.', off);
    // 코너별 꾸준함: 흔들림(±)이 큰 코너부터
    const rows = [...(d.spread || [])].sort((x, y) => y.sd - x.sd), worst = rows.slice(0, 3).map(r => r.n);
    $('#aSpreadNote', el).textContent = d.spreadLaps >= 3
      ? `이날 유효 랩 ${d.spreadLaps}개로, 코너마다 걸린 시간이 랩마다 얼마나 흔들렸는지. 흔들림이 큰 코너가 실수가 잦은 곳입니다. 행을 누르면 아래 지도에서 그 코너를 보여 줍니다.`
      : '이날 주행 기록이 있는 유효 랩이 3개 이상이어야 볼 수 있습니다.';
    putTable($('#aSpread', el), [{ t: '코너' }, { t: '흔들림 (±)', r: 1 }, { t: '평균 − 최고', r: 1 }, { t: '브레이크 시점 흔들림', r: 1 }, { t: '최저 속도 흔들림', r: 1 }],
      rows.map(r => ({ n: r.n, cells: [
        { v: `${cornerLabel(r.n, namesOf(off.d))} · ${r.left ? '좌' : '우'}`, cls: worst.includes(r.n) ? 'b' : 'muted' },
        { v: `±${(r.sd / 1000).toFixed(3)}`, cls: 'mono ' + (worst.includes(r.n) ? 'b orange' : '') },
        { v: `${((r.mean - r.best) / 1000).toFixed(3)}`, cls: 'mono' },
        { v: r.brakeSd == null ? '—' : `±${Math.round(r.brakeSd)} m`, cls: 'mono' },
        { v: `±${r.minSd.toFixed(1)} km/h`, cls: 'mono' },
      ] })), row => goCorner(off, row.n));
    $('#aSpread', el).hidden = !rows.length;
  }
  return { el, load, goDate, combo: true };
})();
