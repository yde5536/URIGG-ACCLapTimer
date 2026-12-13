# 새 버전을 GitHub Releases에 올린다.
# 사용법 (저장소 루트에서, 먼저 csproj의 <Version>을 올리고 build-installer.ps1로 설치 파일을 만든 뒤):
#   powershell -ExecutionPolicy Bypass -File scripts\release.ps1 "이번 버전에서 바뀐 점"
#
# 설치 파일은 버전이 붙은 이름과 함께 고정 이름(AccLapTimer-setup.exe)으로도 올린다.
# 그래서 아래 주소가 항상 최신 버전을 내려받는다:
#   https://github.com/yde5536/URIGG-ACCLapTimer/releases/latest/download/AccLapTimer-setup.exe
#
# gh CLI(GitHub CLI)에 로그인되어 있어야 한다.
param([string]$Notes = "")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$repo = "yde5536/URIGG-ACCLapTimer"
[xml]$proj = Get-Content "AccLapTimer\AccLapTimer.App\AccLapTimer.App.csproj" -Encoding UTF8
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$tag = "v$version"
$installer = "build\AccLapTimer_${version}_x64-setup.exe"
if (-not (Test-Path $installer)) { throw "$installer 가 없습니다. 먼저 scripts\build-installer.ps1 을 실행하세요." }
if (-not $Notes) { $Notes = "$tag 업데이트" }

# Windows PowerShell 5.1은 외부 명령이 stderr에 쓴 글자를 오류로 바꿔 멈추므로, gh 호출은 종료 코드로만 판단한다
$ErrorActionPreference = "Continue"
gh release view $tag -R $repo 2>&1 | Out-Null
if ($LASTEXITCODE -eq 0) { throw "$tag 릴리스가 이미 있습니다. csproj의 <Version>을 올리세요." }

$stable = Join-Path $env:TEMP "AccLapTimer-setup.exe"
Copy-Item $installer $stable -Force
gh release create $tag $installer $stable -R $repo --target main --title $tag --notes $Notes
if ($LASTEXITCODE -ne 0) { throw "릴리스 실패" }
Remove-Item $stable
Write-Host "올림: https://github.com/$repo/releases/tag/$tag"
