# 설치 파일을 만든다: 테스트 → 앱 게시(런타임 포함 단일 exe) → Inno Setup 컴파일.
# 사용법 (저장소 루트에서):  powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
# 버전은 AccLapTimer\AccLapTimer.App\AccLapTimer.App.csproj 의 <Version> 을 쓴다.
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

[xml]$proj = Get-Content "AccLapTimer\AccLapTimer.App\AccLapTimer.App.csproj" -Encoding UTF8
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "csproj에서 <Version>을 찾지 못했습니다." }
Write-Host "버전 $version"

dotnet test AccLapTimer\AccLapTimer.sln
if ($LASTEXITCODE -ne 0) { throw "테스트 실패" }

# 런타임을 함께 넣는다: 받는 사람 PC에 .NET이 없어도 바로 실행되게.
$publish = Join-Path $root "build\publish"
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish AccLapTimer\AccLapTimer.App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw "게시 실패" }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6이 없습니다. winget install JRSoftware.InnoSetup" }
& $iscc "/DAppVersion=$version" "/DPublishDir=$publish" "installer\AccLapTimer.iss"
if ($LASTEXITCODE -ne 0) { throw "설치 파일 컴파일 실패" }

Get-Item "build\AccLapTimer_${version}_x64-setup.exe" | Select-Object Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
