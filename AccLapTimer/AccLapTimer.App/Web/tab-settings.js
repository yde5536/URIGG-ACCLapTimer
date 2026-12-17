'use strict';
// ---------- 설정 ----------
tabs.settings = (() => {
  const el = page('settings', `
    <div class="readonly" id="stRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 설정을 바꾸려면 PC의 랩타임 기록기 창에서 하세요.</div>
    <div class="panel"><h2>기록 파일</h2>
      <div class="note" style="margin:4px 0 12px">랩 기록이 저장되는 SQLite 파일입니다. 클라우드 폴더로 옮기면 여러 PC에서 이어 쓸 수 있습니다.</div>
      <div class="inner mono" id="stDb" style="font-size:13px;word-break:break-all"></div>
      <div class="btns pc" style="margin-top:12px"><button class="btn" data-do="changeDb">변경…</button><button class="btn" data-do="openFolder">폴더 열기</button></div></div>
    <div class="panel gap"><h2>기록과 화면</h2>
      ${opt('saveTraces', '주행 기록 저장', '랩마다 위치별 시간·속도·페달을 함께 저장합니다 (랩당 약 24KB). 끄면 비교 탭, 방금 랩 피드백, 코너별로 줄일 수 있는 시간, 코너별 꾸준함, 트랙 이탈 지도가 새 랩에서 나오지 않습니다.')}
      ${opt('alwaysOnTop', '항상 위에 표시', '게임을 창 모드로 띄워 두고 옆에 이 창을 둘 때 편합니다.')}
      ${opt('widget', '타이밍 위젯', '게임 위에 띄우는 중계 화면 스타일 타이밍: 순위·이름·타이어, 현재 랩 시간, 목표 기록(세션 최고), 섹터 색 보라(세션 최고)·초록(직전 랩보다 빠름)·노랑(느림). 게임이 전체 화면이어도 위에 뜹니다 (안 보이면 게임을 창 모드(테두리 없음)로 바꿔 주세요).')}
      ${opt('autoStart', 'Windows 시작 시 자동 실행', '켜 두면 게임을 시작할 때 따로 실행하지 않아도 기록됩니다.')}
      ${opt('pbSound', '개인 최고 갱신 시 알림음', '', '<button class="btn pc" data-do="chime">미리 듣기</button>')}
      ${opt('purpleSound', '퍼플 섹터 알림음', '이번 세션에서 가장 빠른 섹터를 달리면 짧게 울립니다.', '<button class="btn pc" data-do="purple">미리 듣기</button>')}
    </div>
    <div class="panel gap"><h2>휴대폰·태블릿 연결</h2>
      ${opt('dashEnabled', '다른 기기에서 접속 허용', '같은 와이파이의 휴대폰·태블릿에서 레이싱 대시보드(변속 표시등, 기어·속도, 타이어, 델타, 섹터, TC·ABS·BB, 연료, 트랙 지도)와 이 앱 화면을 볼 수 있습니다.')}
      <div class="warn" id="stLanError" hidden></div>
      <div id="stLan" hidden>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">휴대폰 대시보드 (가로로 눕혀 쓰기)</div><div class="url" id="stDash"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stDash">주소 복사</button><button class="btn pc" data-do="openDash">이 PC에서 열어 보기</button><button class="btn" data-qr="Dash">QR 코드 보기</button></div>
        </div><div class="qr" id="stQrDashBox" hidden><img id="stQrDash" alt="대시보드 QR 코드"></div></div></div>
        <div class="inner gap"><div class="addr"><div>
          <div class="label">앱 화면 (태블릿·휴대폰에서 기록·세션·비교 보기)</div><div class="url" id="stApp"></div>
          <div class="btns" style="margin-top:10px"><button class="btn" data-copy="stApp">주소 복사</button><button class="btn pc" data-do="newKey">접속 키 새로 만들기</button><button class="btn" data-qr="App">QR 코드 보기</button></div>
        </div><div class="qr" id="stQrAppBox" hidden><img id="stQrApp" alt="앱 화면 QR 코드"></div></div></div>
        <div class="warn" id="stMore" hidden></div>
        <div class="muted" id="stClients" style="font-size:13px;margin-top:10px"></div>
        <div class="filters pc" style="margin-top:14px"><span class="muted">포트</span><input type="number" id="stPort" min="1024" max="65535" style="width:96px"><button class="btn" id="stPortApply">적용</button></div>
        <div class="tips">· 휴대폰과 이 PC가 같은 와이파이(공유기)에 있어야 합니다.<br>
          · 처음 켤 때 Windows 방화벽 창이 뜨면 "개인 네트워크"에 체크하고 "액세스 허용"을 누르세요. (집 와이파이가 공용 네트워크로 잡혀 있으면 공용도 체크)<br>
          · 대시보드: 좌우로 밀면 주행 화면 ↔ 트랙 화면이 바뀝니다. 화면을 한 번 누르면 꺼지지 않게 유지합니다.<br>
          · 안드로이드: 화면을 한 번 누르면 전체 화면이 됩니다.<br>
          · 아이폰·아이패드: Safari 공유 → "홈 화면에 추가"로 열면 앱처럼 주소창 없이 볼 수 있습니다 (Safari 전체 화면은 쓸어올리면 풀립니다).<br>
          · 주소가 바뀌지 않게 하려면: Windows 모바일 핫스팟을 켜고 기기를 그 와이파이에 연결하세요. PC 주소가 항상 192.168.137.1입니다.<br>
          · 다른 기기에서는 보기만 할 수 있습니다 (설정 변경·삭제는 이 PC에서만).</div>
      </div>
    </div>
    <div class="panel gap"><h2>업데이트</h2>
      <div class="opt" style="margin-top:14px"><div><div class="t" id="stVersion"></div><div class="d" id="stUpdate"></div></div><button class="btn pc" id="stUpdateBtn" data-do="update">업데이트 확인</button></div>
      ${opt('autoUpdate', '자동 업데이트', '켜 두면 새 버전을 알아서 받아 설치합니다. 주행 중에는 설치하지 않고, 설치가 끝나면 프로그램이 다시 켜집니다.')}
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

  async function load() {
    const s = settings = await api('settings');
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
  return { el, load, tick };
})();
