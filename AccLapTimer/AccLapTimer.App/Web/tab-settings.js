'use strict';
// ---------- 설정 ----------
tabs.settings = (() => {
  const el = page('settings', `
    <div class="readonly" id="stRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 설정을 바꾸려면 PC의 URIGG 랩노트 창에서 하세요.</div>
    <div class="panel"><h2>기록 파일</h2>
      <div class="inner mono" id="stDb" style="font-size:13px;word-break:break-all;margin-top:12px"></div>
      <div class="btns pc" style="margin-top:12px"><button class="btn" data-do="changeDb">변경…</button><button class="btn" data-do="openFolder">폴더 열기</button></div></div>
    <div class="panel gap"><h2>게임</h2>
      <div class="opt"><div><div class="t">기록할 게임</div><div class="d">AC1은 시험 중입니다.</div></div>
        <select id="stGame"><option value="auto">자동 (켜진 게임)</option><option value="acc">ACC</option><option value="ac">AC1</option></select></div>
    </div>
    <div class="panel gap"><h2>기록과 화면</h2>
      ${opt('saveTraces', '주행 기록 저장', '끄면 새 랩은 비교와 코너 분석을 할 수 없습니다.')}
      ${opt('alwaysOnTop', '항상 위에 표시', '')}
      ${opt('autoStart', 'Windows 시작 시 자동 실행', '')}
      ${opt('pbSound', '개인 최고 갱신 시 알림음', '', '<button class="btn pc" data-do="chime">미리 듣기</button>')}
      ${opt('purpleSound', '퍼플 섹터 알림음', '', '<button class="btn pc" data-do="purple">미리 듣기</button>')}
    </div>
    <div class="panel gap"><h2>업데이트</h2>
      <div class="opt" style="margin-top:14px"><div><div class="t" id="stVersion"></div><div class="d" id="stUpdate"></div></div><button class="btn pc" id="stUpdateBtn" data-do="update">업데이트 확인</button></div>
      ${opt('autoUpdate', '자동 업데이트', '')}
    </div>
    <div class="panel gap"><h2>정보</h2><div class="opt" style="margin-top:14px"><div class="muted">게임 연결</div><div id="stConn"></div></div></div>`, true);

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
  for (const b of $$('[data-do]', el)) b.onclick = async () => {
    b.disabled = true; await act(b.dataset.do); b.disabled = false;
    load();
  };
  const gameSel = $('#stGame', el);
  gameSel.disabled = !PC;
  gameSel.onchange = async () => { await set('gameMode', gameSel.value); load(); };

  async function load() {
    const s = settings = await api('settings');
    $('#stDb', el).textContent = s.dbPath;
    $('#stGame', el).value = s.gameMode || 'auto';
    for (const i of $$('input[data-set]', el)) {
      const v = s[i.dataset.set];
      i.checked = !!v;
      if (i.dataset.set === 'autoStart' && v == null) i.disabled = true;
    }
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
    const g = gameName();
    c.textContent = ({ wait: `연결 안 됨 (${g} 대기 중)`, menu: `${g} 연결됨 · 메뉴`, replay: `${g} 연결됨 · 리플레이`, pause: `${g} 연결됨 · 일시정지`, live: `${g} 연결됨 · 주행 중`, off: 'PC 프로그램과 연결 끊김' })[st] || '';
    c.style.color = st === 'wait' || st === 'off' ? C.muted : C.green;
  }
  return { el, load, tick };
})();
