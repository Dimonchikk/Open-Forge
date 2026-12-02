# Open Forge 3 — збирання в один файл OpenForge.exe (уже з .NET усередині — нічого доставляти не треба).
# Запуск:  powershell -ExecutionPolicy Bypass -File build.ps1
# Потрібен .NET 8 SDK. Якщо його немає, скрипт поставить його в папку користувача (без прав адміністратора).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

function Find-Dotnet {
    $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    foreach ($d in @((Get-Command dotnet -ErrorAction SilentlyContinue).Source, $local)) {
        if ($d -and (Test-Path $d) -and ((& $d --list-sdks) -match '^8\.')) { return $d }
    }
    Write-Host 'Не знайдено .NET 8 SDK — ставлю в папку користувача...'
    $script = Join-Path $env:TEMP 'dotnet-install.ps1'
    Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script
    & $script -Channel 8.0 -InstallDir (Split-Path $local) -NoPath
    return $local
}

$dotnet = Find-Dotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$out = Join-Path $root 'publish'

$exe = Join-Path $out 'OpenForge.exe'
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { throw 'Open Forge зараз запущений з папки publish. Закрий його й запусти збирання ще раз.' }
}

Write-Host 'Збираю OpenForge.exe...'
& $dotnet publish (Join-Path $root 'src\OpenForge.App\OpenForge.App.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw 'Помилка збирання — подробиці вище.' }

$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Готово: $exe ($size МБ)"
