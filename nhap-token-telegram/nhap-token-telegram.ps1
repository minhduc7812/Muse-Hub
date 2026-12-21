# Nhap token bot Quan gia cho sanh chung Muse Hub v13 - chi tai may van phong, khong qua chat.
# Token nhap an (khong hien man hinh), ghi vao %LOCALAPPDATA%\MuseHub\data\settings.json (TelegramBotToken).
$ErrorActionPreference = 'Stop'
$dataDir = Join-Path $env:LOCALAPPDATA 'MuseHub\data'
$settingsFile = Join-Path $dataDir 'settings.json'
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null

Write-Host 'Nhap token bot Quan gia (dan vao, chu khong hien), roi Enter:'
$secure = Read-Host -AsSecureString
$token = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
  [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
$token = $token.Trim()
if ($token -notmatch '^\d{5,}:[A-Za-z0-9_-]{30,}$') {
  Write-Host 'Token khong dung dang - chua ghi gi. Chay lai goi nay.'
  exit 1
}

$settings = @{}
if (Test-Path $settingsFile) {
  Copy-Item $settingsFile "$settingsFile.bak-$(Get-Date -Format yyyyMMdd-HHmmss)" -Force
  try {
    $old = Get-Content $settingsFile -Raw | ConvertFrom-Json
    foreach ($p in $old.PSObject.Properties) { $settings[$p.Name] = $p.Value }
  } catch { }
}
$settings['TelegramBotToken'] = $token
$settings | ConvertTo-Json -Depth 5 | Set-Content $settingsFile -Encoding utf8
$token = $null
Write-Host 'DA GHI token vao settings Muse Hub tai may. Mo lai Muse Hub, sanh chung tu lay tin tram moi 10 giay.'
