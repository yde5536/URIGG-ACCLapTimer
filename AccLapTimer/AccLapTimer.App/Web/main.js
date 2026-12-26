'use strict';
// ---------- 실시간 ----------
// 연결된 게임 이름: 연결됐으면 그 게임, 아직이면 설정에서 고른 게임 (자동이면 "게임")
const GAME_NAME = { acc: 'ACC', ac: 'AC1' };
function gameName() { return GAME_NAME[live.game] || GAME_NAME[live.mode] || '게임'; }
function setStatus() {
  const g = gameName();
  const [t, dot, bg, border] = ({
    live: [`${g} 연결됨 · 주행 중`, '#3FB97A', '#142019', '#2E3A33'],
    pause: [`${g} 연결됨 · 일시정지`, '#E0B84C', '#1F1C13', '#3A3527'],
    menu: [`${g} 연결됨 · 메뉴에서 대기 중`, '#4C9AFF', '#141B24', '#2A3442'],
    replay: [`${g} 연결됨 · 리플레이`, '#4C9AFF', '#141B24', '#2A3442'],
    off: ['PC 연결 끊김', '#F0A6A6', '#241A1B', '#4A2F33'],
  })[live.state] || [`${g} 대기 중`, '#8A9099', '#1B1F24', '#333941'];
  const p = $('#status');
  $('span', p).textContent = t; $('i', p).style.background = dot; p.style.background = bg; p.style.borderColor = border; p.title = t;
}
let lastState = null;
// 주행을 시작하면 (서킷·차량이 바뀌면) 모든 탭의 서킷·차량 선택을 그쪽으로
let liveCombo = '';
function followLive() {
  if (!(live.state === 'live' || live.state === 'pause') || !live.track || !live.car) return;
  const k = live.track + '|' + live.car;
  if (k === liveCombo) return;
  liveCombo = k;
  if (choose({ track: live.track, car: live.car }) && tabs[current]?.combo) tabs[current].load();
}
function onLive() {
  followLive();
  const sk = `${live.state}|${live.game}|${live.mode}`;
  if (sk !== lastState) { lastState = sk; setStatus(); }
  if (current === 'drive') tabs.drive.tick();
  if (current === 'settings') tabs.settings.tick();
  if (current === 'devices') tabs.devices.tick();
}
function connect() {
  const es = new EventSource(`/api/live?k=${encodeURIComponent(KEY)}`);
  es.onmessage = e => { live = JSON.parse(e.data); onLive(); };
  es.addEventListener('changed', async () => { await loadNames(); markStale(); });
  es.addEventListener('settings', () => { tabs.settings.stale = true; if (current === 'settings') tabs.settings.load(); });
  es.onopen = async () => { if (lastState?.startsWith('off')) { await loadNames(); markStale(); } };
  es.onerror = () => {
    if (live.state !== 'off') { live = { state: 'off' }; onLive(); }
    if (es.readyState === EventSource.CLOSED) setTimeout(connect, 3000);
  };
}

// ---------- 전체 화면 (태블릿·휴대폰) ----------
function canFullscreen() { const d = document.documentElement; return !PC && !STANDALONE && !!(d.requestFullscreen || d.webkitRequestFullscreen); }
function goFullscreen() {
  const d = document.documentElement;
  if (document.fullscreenElement || document.webkitFullscreenElement) return;
  try { (d.requestFullscreen ? d.requestFullscreen({ navigationUI: 'hide' }) : d.webkitRequestFullscreen())?.catch?.(() => { }); } catch { }
}
function setupFullscreen() {
  const isFs = () => !!(document.fullscreenElement || document.webkitFullscreenElement);
  // 전체 화면이 아닐 때만 다시 켜는 버튼을 보여 준다 (실수로 빠져나왔을 때)
  const fsBtn = $('#fsBtn');
  const mark = () => {
    fsBtn.hidden = !canFullscreen() || isFs();
    if (IOS) document.body.classList.toggle('fs-ios', isFs());
  };
  fsBtn.onclick = goFullscreen;
  document.addEventListener('fullscreenchange', mark);
  document.addEventListener('webkitfullscreenchange', mark);
  mark();
  if (canFullscreen() && matchMedia('(pointer: coarse)').matches) {
    // 첫 터치에서 한 번 전체 화면으로 (브라우저는 사용자 동작이 있어야 전체 화면을 허락한다)
    document.addEventListener('click', e => { if (!e.target.closest('#fsBtn')) goFullscreen(); }, { once: true, capture: true });
  }
  // 아이폰·아이패드: Safari 전체 화면은 쓸어올리면 풀리므로, 홈 화면에 추가해 앱처럼 쓰도록 한 번 안내한다
  if (IOS && !STANDALONE && !localStorage.getItem('homeHintDone')) {
    const h = $('#hint');
    h.innerHTML = '<div>앱처럼 쓰려면: Safari 공유 버튼(□↑) → <b>홈 화면에 추가</b> → 홈 화면의 아이콘으로 여세요. 주소창 없이 열리고 쓸어올려도 풀리지 않습니다.' +
      '<br><span class="dim">PC 주소가 바뀌면 아이콘을 다시 추가해야 합니다. PC 모바일 핫스팟으로 연결하면 주소가 192.168.137.1로 고정됩니다.</span></div><button class="btn">닫기</button>';
    h.hidden = false;
    $('button', h).onclick = () => { h.hidden = true; localStorage.setItem('homeHintDone', '1'); };
  }
}

// ---------- 시작 ----------
for (const b of $$('#tabs button')) b.onclick = () => show(b.dataset.tab);
$('#gearBtn').onclick = () => show('settings');
// 맨 위로: 화면 높이의 절반 넘게 내리면 보인다 (모든 탭)
const topBtn = $('#topBtn');
main.addEventListener('scroll', () => topBtn.classList.toggle('on', main.scrollTop > main.clientHeight * 0.5), { passive: true });
topBtn.onclick = () => main.scrollTo({ top: 0, behavior: 'smooth' });
// 화면·장치: PC에서는 따로 뜨는 창으로, 다른 기기에서는 이 화면 안에
$('#devBtn').onclick = () => PC ? act('openDevices') : show('devices');
if (!KEY) main.innerHTML = '<div class="page"><div class="panel">접속 키가 없습니다. PC의 URIGG 랩노트 화면·장치 창에 있는 주소나 QR 코드로 접속하세요.</div></div>';
else {
  setStatus();
  connect();
  const names = ['drive', 'analysis', 'records', 'compare', 'wiki', 'notes', 'settings', 'devices'];
  const first = Q.get('tab') || (!PC && localStorage.getItem('appTab'));
  if (WIN) { document.body.classList.add('win'); document.title = '화면·장치'; }
  // AC1 차·서킷 이름을 먼저 받아 두고 첫 화면을 그린다
  loadNames().finally(() => show(WIN ? 'devices' : names.includes(first) ? first : 'drive'));
  setupFullscreen();
}
