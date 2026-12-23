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
    <div class="panel gap"><h2>순위와 간격 오버레이</h2>
      ${opt('overlayRel', '간격표', '트랙에서 내 앞뒤에 있는 차')}
      ${opt('overlayStd', '순위표', '1~3위와 내 앞뒤 순위')}
      <div class="opt pc"><div><div class="t">앞뒤로 보일 차</div></div><div class="btns" id="stOvN">${[1, 2, 3, 4, 5].map(n => `<button class="btn sm" data-ovn="${n}" aria-label="앞뒤로 ${n}대">${n}대</button>`).join('')}</div></div>
      <div class="opt pc"><div><div class="t">크기</div></div><input type="range" data-ov="overlaySize" min="60" max="200" step="5" aria-label="표 크기"><span class="mono" style="width:44px;text-align:right"></span></div>
      <div class="opt pc"><div><div class="t">배경 투명도</div></div><input type="range" data-ov="overlayClear" min="0" max="100" step="5" aria-label="배경 투명도"><span class="mono" style="width:44px;text-align:right"></span></div>
      ${opt('overlayLap', '랩타임 보이기', '')}
      ${opt('overlayTrend', '좁혀지는 속도 보이기', '')}
      <div class="opt pc"><div><div class="t">자리 맞추기</div><div class="d">예시 표가 1분 동안 뜹니다. 끌어서 옮기고 오른쪽 클릭으로 닫습니다.</div></div>
        <button class="btn" id="stOvDemo"></button><button class="btn" data-do="overlayReset">기본 자리로</button></div>
      <div class="muted" id="stOvLink" style="font-size:13px;margin-top:12px" hidden></div>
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
        <div><div class="label">미리보기</div><div class="t" id="stLedLabel"></div></div></div>
      <div class="ledrows pc" id="stLedDemo"></div>
      <div class="opt pc"><div><div class="t">밝기</div></div><input type="range" id="stLedBright" min="5" max="100" step="5" aria-label="LED 밝기" data-led><span class="mono" id="stLedBrightV" style="width:44px;text-align:right"></span></div>
      ${opt('ledClock', '쉬는 동안 시계 보이기', '')}
      ${opt('ledIdleDemo', '쉬는 동안 시연 돌리기', '')}
      <div class="opt pc"><div><div class="t">방향 맞추기</div><div class="d">방향 확인을 누르고, 패널의 화살표가 위를 가리킬 때까지 돌려 주세요. 그림이 깨져 보이면 지그재그를 바꿔 주세요.</div></div>
        <button class="btn" data-demo="dir">방향 확인</button><button class="btn" id="stLedRotate">90도 돌리기</button></div>
      ${opt('ledZigzag', '지그재그로 이어진 패널', '')}
      <div class="opt pc"><div><div class="t">그림 직접 그리기</div></div><button class="btn" id="stArtOpen">열기</button></div>
      <div class="inner ledart" id="stArt" hidden>
        <div class="filters"><select id="stArtKey" aria-label="바꿀 그림"></select><span class="muted" id="stArtOwn"></span></div>
        <div class="led"><canvas id="stArtCv" aria-label="그림판"></canvas><div>
          <div class="btns" id="stArtPal"></div>
          <div class="btns" style="margin-top:12px"><button class="btn sm" id="stArtPrev" aria-label="앞 장면">◀</button><span class="mono" id="stArtN" style="align-self:center"></span><button class="btn sm" id="stArtNext" aria-label="다음 장면">▶</button>
            <button class="btn sm" id="stArtAdd">장면 추가</button><button class="btn sm" id="stArtDel">장면 삭제</button><button class="btn sm" id="stArtClear">비우기</button><button class="btn sm" id="stArtPlay">재생</button></div>
          <div class="filters" style="margin-top:12px"><span class="muted">1초에</span><input type="number" id="stArtFps" min="1" max="20" style="width:72px" aria-label="1초에 보일 장면 수"><span class="muted">장면</span></div>
          <div class="btns" style="margin-top:12px"><button class="btn primary" id="stArtSave">저장</button><button class="btn" id="stArtReset">원래 그림으로</button></div></div></div>
      </div>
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

  // ---- 순위와 간격 오버레이 ----
  for (const b of $$('[data-ovn]', el)) b.onclick = async () => { await set('overlayCars', +b.dataset.ovn); load(); };
  const ovShow = i => { i.nextElementSibling.textContent = i.value + '%'; };
  for (const i of $$('[data-ov]', el)) { i.oninput = () => { ovShow(i); set(i.dataset.ov, +i.value); }; i.onchange = load; }   // 끄는 동안 바로 바뀌어 보이게
  let ovTimer = 0;
  $('#stOvDemo', el).onclick = async () => {
    if (!settings.overlayRel && !settings.overlayStd) { toast('간격표나 순위표를 먼저 켜 주세요.'); return; }
    await act('overlayDemo'); load();
  };
  function ovLoad(s) {
    for (const b of $$('[data-ovn]', el)) b.classList.toggle('primary', +b.dataset.ovn === s.overlayCars);
    for (const i of $$('[data-ov]', el)) { if (document.activeElement !== i) i.value = s[i.dataset.ov]; ovShow(i); }
    $('#stOvDemo', el).textContent = s.overlayDemo ? '예시 끄기' : '예시 띄우기';
    const l = $('#stOvLink', el); l.hidden = !s.overlayStatus; l.textContent = s.overlayStatus;
    clearTimeout(ovTimer);
    if (s.overlayDemo || s.overlayStatus) ovTimer = setTimeout(() => { if (current === 'settings' && !document.hidden) load(); }, 3000);
  }

  // ---- LED 패널 미리보기: 설정을 보고 있는 동안만 받는다 ----
  // [끄는 이름(없으면 늘 켜짐), 제목, [[시연, 버튼 글자]…]]
  const DEMOS = [
    ['', '깃발', [['yellow', '노랑'], ['yellowsector', '다른 섹터 노랑'], ['blue', '파랑'], ['white', '하양'], ['green', '초록'], ['red', '빨강'], ['checkered', '체커'], ['black', '검정'], ['orange', '검정·주황'], ['penalty', '페널티']]],
    ['spotter', '옆 차', [['left', '왼쪽'], ['right', '오른쪽'], ['both', '양쪽'], ['yellowcar', '깃발과 함께']]],
    ['gear', '기어와 변속', [['shift', '보기']]], ['sector', '섹터 비교', [['sector', '보기']]], ['invalid', '랩 무효', [['invalid', '보기']]],
    ['limiter', '피트 리미터', [['pit', '보기']]], ['pitspeed', '피트에서 리미터 꺼짐', [['pitspeed', '보기']]], ['pitexit', '피트 출구에 빠른 차', [['pitexit', '보기']]],
    ['damage', '차 손상', [['damage', '보기']]], ['fuel', '연료 부족', [['fuel', '보기']]], ['', '시계', [['clock', '보기']]]];
  $('#stLedDemo', el).innerHTML = DEMOS.map(([m, t, list]) => `<div class="opt"><div class="t">${t}</div>
    <div class="btns">${list.map(([k, n]) => `<button class="btn sm" data-demo="${k}" aria-label="${t} ${n}">${n}</button>`).join('')}</div>
    ${m ? `<label class="switch"><input type="checkbox" data-mod="${m}" aria-label="${t}"><span></span></label>` : '<span class="nosw"></span>'}</div>`).join('');
  for (const i of $$('[data-mod]', el)) i.onchange = async () => { await act('ledModule', { name: i.dataset.mod, on: i.checked }); load(); };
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
      drawLed($('#stLed', el), f.rgb);
      $('#stLedLabel', el).textContent = f.label || '꺼짐';
      const l = $('#stLedLink', el); l.textContent = f.link || (settings?.ledEnabled ? 'LED 보드를 찾는 중' : ''); l.style.color = f.linked ? C.green : '';
      for (const b of $$('[data-demo]', el)) b.classList.toggle('primary', b.dataset.demo === f.demo);
    };
  }
  document.addEventListener('visibilitychange', () => { if (!document.hidden && current === 'settings') ledOpen(); });
  function drawLed(cv, hex) {
    const n = Math.round(cv.clientWidth * devicePixelRatio); if (!n) return;
    if (cv.width !== n || cv.height !== n) cv.width = cv.height = n;   // 처음 크기는 300×150이라 높이도 본다
    const c = cv.getContext('2d'), q = n / 8, gap = Math.max(1, q * 0.06);
    c.fillStyle = '#050607'; c.fillRect(0, 0, n, n);
    for (let i = 0; i < 64; i++) {
      const v = hex.slice(i * 6, i * 6 + 6);
      c.fillStyle = v === '000000' ? '#121417' : '#' + v;
      c.fillRect((i % 8) * q + gap, Math.floor(i / 8) * q + gap, q - gap * 2, q - gap * 2);
    }
  }

  // ---- 그림 직접 그리기 ----
  const ARTS = [['left', '왼쪽 차'], ['right', '오른쪽 차'], ['both', '양쪽 차'], ['yellow', '노란 깃발'], ['blue', '파란 깃발'], ['white', '하얀 깃발'], ['green', '초록 깃발'], ['red', '빨간 깃발'],
    ['checkered', '체커 깃발'], ['black', '검은 깃발'], ['orange', '검정·주황 깃발'], ['penalty', '페널티'], ['invalid', '랩 무효'], ['pit', '피트 리미터'], ['pitspeed', '피트에서 리미터 꺼짐'],
    ['pitexit', '피트 출구에 빠른 차'], ['damage', '차 손상'], ['fuel', '연료 부족']];
  const PAL = [['000000', '끄기'], ['FFFFFF', '하양'], ['FF0000', '빨강'], ['FF5A00', '주황'], ['FFAA00', '노랑'], ['00FF28', '초록'], ['00C8DC', '청록'], ['003CFF', '파랑'], ['AA00FF', '보라'], ['5A5A5A', '회색']];
  const EMPTY = '0'.repeat(384), art = { key: 'left', frames: [EMPTY], at: 0, color: 'FF0000', timer: 0, dirty: false }, acv = $('#stArtCv', el);
  fillSelect($('#stArtKey', el), ARTS.map(([value, text]) => ({ value, text })), art.key);
  $('#stArtPal', el).innerHTML = PAL.map(([c, n]) => `<button class="sw" data-c="${c}" style="background:#${c}" aria-label="${n}" title="${n}"></button>`).join('')
    + '<input type="color" id="stArtColor" aria-label="다른 색" value="#ff0000">';
  function artDraw() {
    drawLed(acv, art.frames[art.at]);
    $('#stArtN', el).textContent = `${art.at + 1} / ${art.frames.length}`;
    $('#stArtAdd', el).disabled = art.frames.length >= 16; $('#stArtDel', el).disabled = art.frames.length < 2;
    $('#stArtPlay', el).textContent = art.timer ? '멈춤' : '재생';
    for (const b of $$('[data-c]', el)) b.classList.toggle('on', b.dataset.c === art.color);
  }
  function artStop() { clearInterval(art.timer); art.timer = 0; }
  async function artLoad() {
    artStop();
    const key = $('#stArtKey', el).value, r = await api('ledart', { name: key }); if (!r) return;
    Object.assign(art, { key, frames: r.frames, at: 0, dirty: false });
    $('#stArtFps', el).value = r.fps; $('#stArtOwn', el).textContent = r.own ? '직접 그린 그림' : '원래 그림';
    artDraw();
  }
  $('#stArtOpen', el).onclick = e => {
    const box = $('#stArt', el); box.hidden = !box.hidden; e.target.textContent = box.hidden ? '열기' : '닫기';
    if (box.hidden) artStop(); else artLoad();
  };
  $('#stArtKey', el).onchange = e => {
    if (art.dirty && !confirm('저장하지 않은 그림이 있습니다. 버리고 넘어갈까요?')) { e.target.value = art.key; return; }
    artLoad();
  };
  for (const b of $$('[data-c]', el)) b.onclick = () => { art.color = b.dataset.c; artDraw(); };
  $('#stArtColor', el).oninput = e => { art.color = e.target.value.slice(1).toUpperCase(); artDraw(); };
  const paint = e => {
    const r = acv.getBoundingClientRect(), x = Math.floor((e.clientX - r.left) / r.width * 8), y = Math.floor((e.clientY - r.top) / r.height * 8);
    if (x < 0 || x > 7 || y < 0 || y > 7) return;
    const i = (y * 8 + x) * 6, f = art.frames[art.at];
    art.frames[art.at] = f.slice(0, i) + art.color + f.slice(i + 6); art.dirty = true; artDraw();
  };
  acv.onpointerdown = e => { artStop(); acv.setPointerCapture(e.pointerId); paint(e); };
  acv.onpointermove = e => { if (e.buttons & 1) paint(e); };
  const step = d => { artStop(); art.at = (art.at + d + art.frames.length) % art.frames.length; artDraw(); };
  $('#stArtPrev', el).onclick = () => step(-1); $('#stArtNext', el).onclick = () => step(1);
  $('#stArtAdd', el).onclick = () => { artStop(); art.frames.splice(art.at + 1, 0, art.frames[art.at]); art.at++; art.dirty = true; artDraw(); };
  $('#stArtDel', el).onclick = () => { artStop(); art.frames.splice(art.at, 1); art.at = Math.min(art.at, art.frames.length - 1); art.dirty = true; artDraw(); };
  $('#stArtClear', el).onclick = () => { artStop(); art.frames[art.at] = EMPTY; art.dirty = true; artDraw(); };
  const fps = () => Math.min(20, Math.max(1, Math.round(+$('#stArtFps', el).value) || 1));
  $('#stArtFps', el).onchange = e => { e.target.value = fps(); art.dirty = true; if (art.timer) { artStop(); artPlay(); } };
  function artPlay() { art.timer = setInterval(() => { if (current !== 'settings') { artStop(); return; } art.at = (art.at + 1) % art.frames.length; artDraw(); }, 1000 / fps()); artDraw(); }
  $('#stArtPlay', el).onclick = () => { if (art.timer) { artStop(); artDraw(); } else artPlay(); };
  $('#stArtSave', el).onclick = async () => {
    const r = await act('ledArtSet', { name: art.key, fps: fps(), frames: art.frames });
    if (r?.ok) { await act('ledDemo', { name: art.key }); toast('그림을 저장했습니다.'); artLoad(); }
  };
  $('#stArtReset', el).onclick = async () => {
    if (!confirm('직접 그린 그림을 지우고 원래 그림으로 되돌릴까요?')) return;
    await act('ledArtSet', { name: art.key }); artLoad();
  };

  async function load() {
    ledOpen();
    const s = settings = await api('settings');
    if (document.activeElement !== bright) bright.value = s.ledBrightness;
    $('#stLedBrightV', el).textContent = bright.value + '%';
    for (const i of $$('[data-mod]', el)) i.checked = !s.ledOff.includes(i.dataset.mod);
    ovLoad(s);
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
