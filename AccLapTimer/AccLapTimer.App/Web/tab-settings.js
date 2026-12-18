'use strict';
// ---------- 설정 ----------
tabs.settings = (() => {
  const el = page('settings', `
    <div class="readonly" id="stRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 설정을 바꾸려면 PC의 랩타임 기록기 창에서 하세요.</div>
    <div class="panel"><h2>기록 파일</h2>
      <div class="inner mono" id="stDb" style="font-size:13px;word-break:break-all;margin-top:12px"></div>
      <div class="btns pc" style="margin-top:12px"><button class="btn" data-do="changeDb">변경…</button><button class="btn" data-do="openFolder">폴더 열기</button></div></div>
    <div class="panel gap"><h2>게임</h2>
      <div class="opt"><div><div class="t">기록할 게임</div><div class="d">아세토코르사(원래 버전)는 시험 중입니다.</div></div>
        <select id="stGame"><option value="auto">자동 (켜진 게임)</option><option value="acc">ACC</option><option value="ac">아세토코르사</option></select></div>
    </div>
    <div class="panel gap"><h2>기록과 화면</h2>
      ${opt('saveTraces', '주행 기록 저장', '끄면 새 랩은 비교와 코너 분석을 할 수 없습니다.')}
      ${opt('alwaysOnTop', '항상 위에 표시', '')}
      ${opt('widget', '타이밍 위젯', '게임 위에 안 보이면 게임을 창 모드(테두리 없음)로 바꿔 주세요.')}
      ${opt('autoStart', 'Windows 시작 시 자동 실행', '')}
      ${opt('pbSound', '개인 최고 갱신 시 알림음', '', '<button class="btn pc" data-do="chime">미리 듣기</button>')}
      ${opt('purpleSound', '퍼플 섹터 알림음', '', '<button class="btn pc" data-do="purple">미리 듣기</button>')}
    </div>
    <div class="panel gap"><h2>휴대폰·태블릿 연결</h2>
      ${opt('dashEnabled', '다른 기기에서 접속 허용', '')}
      <div class="warn" id="stLanError" hidden></div>
      <div id="stLan" hidden>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">휴대폰 대시보드</div><div class="url" id="stDash"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stDash">주소 복사</button><button class="btn pc" data-do="openDash">이 PC에서 열어 보기</button><button class="btn" data-qr="Dash">QR 코드 보기</button></div>
        </div><div class="qr" id="stQrDashBox" hidden><img id="stQrDash" alt="대시보드 QR 코드"></div></div></div>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">앱 화면</div><div class="url" id="stApp"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stApp">주소 복사</button><button class="btn pc" data-do="newKey">접속 키 새로 만들기</button><button class="btn" data-qr="App">QR 코드 보기</button></div>
        </div><div class="qr" id="stQrAppBox" hidden><img id="stQrApp" alt="앱 화면 QR 코드"></div></div></div>
        <div class="warn" id="stMore" hidden></div>
        <div class="muted" id="stClients" style="font-size:13px;margin-top:10px"></div>
        <div class="filters pc" style="margin-top:14px"><span class="muted">포트</span><input type="number" id="stPort" min="1024" max="65535" style="width:96px"><button class="btn" id="stPortApply">적용</button></div>
        <div class="tips">· 휴대폰과 이 PC가 같은 와이파이에 있어야 합니다.<br>
          · 접속이 안 되면 Windows 방화벽에서 이 프로그램을 허용해 주세요.</div>
      </div>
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
    if (b.dataset.do === 'newKey' && !confirm('접속 키를 새로 만들면 지금 쓰던 주소와 QR 코드로는 더 이상 접속할 수 없습니다. 다른 기기는 새 주소로 다시 접속해야 합니다. 계속할까요?')) return;
    b.disabled = true; const r = await act(b.dataset.do); b.disabled = false;
    // 키가 바뀌면 옛 키로는 아무것도 못 불러오므로 새 키로 이 화면을 다시 연다.
    if (r?.key) { const q = new URLSearchParams(location.search); q.set('k', r.key); q.set('tab', 'settings'); localStorage.setItem('appKey', r.key); location.replace(`${location.pathname}?${q}`); return; }
    load();
  };
  for (const b of $$('[data-copy]', el)) b.onclick = async () => {
    const t = $('#' + b.dataset.copy, el).textContent;
    try { await navigator.clipboard.writeText(t); toast('주소를 복사했습니다.'); }
    catch { if (PC) { await act('copy', { text: t }); toast('주소를 복사했습니다.'); } }
  };
  // QR 코드는 누를 때만, 한 번에 하나만 보인다 (두 개가 같이 있으면 다른 쪽을 잘못 찍기 쉽다)
  let qrOpen = null;
  function showQr() {
    for (const k of ['Dash', 'App']) {
      $(`#stQr${k}Box`, el).hidden = qrOpen !== k;
      $(`[data-qr="${k}"]`, el).textContent = qrOpen === k ? 'QR 코드 닫기' : 'QR 코드 보기';
    }
  }
  for (const b of $$('[data-qr]', el)) b.onclick = () => { qrOpen = qrOpen === b.dataset.qr ? null : b.dataset.qr; showQr(); };
  const gameSel = $('#stGame', el);
  gameSel.disabled = !PC;
  gameSel.onchange = async () => { await set('gameMode', gameSel.value); load(); };
  $('#stPortApply', el).onclick = async () => { await set('port', $('#stPort', el).value); load(); };

  async function load() {
    const s = settings = await api('settings');
    $('#stDb', el).textContent = s.dbPath;
    $('#stGame', el).value = s.gameMode || 'auto';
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
    const g = gameName();
    c.textContent = ({ wait: `연결 안 됨 (${g} 대기 중)`, menu: `${g} 연결됨 · 메뉴`, replay: `${g} 연결됨 · 리플레이`, pause: `${g} 연결됨 · 일시정지`, live: `${g} 연결됨 · 주행 중`, off: 'PC 프로그램과 연결 끊김' })[st] || '';
    c.style.color = st === 'wait' || st === 'off' ? C.muted : C.green;
  }
  return { el, load, tick };
})();
