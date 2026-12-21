# Bat API Server Hermes tai may van phong cho Muse Hub chat thang 127.0.0.1:8642.
# Sinh khoa ngau nhien, ghi %USERPROFILE%\.hermes\.env + settings Muse Hub.
# Khong in khoa ra man hinh. Sao luu truoc khi sua. Khong xoa du lieu.
$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$hermesDir = Join-Path $env:USERPROFILE '.hermes'
$envFile = Join-Path $hermesDir '.env'
$hubData = Join-Path $env:LOCALAPPDATA 'MuseHub\data'
$settingsFile = Join-Path $hubData 'settings.json'
New-Item -ItemType Directory -Force -Path $hermesDir | Out-Null
New-Item -ItemType Directory -Force -Path $hubData | Out-Null

# Khoa ngau nhien 32 byte hex
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = -join ($bytes | ForEach-Object { $_.ToString('x2') })

# Sao luu .env + settings truoc sua
if (Test-Path $envFile) { Copy-Item $envFile "$envFile.bak-$stamp" }
if (Test-Path $settingsFile) { Copy-Item $settingsFile "$settingsFile.bak-$stamp" }

# Ghi .env: giu dong khac, thay 3 dong API_SERVER_*
$lines = @()
if (Test-Path $envFile) { $lines = @(Get-Content $envFile | Where-Object { $_ -notmatch '^\s*API_SERVER_(ENABLED|KEY|HOST|PORT)\s*=' }) }
$lines += 'API_SERVER_ENABLED=true'
$lines += "API_SERVER_KEY=$key"
$lines += 'API_SERVER_HOST=127.0.0.1'
$lines += 'API_SERVER_PORT=8642'
Set-Content -Path $envFile -Value $lines -Encoding UTF8

# Ghi settings Hub: giu truong khac, them HermesApiKey/HermesApiUrl
$settings = [ordered]@{}
if (Test-Path $settingsFile) {
  try { (Get-Content $settingsFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $settings[$_.Name] = $_.Value } } catch {}
}
$settings['HermesApiKey'] = $key
$settings['HermesApiUrl'] = 'http://127.0.0.1:8642/v1/chat/completions'
($settings | ConvertTo-Json -Depth 5) | Set-Content -Path $settingsFile -Encoding UTF8
Write-Host 'Da ghi khoa API Hermes vao .env + settings Muse Hub (khong hien khoa). Sao luu .bak-'$stamp

# Khoi dong lai hermes gateway
$hermes = Get-Command hermes -ErrorAction SilentlyContinue
if ($hermes) {
  try { & hermes gateway stop 2>$null } catch {}
  Start-Sleep -Seconds 2
  Start-Process -FilePath $hermes.Source -ArgumentList 'gateway' -WindowStyle Minimized
  Write-Host 'Da khoi dong lai hermes gateway.'
} else {
  Write-Host 'Chua thay lenh hermes trong PATH - mo Hermes/gateway thu cong roi kiem cong 8642.'
}

# Kiem cong 8642 toi da 30 giay
$open = $false
for ($i = 0; $i -lt 15; $i++) {
  Start-Sleep -Seconds 2
  try {
    $c = New-Object System.Net.Sockets.TcpClient
    $c.Connect('127.0.0.1', 8642); $open = $c.Connected; $c.Close()
  } catch { $open = $false }
  if ($open) { break }
}
if ($open) { Write-Host 'DAT: Hermes API cong 127.0.0.1:8642 dang MO. Mo Muse Hub khung Local nhan thang Hermes.' }
else { Write-Host 'CHUA MO cong 8642 sau 30 giay - kiem hermes gateway dang chay, xem log Hermes, roi chay lai file nay.' }
Read-Host 'Bam Enter de dong'
