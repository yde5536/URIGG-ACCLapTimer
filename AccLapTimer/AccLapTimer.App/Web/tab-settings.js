'use strict';
// ---------- 설정 ----------
tabs.settings = (() => {
  const el = page('settings', `
    <div class="readonly" id="stRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 설정을 바꾸려면 PC의 URIGG 랩노트 창에서 하세요.</div>
    <div class="panel"><h2>기록 파일</h2>
      <div class="inner mono" id="stDb" style="font-size:13px;word-break:break-all;margin-top:12px"></div>
      <div class="btns pc" style="margin-top:12px"><button class="btn" data-do="changeDb">변경…</button><button class="btn" data-do="openFolder">폴더 열기</button></div></div>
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
    <div class="panel gap"><h2>LED 패널</h2>
      ${opt('ledEnabled', 'USB로 연결한 LED 패널 쓰기', '')}
      <div class="muted" id="stLedLink" style="font-size:13px;margin-top:8px"></div>
      <div class="led"><canvas id="stLed" role="img" aria-label="LED 패널 미리보기"></canvas>
        <div><div class="label">미리보기</div><div class="t" id="stLedLabel"></div>
          <div class="btns pc" id="stLedDemo"></div></div></div>
      <div class="opt pc"><div><div class="t">밝기</div></div><input type="range" id="stLedBright" min="5" max="100" step="5" aria-label="LED 밝기" data-led><span class="mono" id="stLedBrightV" style="width:44px;text-align:right"></span></div>
      ${opt('ledClock', '쉬는 동안 시계 보이기', '')}
      <div class="opt pc"><div><div class="t">방향 맞추기</div><div class="d">방향 확인을 누르고, 패널의 화살표가 위를 가리킬 때까지 돌려 주세요. 그림이 깨져 보이면 지그재그를 바꿔 주세요.</div></div>
        <button class="btn" data-demo="dir">방향 확인</button><button class="btn" id="stLedRotate">90도 돌리기</button></div>
      ${opt('ledZigzag', '지그재그로 이어진 패널', '')}
    </div>
    <div class="panel gap"><h2>업데이트</h2>
      <div class="opt" style="margin-top:14px"><div><div class="t" id="stVersion"></div><div class="d" id="stUpdate"></div></div><button class="btn pc" id="stUpdateBtn" data-do="update">업데이트 확인</button></div>
      ${opt('autoUpdate', '자동 업데이트', '')}
    </div>
    <div class="panel gap"><h2>정보</h2><div class="opt" style="margin-top:14px"><div class="muted">ACC 공유 메모리</div><div id="stConn"></div></div></div>`, true);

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
  $('#stPortApply', el).onclick = async () => { await set('port', $('#stPort', el).value); load(); };

  // ---- LED 패널 미리보기: 설정을 보고 있는 동안만 받는다 ----
  const DEMOS = [['left', '왼쪽 차'], ['right', '오른쪽 차'], ['both', '양쪽 차'], ['yellow', '노란 깃발'], ['yellowcar', '깃발 + 옆 차'], ['blue', '파란 깃발'],
    ['checkered', '체커 깃발'], ['invalid', '랩 무효'], ['shift', '변속'], ['sector', '섹터'], ['pit', '피트 리미터'], ['fuel', '연료 부족'], ['clock', '시계']];
  $('#stLedDemo', el).innerHTML = DEMOS.map(([k, n]) => `<button class="btn sm" data-demo="${k}">${n}</button>`).join('');
  for (const b of $$('[data-demo]', el)) b.onclick = () => act('ledDemo', { name: b.dataset.demo });
  $('#stLedRotate', el).onclick = async () => { await set('ledRotate', ((settings?.ledRotate || 0) + 1) % 4); await act('ledDemo', { name: 'dir' }); load(); };
  const bright = $('#stLedBright', el);
  bright.oninput = () => { $('#stLedBrightV', el).textContent = bright.value + '%'; };
  bright.onchange = () => set('ledBrightness', +bright.value);
  let ledEs = null;
  function ledOpen() {
    if (ledEs) return;
    ledEs = new EventSource(`/api/led?k=${encodeURIComponent(KEY)}`);
    ledEs.onmessage = e => {
      if (current !== 'settings' || document.hidden) { ledEs.close(); ledEs = null; return; }
      const f = JSON.parse(e.data); if (!f.rgb) return;
      drawLed(f.rgb);
      $('#stLedLabel', el).textContent = f.label || '꺼짐';
      const l = $('#stLedLink', el); l.textContent = f.link || (settings?.ledEnabled ? 'LED 보드를 찾는 중' : ''); l.style.color = f.linked ? C.green : '';
      for (const b of $$('[data-demo]', el)) b.classList.toggle('primary', b.dataset.demo === f.demo);
    };
  }
  document.addEventListener('visibilitychange', () => { if (!document.hidden && current === 'settings') ledOpen(); });
  function drawLed(hex) {
    const cv = $('#stLed', el), n = Math.round(cv.clientWidth * devicePixelRatio); if (!n) return;
    if (cv.width !== n) cv.width = cv.height = n;
    const c = cv.getContext('2d'), q = n / 8, gap = Math.max(1, q * 0.06);
    c.fillStyle = '#050607'; c.fillRect(0, 0, n, n);
    for (let i = 0; i < 64; i++) {
      const v = hex.slice(i * 6, i * 6 + 6);
      c.fillStyle = v === '000000' ? '#121417' : '#' + v;
      c.fillRect((i % 8) * q + gap, Math.floor(i / 8) * q + gap, q - gap * 2, q - gap * 2);
    }
  }

  async function load() {
    ledOpen();
    const s = settings = await api('settings');
    if (document.activeElement !== bright) bright.value = s.ledBrightness;
    $('#stLedBrightV', el).textContent = bright.value + '%';
    $('#stDb', el).textContent = s.dbPath;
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
    c.textContent = ({ wait: '연결 안 됨 (ACC 대기 중)', menu: '연결됨 · 메뉴', replay: '연결됨 · 리플레이', pause: '연결됨 · 일시정지', live: '연결됨 · 주행 중', off: 'PC 프로그램과 연결 끊김' })[st] || '';
    c.style.color = st === 'wait' || st === 'off' ? C.muted : C.green;
  }
  return { el, load, tick, shown: ledOpen };
})();
