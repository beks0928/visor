# Ставит последнюю версию Visor для Windows из релиза на GitHub и запускает.
#
#   irm https://raw.githubusercontent.com/beks0928/visor/main/windows/scripts/install.ps1 | iex
#
# Архив проверяется по контрольной сумме из релиза. Visor ставится для текущего пользователя
# в %LOCALAPPDATA%\Programs\Visor (права администратора не нужны), ярлык появляется в меню «Пуск».
$ErrorActionPreference = 'Stop'
$repo = if ($env:VISOR_REPO) { $env:VISOR_REPO } else { 'beks0928/visor' }
$base = if ($env:VISOR_BASE_URL) { $env:VISOR_BASE_URL } else { "https://github.com/$repo/releases/latest/download" }
$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
$zip = "Visor-Windows-$arch.zip"
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Visor'

if ([Environment]::OSVersion.Version.Build -lt 19041) { Write-Host 'Нужна Windows 10 версии 2004 или новее.'; exit 1 }

$work = Join-Path ([IO.Path]::GetTempPath()) ("visor-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Write-Host '==> Скачиваю Visor'
    Invoke-WebRequest "$base/$zip" -OutFile (Join-Path $work $zip) -UseBasicParsing
    Invoke-WebRequest "$base/SHA256SUMS-windows" -OutFile (Join-Path $work 'SHA256SUMS') -UseBasicParsing

    Write-Host '==> Проверяю контрольную сумму'
    $expected = (Get-Content (Join-Path $work 'SHA256SUMS') | Where-Object { $_ -match " $([regex]::Escape($zip))$" }) -replace '\s.*$', ''
    $actual = (Get-FileHash (Join-Path $work $zip) -Algorithm SHA256).Hash.ToLowerInvariant()
    if (-not $expected -or $expected.ToLowerInvariant() -ne $actual) {
        Write-Host 'Контрольная сумма не совпала: архив повреждён или подменён. Установка отменена.'
        exit 1
    }

    Write-Host "==> Устанавливаю в $dest"
    Get-Process Visor -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Expand-Archive (Join-Path $work $zip) -DestinationPath $dest -Force
    $exe = Join-Path $dest 'Visor.exe'
    Unblock-File $exe

    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Visor.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($menu)
    $link.TargetPath = $exe
    $link.Save()

    if (-not $env:VISOR_NO_OPEN) { Start-Process $exe }
    Write-Host '==> Готово. Visor висит сверху по центру экрана.'
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
