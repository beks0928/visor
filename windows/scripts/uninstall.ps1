# Убирает Visor для Windows: программу, ярлык, автозапуск и (по вопросу) данные %APPDATA%\Visor.
# Хуки агентов лучше отключить до удаления кнопкой в «Настройки → Агенты».
$ErrorActionPreference = 'SilentlyContinue'
Get-Process Visor | Stop-Process -Force
Start-Sleep -Milliseconds 500
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA 'Programs\Visor')
Remove-Item -Force (Join-Path ([Environment]::GetFolderPath('Programs')) 'Visor.lnk')
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Visor'
$data = Join-Path $env:APPDATA 'Visor'
if ((Read-Host "Удалить и данные Visor ($data)? [y/N]") -eq 'y') { Remove-Item -Recurse -Force $data }
Write-Host 'Visor удалён.'
