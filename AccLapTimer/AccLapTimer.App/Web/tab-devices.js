'use strict';
// ---------- 화면·장치 ----------
// 게임 위에 띄우는 것, LED 패널, 휴대폰·태블릿 연결. PC에서는 따로 뜨는 창(DevicesWindow)이, 다른 기기에서는 앱 화면의 한 탭이 보여 준다.
tabs.devices = (() => {
  const el = page('devices', `
    <div class="readonly" id="dvRemote" hidden>다른 기기에서는 보기만 할 수 있습니다. 바꾸려면 PC의 URIGG 랩노트에서 하세요.</div>
    <div class="dv"><div class="dv-left">
      <svg class="rig" viewBox="0 0 400 300" role="group" aria-label="모니터, 휴대폰, LED 패널 그림">
        <defs><linearGradient id="dvSky" x2="0" y2="1"><stop stop-color="#5f86ad"/><stop offset="1" stop-color="#dcc6a6"/></linearGradient></defs>
        <g data-sel="game" tabindex="0" role="button" aria-label="게임 위에 띄우기"><rect x="6" y="4" width="388" height="196" rx="8" fill="#2b2f36"/>
          <svg x="12" y="10" width="376" height="184" viewBox="0 0 376 184"><path fill="url(#dvSky)" d="M0 0h376v90H0z"/><path fill="#4b6650" d="M0 82q90-18 190-6t186-4v112H0z"/><path fill="#505257" d="M176 80h22l160 104H20z"/><path fill="#e8e8e8" d="M185 84h3l6 18h-13zM180 112h14l8 30h-30z"/><path fill="#101215" d="M0 184v-24q188-44 376 0v24z"/><g id="dvTables"></g></svg>
          <rect class="hl" x="3" y="1" width="394" height="202" rx="10"/><path fill="#2b2f36" d="M176 200h48l5 12h-58z"/></g>
        <path fill="#f1f1ee" d="M62 220q0-5 5-5h266q5 0 5 5v70H62z"/><path fill="#c9c9c4" d="M62 286h276v6H62z"/>
        <g data-sel="phone" tabindex="0" role="button" aria-label="휴대폰·태블릿"><rect x="72" y="222" width="168" height="60" rx="5" fill="#0d0f12"/>
          <g id="dvPhone" font-family="Consolas, monospace" font-weight="700" fill="#fff"><text x="146" y="264" font-size="34">5</text><text x="82" y="248" font-size="13">1:47.3</text><text x="82" y="268" font-size="11" fill="#3FB97A">−0.21</text><text x="188" y="248" font-size="13">P7</text><text x="188" y="268" font-size="11" fill="#A0A6AE">+1.42</text></g>
          <rect class="hl" x="69" y="219" width="174" height="66" rx="7"/></g>
        <g data-sel="led" tabindex="0" role="button" aria-label="LED 패널"><rect x="262" y="221" width="62" height="62" rx="2" fill="#050607"/><g id="dvRigLed">${Array.from({ length: 64 }, (_, i) => `<rect x="${263.3 + i % 8 * 7.5}" y="${222.3 + (i >> 3) * 7.5}" width="6.9" height="6.9" fill="#121417"/>`).join('')}</g><rect class="hl" x="258" y="217" width="70" height="70" rx="5"/></g>
      </svg>
      <div class="dv-nav">
        <div data-row="game"><button data-sel="game"><b>게임 위에 띄우기</b><small id="dvGameSt"></small></button></div>
        <div data-row="led"><button data-sel="led"><b>LED 패널</b><small id="dvLedSt"></small></button>${sw('ledEnabled', 'LED 패널')}</div>
        <div data-row="phone"><button data-sel="phone"><b>휴대폰·태블릿</b><small id="dvPhoneSt"></small></button>${sw('dashEnabled', '다른 기기에서 접속 허용')}</div>
        <div data-row="claude" class="pc"><button data-sel="claude"><b>Claude</b><small id="dvClaudeSt"></small></button></div>
      </div>
    </div>
    <div class="dv-right">
      <section data-sec="game"><h2>게임 위에 띄우기</h2>
        ${opt('widget', '타이밍 위젯')}${opt('overlayRel', '간격표 (트랙에서 내 앞뒤 차)')}${opt('overlayStd', '순위표 (1~3위와 내 앞뒤 순위)')}
        <div class="d">게임 위에 안 보이면 게임을 창 모드(테두리 없음)로 바꿔 주세요.</div>
        <div class="warn" id="dvOvLink" hidden></div>
        <h2>표 모양</h2>
        <div class="opt pc"><div class="t">앞뒤로 보일 차</div><div class="btns">${[1, 2, 3, 4, 5].map(n => `<button class="btn sm" data-ovn="${n}" aria-label="앞뒤로 ${n}대">${n}대</button>`).join('')}</div></div>
        <div class="opt pc"><div class="t">크기</div><input type="range" data-ov="overlaySize" min="60" max="200" step="5" aria-label="표 크기"><span class="mono val"></span></div>
        <div class="opt pc"><div class="t">배경 투명도</div><input type="range" data-ov="overlayClear" min="0" max="100" step="5" aria-label="배경 투명도"><span class="mono val"></span></div>
        ${opt('overlayLap', '랩타임')}${opt('overlayTrend', '좁혀지는 속도')}
        <div class="opt pc"><div><div class="t">자리</div><div class="d">예시를 끌어서 옮기고, 오른쪽 클릭으로 닫습니다.</div></div><div class="btns"><button class="btn sm" id="dvOvDemo"></button><button class="btn sm" data-do="overlayReset">기본 자리로</button></div></div>
      </section>
      <section data-sec="led" hidden><h2>LED 패널</h2>
        <div class="warn" id="dvLedLink" hidden></div>
        <div class="led"><canvas id="dvLed" role="img" aria-label="LED 패널 미리보기"></canvas><div><div class="label">미리보기</div><div class="t" id="dvLedLabel"></div></div></div>
        <div class="seg" id="dvLedTabs"><button data-lt="alert">알림</button><button data-lt="look">모양</button><button data-lt="setup" class="pc">설치</button></div>
        <div data-lp="alert" class="ledrows" id="dvLedDemo"></div>
        <div data-lp="look" hidden>
          <div class="opt pc"><div class="t">기어 숫자</div><div class="btns">${['단색', '그라데이션', '차오르기'].map((t, i) => `<button class="btn sm" data-gear="${i}" aria-label="기어 숫자 ${t}">${t}</button>`).join('')}</div></div>
          <div class="opt pc"><div class="t">밝기</div><input type="range" id="dvLedBright" min="5" max="100" step="5" aria-label="LED 밝기"><span class="mono val" id="dvLedBrightV"></span></div>
          ${opt('ledClock', '쉬는 동안 시계')}${opt('ledIdleDemo', '쉬는 동안 시연')}
          <div class="opt pc"><div class="t">그림 직접 그리기</div><button class="btn sm" id="dvArtOpen">열기</button></div>
          <div class="inner ledart" id="dvArt" hidden>
            <div class="filters"><select id="dvArtKey" aria-label="바꿀 그림"></select><span class="muted" id="dvArtOwn"></span></div>
            <div class="led"><canvas id="dvArtCv" aria-label="그림판"></canvas><div>
              <div class="btns" id="dvArtPal"></div>
              <div class="btns" style="margin-top:12px"><button class="btn sm" id="dvArtPrev" aria-label="앞 장면">◀</button><span class="mono" id="dvArtN" style="align-self:center"></span><button class="btn sm" id="dvArtNext" aria-label="다음 장면">▶</button>
                <button class="btn sm" id="dvArtAdd">장면 추가</button><button class="btn sm" id="dvArtDel">장면 삭제</button><button class="btn sm" id="dvArtClear">비우기</button><button class="btn sm" id="dvArtPlay">재생</button></div>
              <div class="filters" style="margin-top:12px"><span class="muted">1초에</span><input type="number" id="dvArtFps" min="1" max="20" style="width:72px" aria-label="1초에 보일 장면 수"><span class="muted">장면</span></div>
              <div class="btns" style="margin-top:12px"><button class="btn primary" id="dvArtSave">저장</button><button class="btn" id="dvArtReset">원래 그림으로</button></div></div></div>
          </div>
        </div>
        <div data-lp="setup" hidden>
          <div class="opt pc"><div><div class="t">방향</div><div class="d">방향 확인을 누르고, 패널의 화살표가 위를 가리킬 때까지 돌려 주세요. 그림이 깨져 보이면 지그재그를 바꿔 주세요.</div></div>
            <div class="btns"><button class="btn sm" data-demo="dir">방향 확인</button><button class="btn sm" id="dvLedRotate">90도 돌리기</button></div></div>
          ${opt('ledZigzag', '지그재그로 이어진 패널')}
        </div>
      </section>
      <section data-sec="phone" hidden><h2>휴대폰·태블릿</h2>
        <div class="seg pc" id="dvPhTabs"><button data-pt="link">연결</button><button data-pt="look">화면 구성</button></div>
        <div data-pp="look" hidden>
          <div class="btns" id="dvPgs">${[['drive', '주행'], ['track', '트랙'], ['timing', '타이밍'], ['race', '순위']].map(([k, t]) => `<button class="btn sm" data-pg="${k}">${t}</button>`).join('')}<label class="pgsw">대시보드에 보이기 <span class="switch"><input type="checkbox" id="dvPgOn" aria-label="이 탭을 대시보드에 보이기"><span></span></span></label></div>
          <div class="dash-prev" id="dvPrev"></div>
          <div id="dvPick"></div>
          <div class="btns" style="margin-top:18px"><button class="btn sm" id="dvLayReset">처음 구성으로</button></div>
        </div>
        <div data-pp="link">
        ${opt('dashEnabled', '다른 기기에서 접속 허용')}
        <div class="warn" id="dvLanError" hidden></div>
        <div id="dvLan" hidden>
          <div class="inner gap"><div class="addr"><div><div class="label">대시보드</div><div class="url" id="dvDash"></div>
            <div class="btns" style="margin-top:10px"><button class="btn sm" data-copy="dvDash">주소 복사</button><button class="btn sm pc" data-do="openDash">이 PC에서 열기</button><button class="btn sm" data-qr="Dash"></button></div>
          </div><div class="qr" id="dvQrDashBox" hidden><img id="dvQrDash" alt="대시보드 QR 코드"></div></div></div>
          <div class="inner gap"><div class="addr"><div><div class="label">앱 화면</div><div class="url" id="dvApp"></div>
            <div class="btns" style="margin-top:10px"><button class="btn sm" data-copy="dvApp">주소 복사</button><button class="btn sm" data-qr="App"></button></div>
          </div><div class="qr" id="dvQrAppBox" hidden><img id="dvQrApp" alt="앱 화면 QR 코드"></div></div></div>
          <div class="warn" id="dvMore" hidden></div>
          <div class="opt pc" style="margin-top:8px"><div class="t">접속 키</div><button class="btn sm" data-do="newKey">새로 만들기</button></div>
          <div class="opt pc"><div class="t">포트</div><input type="number" id="dvPort" min="1024" max="65535" style="width:96px" aria-label="포트"><button class="btn sm" id="dvPortApply">적용</button></div>
          <div class="tips">· 휴대폰과 이 PC가 같은 와이파이에 있어야 합니다.<br>· 접속이 안 되면 Windows 방화벽에서 이 프로그램을 허용해 주세요.</div>
        </div>
        </div>
      </section>
      <section data-sec="claude" hidden><h2>Claude</h2>
        <div class="opt"><div><div class="t">PC용 Claude 앱에 연결</div><div class="d">Claude 앱이 내 기록을 읽고 답합니다. 기록을 바꾸지는 못합니다. 답에 필요한 기록은 Claude로 전송됩니다.</div></div>
          <button class="btn sm" id="dvClaudeBtn"></button></div>
        <div class="warn" id="dvClaudeMsg" hidden></div>
        <h2>클로드에게 알려 줄 내 정보</h2>
        <textarea id="dvClaudeNote" rows="4" maxlength="1000" aria-label="클로드에게 알려 줄 내 정보" placeholder="예: 휠 없이 패드로 달립니다. 스프린트 레이스를 준비하고 있습니다."></textarea>
        <div class="btns" style="margin-top:10px"><button class="btn sm" id="dvClaudeSave">저장</button></div>
      </section>
    </div></div>`);

  function sw(name, title) { return `<label class="switch"><input type="checkbox" data-set="${name}" aria-label="${title}"><span></span></label>`; }
  function opt(name, title) { return `<div class="opt"><div class="t">${title}</div>${sw(name, title)}</div>`; }
  $('#dvRemote', el).hidden = PC;
  for (const b of $$('.pc', el)) if (!PC) b.hidden = true;
  const active = () => current === 'devices' && !document.hidden;

  // ---- 왼쪽 그림·목록에서 고르면 오른쪽이 바뀐다 ----
  let sel = localStorage.getItem('devSel');
  function pick(k) {
    sel = ['game', 'led', 'phone', ...(PC ? ['claude'] : [])].includes(k) ? k : 'game';
    localStorage.setItem('devSel', sel);
    for (const s of $$('[data-sec]', el)) s.hidden = s.dataset.sec !== sel;
    for (const r of $$('[data-row]', el)) r.classList.toggle('on', r.dataset.row === sel);
    for (const g of $$('.rig [data-sel]', el)) g.classList.toggle('on', g.dataset.sel === sel);
    for (const b of $$('.dv [data-sel]', el)) b.setAttribute('aria-pressed', b.dataset.sel === sel);
  }
  for (const b of $$('[data-sel]', el)) {
    b.onclick = () => pick(b.dataset.sel);
    if (b.tagName === 'g') b.onkeydown = e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(b.dataset.sel); } };
  }
  pick(sel);
  function ledTab(k) {
    for (const b of $$('[data-lt]', el)) { b.classList.toggle('on', b.dataset.lt === k); b.setAttribute('aria-pressed', b.dataset.lt === k); }
    for (const p of $$('[data-lp]', el)) p.hidden = p.dataset.lp !== k;
  }
  for (const b of $$('[data-lt]', el)) b.onclick = () => ledTab(b.dataset.lt);
  ledTab('alert');

  // ---- 스위치와 버튼 ----
  for (const i of $$('input[data-set]', el)) {
    i.disabled = !PC;
    i.onchange = async () => { await set(i.dataset.set, i.checked); load(); };
  }
  for (const b of $$('[data-do]', el)) b.onclick = async () => {
    if (b.dataset.do === 'newKey' && !confirm('접속 키를 새로 만들면 지금 쓰던 주소와 QR 코드로는 더 이상 접속할 수 없습니다. 다른 기기는 새 주소로 다시 접속해야 합니다. 계속할까요?')) return;
    b.disabled = true; const r = await act(b.dataset.do); b.disabled = false;
    if (r?.key) { rekey(r.key); return; }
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
      $(`#dvQr${k}Box`, el).hidden = qrOpen !== k;
      $(`[data-qr="${k}"]`, el).textContent = qrOpen === k ? 'QR 코드 닫기' : 'QR 코드 보기';
    }
  }
  showQr();
  for (const b of $$('[data-qr]', el)) b.onclick = () => { qrOpen = qrOpen === b.dataset.qr ? null : b.dataset.qr; showQr(); };
  $('#dvPortApply', el).onclick = async () => { await set('port', $('#dvPort', el).value); load(); };

  // ---- Claude 앱 연결 ----
  const claudeMsg = text => { const m = $('#dvClaudeMsg', el); m.hidden = !text; m.textContent = text || ''; };
  $('#dvClaudeBtn', el).onclick = async e => {
    const on = settings.claude.linked;
    e.target.disabled = true; const r = await act(on ? 'claudeUnlink' : 'claudeLink'); e.target.disabled = false;
    claudeMsg(r?.ok ? `Claude 앱을 완전히 껐다 켜면 ${on ? '끊깁니다' : '쓸 수 있습니다'}. 창을 닫는 것만으로는 안 꺼지니 작업 표시줄 오른쪽의 Claude 아이콘에서 종료하세요.` : r?.message);
    load();
  };
  $('#dvClaudeNote', el).oninput = e => { e.target.dataset.dirty = 1; };
  $('#dvClaudeSave', el).onclick = async () => {
    const n = $('#dvClaudeNote', el), r = await set('claudeNote', n.value);
    if (r?.ok) delete n.dataset.dirty;
    if (r?.ok) toast('저장했습니다. Claude 앱을 껐다 켜면 반영됩니다.');
    load();
  };

  // ---- 게임 위의 표 ----
  for (const b of $$('[data-ovn]', el)) b.onclick = async () => { await set('overlayCars', +b.dataset.ovn); load(); };
  for (const i of $$('[data-ov]', el)) {
    i.oninput = () => { i.nextElementSibling.textContent = i.value + '%'; if (settings) { settings[i.dataset.ov] = +i.value; drawTables(settings); } set(i.dataset.ov, +i.value); };   // 끄는 동안 바로 바뀌어 보이게
    i.onchange = () => load();
  }
  $('#dvOvDemo', el).onclick = async () => {
    if (!settings.overlayRel && !settings.overlayStd) { toast('간격표나 순위표를 먼저 켜 주세요.'); return; }
    await act('overlayDemo'); load();
  };
  function drawTables(s) {
    const k = s.overlaySize / 100, alpha = 1 - s.overlayClear / 100;
    const one = (x, y, rows, me) => `<g transform="translate(${x} ${y}) scale(${k})">` + Array.from({ length: rows }, (_, i) => {
      const mine = i === me, ink = mine ? '#17181c' : '#d4d5d9';
      return `<rect y="${i * 8}" width="66" height="7.4" fill="${mine ? '#f4f4f6' : '#1b1c21'}" fill-opacity="${mine ? 1 : alpha}"/><rect x="3" y="${i * 8 + 2.4}" width="22" height="2.6" fill="${ink}"/>`
        + (s.overlayLap ? `<rect x="29" y="${i * 8 + 2.4}" width="12" height="2.6" fill="${ink}" opacity=".6"/>` : '')
        + `<rect x="${s.overlayTrend ? 44 : 50}" y="${i * 8 + 2.4}" width="${s.overlayTrend ? 9 : 13}" height="2.6" fill="${mine ? ink : i < me ? '#ff8a70' : '#79b0ff'}"/>`
        + (s.overlayTrend ? `<rect x="56" y="${i * 8 + 2.4}" width="7" height="2.6" fill="${mine ? ink : '#3FB97A'}"/>` : '');
    }).join('') + '</g>';
    const n = s.overlayCars, rows = n * 2 + 1;
    $('#dvTables', el).innerHTML = (s.overlayStd ? one(8, 8, rows + 1, n + 1) : '') + (s.overlayRel ? one(368 - 66 * k, 176 - rows * 8 * k, rows, n) : '')
      + (s.widget ? '<g transform="translate(136 8)"><rect width="104" height="30" rx="3" fill="#13161a" fill-opacity=".92"/><text x="8" y="19" fill="#fff" font-size="14" font-weight="700" font-family="Consolas, monospace">1:47.382</text><text x="75" y="18" fill="#3FB97A" font-size="9" font-family="Consolas, monospace">−0.21</text><path fill="#B98CFF" d="M8 24h28v2H8z"/><path fill="#3FB97A" d="M39 24h28v2H39z"/><path fill="#333941" d="M70 24h28v2H70z"/></g>' : '');
  }

  // ---- LED 패널: 이 화면을 보고 있는 동안만 그림을 받는다 ----
  // [끄는 이름(없으면 늘 켜짐), 제목, [[시연, 버튼 글자]…]]
  const DEMOS = [
    ['', '깃발', [['yellow', '노랑'], ['yellowsector', '다른 섹터 노랑'], ['blue', '파랑'], ['white', '하양'], ['green', '초록'], ['red', '빨강'], ['checkered', '체커'], ['black', '검정'], ['orange', '검정·주황'], ['penalty', '페널티']]],
    ['spotter', '옆 차', [['left', '왼쪽'], ['right', '오른쪽'], ['both', '양쪽'], ['yellowcar', '깃발과 함께']]],
    ['gear', '기어와 변속', [['shift', '보기']]], ['sector', '섹터 비교', [['sector', '보기']]], ['invalid', '랩 무효', [['invalid', '보기']]],
    ['limiter', '피트 리미터', [['pit', '보기']]], ['pitspeed', '피트에서 리미터 꺼짐', [['pitspeed', '보기']]], ['pitexit', '피트 출구에 빠른 차', [['pitexit', '보기']]],
    ['damage', '차 손상', [['damage', '보기']]], ['fuel', '연료 부족', [['fuel', '보기']]], ['', '시계', [['clock', '보기']]]];
  $('#dvLedDemo', el).innerHTML = DEMOS.filter(d => PC || d[0]).map(([m, t, list]) => `<div class="opt"><div class="t">${t}</div>
    ${PC ? `<div class="btns">${list.map(([k, n]) => `<button class="btn sm" data-demo="${k}" aria-label="${t} ${n}">${n}</button>`).join('')}</div>` : ''}
    ${m ? `<label class="switch"><input type="checkbox" data-mod="${m}" aria-label="${t}" ${PC ? '' : 'disabled'}><span></span></label>` : '<span class="nosw"></span>'}</div>`).join('');
  for (const i of $$('[data-mod]', el)) i.onchange = async () => { await act('ledModule', { name: i.dataset.mod, on: i.checked }); load(); };
  for (const b of $$('[data-demo]', el)) b.onclick = () => act('ledDemo', { name: b.dataset.demo });
  for (const b of $$('[data-gear]', el)) b.onclick = async () => { await set('ledGear', +b.dataset.gear); await act('ledDemo', { name: 'shift' }); load(); };
  $('#dvLedRotate', el).onclick = async () => { await set('ledRotate', ((settings?.ledRotate || 0) + 1) % 4); await act('ledDemo', { name: 'dir' }); load(); };
  const bright = $('#dvLedBright', el), dots = $$('#dvRigLed rect', el);
  bright.oninput = () => { $('#dvLedBrightV', el).textContent = bright.value + '%'; };
  bright.onchange = () => set('ledBrightness', +bright.value);
  let ledEs = null;
  function ledOpen() {
    if (ledEs) return;
    const es = ledEs = new EventSource(`/api/led?k=${encodeURIComponent(KEY)}`);
    // 서버가 거절하면 브라우저가 다시 잇지 않으므로 다음에 볼 때 새로 연다
    es.onerror = () => { if (es.readyState === EventSource.CLOSED && ledEs === es) ledEs = null; };
    es.onmessage = e => {
      if (!active()) { es.close(); ledEs = null; return; }
      const f = JSON.parse(e.data); if (!f.rgb) return;
      const on = !!settings?.ledEnabled;
      drawLed($('#dvLed', el), f.rgb);
      dots.forEach((d, i) => { const v = f.rgb.slice(i * 6, i * 6 + 6); d.setAttribute('fill', v === '000000' || !(on || f.demo) ? '#121417' : '#' + v); });
      $('#dvLedLabel', el).textContent = f.label || '꺼짐';
      status('#dvLedSt', !on ? '꺼짐' : f.linked ? '연결됨' : '연결 안 됨', on && f.linked);
      const l = $('#dvLedLink', el); l.hidden = !on || f.linked; l.textContent = f.link || 'LED 보드를 찾는 중';
      for (const b of $$('[data-demo]', el)) b.classList.toggle('primary', b.dataset.demo === f.demo);
    };
  }
  const status = (q, text, ok) => { const e = $(q, el); e.textContent = text; e.classList.toggle('ok', !!ok); };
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
  const EMPTY = '0'.repeat(384), art = { key: 'left', frames: [EMPTY], at: 0, color: 'FF0000', timer: 0, dirty: false }, acv = $('#dvArtCv', el);
  fillSelect($('#dvArtKey', el), ARTS.map(([value, text]) => ({ value, text })), art.key);
  $('#dvArtPal', el).innerHTML = PAL.map(([c, n]) => `<button class="sw" data-c="${c}" style="background:#${c}" aria-label="${n}" title="${n}"></button>`).join('')
    + '<input type="color" id="dvArtColor" aria-label="다른 색" value="#ff0000">';
  function artDraw() {
    drawLed(acv, art.frames[art.at]);
    $('#dvArtN', el).textContent = `${art.at + 1} / ${art.frames.length}`;
    $('#dvArtAdd', el).disabled = art.frames.length >= 16; $('#dvArtDel', el).disabled = art.frames.length < 2;
    $('#dvArtPlay', el).textContent = art.timer ? '멈춤' : '재생';
    for (const b of $$('[data-c]', el)) b.classList.toggle('on', b.dataset.c === art.color);
  }
  function artStop() { clearInterval(art.timer); art.timer = 0; }
  async function artLoad() {
    artStop();
    const key = $('#dvArtKey', el).value, r = await api('ledart', { name: key }); if (!r) return;
    Object.assign(art, { key, frames: r.frames, at: 0, dirty: false });
    $('#dvArtFps', el).value = r.fps; $('#dvArtOwn', el).textContent = r.own ? '직접 그린 그림' : '원래 그림';
    artDraw();
  }
  $('#dvArtOpen', el).onclick = e => {
    const box = $('#dvArt', el); box.hidden = !box.hidden; e.target.textContent = box.hidden ? '열기' : '닫기';
    if (box.hidden) artStop(); else artLoad();
  };
  $('#dvArtKey', el).onchange = e => {
    if (art.dirty && !confirm('저장하지 않은 그림이 있습니다. 버리고 넘어갈까요?')) { e.target.value = art.key; return; }
    artLoad();
  };
  for (const b of $$('[data-c]', el)) b.onclick = () => { art.color = b.dataset.c; artDraw(); };
  $('#dvArtColor', el).oninput = e => { art.color = e.target.value.slice(1).toUpperCase(); artDraw(); };
  const paint = e => {
    const r = acv.getBoundingClientRect(), x = Math.floor((e.clientX - r.left) / r.width * 8), y = Math.floor((e.clientY - r.top) / r.height * 8);
    if (x < 0 || x > 7 || y < 0 || y > 7) return;
    const i = (y * 8 + x) * 6, f = art.frames[art.at];
    art.frames[art.at] = f.slice(0, i) + art.color + f.slice(i + 6); art.dirty = true; artDraw();
  };
  acv.onpointerdown = e => { artStop(); acv.setPointerCapture(e.pointerId); paint(e); };
  acv.onpointermove = e => { if (e.buttons & 1) paint(e); };
  const step = d => { artStop(); art.at = (art.at + d + art.frames.length) % art.frames.length; artDraw(); };
  $('#dvArtPrev', el).onclick = () => step(-1); $('#dvArtNext', el).onclick = () => step(1);
  $('#dvArtAdd', el).onclick = () => { artStop(); art.frames.splice(art.at + 1, 0, art.frames[art.at]); art.at++; art.dirty = true; artDraw(); };
  $('#dvArtDel', el).onclick = () => { artStop(); art.frames.splice(art.at, 1); art.at = Math.min(art.at, art.frames.length - 1); art.dirty = true; artDraw(); };
  $('#dvArtClear', el).onclick = () => { artStop(); art.frames[art.at] = EMPTY; art.dirty = true; artDraw(); };
  const fps = () => Math.min(20, Math.max(1, Math.round(+$('#dvArtFps', el).value) || 1));
  $('#dvArtFps', el).onchange = e => { e.target.value = fps(); art.dirty = true; if (art.timer) { artStop(); artPlay(); } };
  function artPlay() { art.timer = setInterval(() => { if (current !== 'devices') { artStop(); return; } art.at = (art.at + 1) % art.frames.length; artDraw(); }, 1000 / fps()); artDraw(); }
  $('#dvArtPlay', el).onclick = () => { if (art.timer) { artStop(); artDraw(); } else artPlay(); };
  $('#dvArtSave', el).onclick = async () => {
    const r = await act('ledArtSet', { name: art.key, fps: fps(), frames: art.frames });
    if (r?.ok) { await act('ledDemo', { name: art.key }); toast('그림을 저장했습니다.'); artLoad(); }
  };
  $('#dvArtReset', el).onclick = async () => {
    if (!confirm('직접 그린 그림을 지우고 원래 그림으로 되돌릴까요?')) return;
    await act('ledArtSet', { name: art.key }); artLoad();
  };

  // ---- 대시보드 화면 구성: 진짜 대시보드를 견본 값으로 띄워 놓고 칸을 눌러 바꾼다 ----
  let dash = null, pg = 'drive', slot = '';
  const KIND = { c: 'cells', p: 'panels', n: 'nums' }, layout = () => settings.dashLayout;
  function phoneTab(k) {
    for (const b of $$('[data-pt]', el)) { b.classList.toggle('on', b.dataset.pt === k); b.setAttribute('aria-pressed', b.dataset.pt === k); }
    for (const p of $$('[data-pp]', el)) p.hidden = p.dataset.pp !== k;
    if (k !== 'look') { $('#dvPrev', el).replaceChildren(); dash = null; return; }
    const f = document.createElement('iframe');
    f.title = '대시보드 미리보기'; f.src = `/?k=${encodeURIComponent(KEY)}&edit=1`;
    f.onload = () => { dash = f.contentWindow.DASH || null; if (!dash) return; dash.onpick = s => { slot = s; drawPick(); }; showPg(pg); };
    $('#dvPrev', el).replaceChildren(f);
  }
  for (const b of $$('[data-pt]', el)) b.onclick = () => phoneTab(b.dataset.pt);
  function showPg(k) {
    pg = k; if (k !== 'drive' && slot[0] !== 'c' || k === 'timing' || k === 'race') slot = '';
    drawLayout();
  }
  for (const b of $$('[data-pg]', el)) b.onclick = () => showPg(b.dataset.pg);
  function drawLayout() {
    if (!dash || !settings) return;
    dash.apply(layout()); dash.page(pg);
    const on = layout().pages;
    for (const b of $$('[data-pg]', el)) { b.classList.toggle('primary', b.dataset.pg === pg); b.classList.toggle('offpg', !on.includes(b.dataset.pg)); }
    const c = $('#dvPgOn', el); c.checked = on.includes(pg); c.disabled = c.checked && on.length === 1;   // 탭 하나는 남긴다
    drawPick();
  }
  function drawPick() {
    dash.select(slot);
    const box = $('#dvPick', el);
    if (!slot) { box.innerHTML = pg === 'drive' || pg === 'track' ? '<div class="muted hint">바꿀 칸을 누르세요.</div>' : ''; return; }
    const i = +slot.slice(1), chips = (list, s, now) => `<div class="btns">${list.map(([id, t]) => `<button class="btn sm${id === now ? ' primary' : ''}" data-put="${s}" data-id="${id}">${t}</button>`).join('')}</div>`;
    const panel = p => `<div class="label">${['왼쪽', '가운데', '오른쪽'][p]} 자리</div>` + chips(dash.panels, 'p' + p, layout().panels[p]);
    box.innerHTML = slot[0] === 'p' ? panel(i)
      : `<div class="label">${slot[0] === 'c' ? `아래 줄 ${i + 1}번째 칸` : `숫자 ${i % 4 + 1}`}</div>` + chips(dash.items, slot, layout()[KIND[slot[0]]][i]) + (slot[0] === 'n' ? panel(i >> 2) : '');
    for (const b of $$('[data-put]', box)) b.onclick = () => put(b.dataset.put, b.dataset.id);
  }
  async function save(y) { settings.dashLayout = y; drawLayout(); await set('dashLayout', y); }
  function put(s, id) {
    const kind = KIND[s[0]], i = +s.slice(1), y = structuredClone(layout()), a = y[kind], from = s[0] === 'n' ? i - i % 4 : 0, to = s[0] === 'n' ? from + 4 : a.length;
    // 같은 줄에 이미 있는 항목을 고르면 두 칸을 맞바꾼다
    const j = id === 'none' || id === 'nums' ? -1 : a.findIndex((v, k) => v === id && k >= from && k < to);
    if (j >= 0) a[j] = a[i];
    a[i] = id;
    if (s[0] === 'p') slot = id === 'nums' ? 'n' + i * 4 : s;
    save(y);
  }
  $('#dvPgOn', el).onchange = e => {
    const y = structuredClone(layout()); y.pages = ['drive', 'track', 'timing', 'race'].filter(p => p === pg ? e.target.checked : y.pages.includes(p)); save(y);
  };
  $('#dvLayReset', el).onclick = async () => {
    if (!confirm('대시보드를 처음 구성으로 되돌릴까요?')) return;
    slot = ''; await set('dashLayout', null); await load(); drawLayout();
  };
  phoneTab('link');

  // ---- 불러오기 ----
  let timer = 0;
  async function load() {
    clearTimeout(timer);
    ledOpen();
    const s = settings = await api('settings');
    for (const i of $$('input[data-set]', el)) i.checked = !!s[i.dataset.set];
    for (const i of $$('[data-mod]', el)) i.checked = !s.ledOff.includes(i.dataset.mod);
    for (const b of $$('[data-ovn]', el)) b.classList.toggle('primary', +b.dataset.ovn === s.overlayCars);
    for (const b of $$('[data-gear]', el)) b.classList.toggle('primary', +b.dataset.gear === s.ledGear);
    for (const i of $$('[data-ov]', el)) { if (document.activeElement !== i) i.value = s[i.dataset.ov]; i.nextElementSibling.textContent = i.value + '%'; }
    if (document.activeElement !== bright) bright.value = s.ledBrightness;
    $('#dvLedBrightV', el).textContent = bright.value + '%';
    drawTables(s);
    $('#dvPhone', el).style.display = s.lan ? '' : 'none';
    const shown = [s.widget && '위젯', s.overlayRel && '간격표', s.overlayStd && '순위표'].filter(Boolean);
    status('#dvGameSt', shown.join(', ') || '꺼짐', shown.length);
    if (!s.ledEnabled) status('#dvLedSt', '꺼짐');
    status('#dvPhoneSt', s.lanError ? '켜지 못함' : !s.lan ? '꺼짐' : s.lan.clients > 0 ? `접속한 기기 ${s.lan.clients}대` : '접속한 기기 없음', s.lan?.clients > 0);
    if (s.claude) {
      status('#dvClaudeSt', s.claude.linked ? '연결함' : '연결 안 함', s.claude.linked);
      const b = $('#dvClaudeBtn', el); b.textContent = s.claude.linked ? '연결 끊기' : '연결하기'; b.classList.toggle('primary', !s.claude.linked);
      const n = $('#dvClaudeNote', el); if (document.activeElement !== n && !n.dataset.dirty) n.value = s.claude.note;
    }
    $('#dvOvDemo', el).textContent = s.overlayDemo ? '예시 끄기' : '예시 띄우기';
    const link = $('#dvOvLink', el); link.hidden = !s.overlayStatus; link.textContent = s.overlayStatus;
    const err = $('#dvLanError', el); err.hidden = !s.lanError; err.textContent = s.lanError;
    $('#dvLan', el).hidden = !s.lan;
    if (s.lan) {
      $('#dvDash', el).textContent = s.lan.dash; $('#dvApp', el).textContent = s.lan.app;
      $('#dvQrDash', el).src = s.lan.qrDash; $('#dvQrApp', el).src = s.lan.qrApp;
      const more = $('#dvMore', el); more.hidden = !s.lan.more.length; more.innerHTML = s.lan.more.map(esc).join('<br>');
    }
    if (document.activeElement !== $('#dvPort', el)) $('#dvPort', el).value = s.port;
    requestAnimationFrame(() => requestAnimationFrame(() => el.classList.add('anim')));   // 처음 채울 때는 스위치가 움직이지 않게
    // 접속한 기기 수, 예시가 꺼지는 것, 게임 연결 상태는 알려 오지 않으므로 보고 있는 동안 다시 읽는다
    clearTimeout(timer);
    if (s.lan || s.overlayDemo || s.overlayStatus) timer = setTimeout(() => { if (active()) load(); }, 3000);
  }
  document.addEventListener('visibilitychange', () => { if (active()) load(); });
  /** 위젯을 게임 위에서 바로 닫았을 때 스위치도 따라가게. */
  function tick() { if (settings && live.widget != null && !!live.widget !== !!settings.widget) { settings.widget = !!live.widget; load(); } }
  return { el, load, tick, shown: load };
})();
