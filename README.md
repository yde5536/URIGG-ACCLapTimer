# URIGG-ACCLapTimer

Assetto Corsa Competizione(ACC)를 달리면 랩타임을 자동으로 기록하고, 기록을 정리·비교해 주는 Windows 프로그램.

```
[ACC 게임] ──공유 메모리(읽기 전용)──▶ [기록 스레드 50Hz] ──▶ [SQLite laps.db]
                                            │                      │
                                            ▼                      ▼
                                     [주행 탭: 실시간]   [기록 · 세션 · 비교 탭]
```

## 설치

[최신 설치 파일 내려받기](https://github.com/yde5536/URIGG-ACCLapTimer/releases/latest/download/AccLapTimer-setup.exe)

- 관리자 권한 없이 현재 사용자에게 설치됩니다. .NET이 따로 필요 없습니다.
- 프로그램을 켜 두고 ACC에서 주행을 시작하면 자동으로 기록합니다. 게임이 꺼져 있거나 메뉴에 있으면 기다립니다.
- 기록은 `문서\ACC 랩타임 기록기\laps.db`에 저장되며, 프로그램을 제거해도 남습니다.

## 구성

| 폴더 | 내용 |
|---|---|
| `AccLapTimer/AccLapTimer.Core` | 공유 메모리 읽기, 랩 판정, SQLite 저장, 통계·트랙 도미넌스 계산 |
| `AccLapTimer/AccLapTimer.App` | WPF 화면 (.NET 10) |
| `AccLapTimer/AccLapTimer.Tests` | xUnit 테스트 |
| `AccLapTimer/FakeAcc` | 게임 없이 시험하는 가짜 ACC |
| `installer/` | Inno Setup 설치 파일 스크립트 |
| `scripts/` | 설치 파일 빌드, GitHub 릴리스 |
| `PLAN.md` | 개발 계획과 진행 상황 |

## 기능

- **주행:** 현재 랩 시간, 개인 최고 대비 예상 델타, 섹터별 시간(개인 최고 대비), 이번 세션 랩 목록
- **기록:** 서킷·차량별 최고 / 평균 / 표준편차 / 이론 최고(미니 섹터 25개 최고의 합), 랩타임 추이 그래프, 전체 랩
- **세션:** 세션 목록과 세션별 랩, 비교로 보내기, 세션 삭제
- **비교:** 두 랩의 섹터 비교와 트랙 도미넌스 지도 (25개 구간마다 더 빠른 랩의 색으로 칠함, 코너 번호 자동 표시, ＋/− 버튼으로 확대·끌어서 이동, 겹치는 번호는 중요한 코너부터 남김). 랩 A·B마다 세션("오늘 오후 3:20 · 예선 12랩 · 최고 …")과 랩을 따로 고름. 코너별 비교표의 행을 누르면 지도에서 그 코너가 깜빡임. 새 랩이 생기면 "가장 빠른 랩 vs 방금 랩"으로 자동 설정
  - 코너별 비교표: 코너마다 최저 속도, 누가 몇 m 늦게 브레이크를 밟았는지, 그 코너에서 걸린 시간 차이 (코너가 많으면 시간 차이가 큰 10개 먼저)
  - 주행 데이터: 속도·시간 차이·스로틀·브레이크를 겹쳐 봄. 전체 / 섹터(S1·S2·S3) / 코너 하나(◀ ▶로 넘김)만 골라 볼 수 있고, 구간을 고르면 시간 차이는 그 구간 시작부터 다시 잼. 코너별 비교표의 행을 누르면 그 코너로 맞춰짐
  - 주행 데이터 그래프: 속도 · 누적 시간 차이 · 스로틀 · 브레이크를 거리 순으로 겹쳐 보기 (마우스를 올리면 지도에도 같은 지점 표시)
- **타이밍 위젯:** 게임 위에 띄우는 중계 화면 스타일 타이밍. 순위·이름·타이어, 현재 랩 시간, 실시간 델타(목표 기록보다 앞서면 초록·뒤지면 빨강), 목표 기록(세션 최고), 섹터 색 보라(세션 최고)·초록(직전 랩보다 빠름)·노랑(느림) (전체 화면 게임 위에도 표시)
- **휴대폰 대시보드:** 같은 와이파이의 휴대폰·아이패드 브라우저를 SimHub처럼 레이싱 대시보드로 (설정에서 켜고 주소·QR 코드로 접속, 접속 키 포함). 가로 화면 세 탭을 좌우로 밀어 전환: 주행 탭(변속 표시등·기어·속도·rpm, 타이어 온도·공기압·브레이크 온도, 순위·랩·남은 시간, 현재 랩·델타, 세션 최고·예상·지난 랩, 섹터 색)과 트랙 탭(지도 위 차 위치·진행 방향 화살표, 델타, 기어, 기온·노면·그립·깃발), 지도 탭(지도만 크게, 아래 숫자 줄도 숨김, 트랙 탭 지도를 누르면 확대되며 전환). 주행·트랙 탭 아래에 TC·TC CUT·ABS·BB·MAP·연료. 변속 시점에 화면 깜빡임, 화면 비율 자동 맞춤, 처음 한 번 누르면 화면 꺼짐 방지
- **태블릿·휴대폰에서 앱 화면:** 주행·기록·세션·비교·설정 화면이 웹 화면이라 같은 와이파이의 태블릿·휴대폰 브라우저에서도 PC와 똑같이 볼 수 있음 (보기만 가능, 설정 변경·삭제는 PC에서만). PC 창도 같은 화면을 띄움 (Microsoft Edge WebView2). 안드로이드·아이패드는 처음 한 번 누르면 전체 화면, 전체 화면에서 빠져나오면 위쪽 전체 화면 버튼으로 다시 켤 수 있음. 아이폰은 "홈 화면에 추가"로 열면 주소창 없이
- **설정:** 기록 파일 위치 변경, 주행 기록 저장, 항상 위, Windows 시작 시 자동 실행, 개인 최고·퍼플 섹터 알림음, 업데이트 확인·자동 업데이트
- 무효 랩(트랙 이탈)과 피트 랩을 구분해 통계에서 뺍니다

## 개발

```powershell
dotnet build AccLapTimer\AccLapTimer.sln
dotnet test AccLapTimer\AccLapTimer.sln

# 설치 파일 (Inno Setup 6 필요: winget install JRSoftware.InnoSetup)
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1

# 릴리스 (csproj의 <Version>을 올린 뒤)
powershell -ExecutionPolicy Bypass -File scripts\release.ps1 "바뀐 점"
```

### 게임 없이 시험하기

ACC가 켜져 있을 수 있으면 **반드시 `ACC_SHM_SUFFIX`를 설정**하세요. 설정하지 않으면 가짜 ACC가 실제 게임과 같은 공유 메모리 이름을 씁니다. 같은 이름이 이미 있으면 가짜 ACC는 실행을 거부합니다.

```powershell
$env:ACC_SHM_SUFFIX = "_test"           # 실제 게임과 겹치지 않는 공유 메모리 이름
$env:ACC_LAPTIMER_DATA = "C:\temp\acc"  # 설정·DB를 이 폴더에 (실제 기록을 건드리지 않음)
dotnet run --project AccLapTimer\AccLapTimer.App
dotnet run --project AccLapTimer\FakeAcc -- --laps 4 --speed 25
```
