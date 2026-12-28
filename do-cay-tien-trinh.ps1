<#
do-cay-tien-trinh.ps1 — do RAM CAY TIEN TRINH Hub tren Windows that
(chung cat y Banana Browser 28/12/2026: cong du 100% cay cha-con,
khong do moi vo). Nhan SCRIPT: so chi that khi chay tren Windows
that; may Linux/Rocky khong do duoc, chua chay ghi chua kiem.

Cach chay 3 moc (mo Hub truoc):
  .\do-cay-tien-trinh.ps1 -Moc mo-lanh -ShaExe <sha256-exe>
  .\do-cay-tien-trinh.ps1 -Moc mo-so-chat -ShaExe <sha256-exe>
  .\do-cay-tien-trinh.ps1 -Moc thu-khay-5-phut -ChoGiay 300 -ShaExe <sha256-exe>
  .\do-cay-tien-trinh.ps1 -SelfTest
Ghi noi vao phieu-do-cay-tien-trinh.json canh script: moc, gio do,
SHA exe, so tien trinh trong cay, tong WorkingSet + PrivateMemory,
chi tiet tung pid/ten/pid cha. Khong thay Hub dang chay thi bao loi,
khong ghi so bia.
#>
param(
  [ValidateSet('mo-lanh','mo-so-chat','thu-khay-5-phut')]
  [string]$Moc = 'mo-lanh',
  [int]$ChoGiay = 0,
  [string]$TenTienTrinh = 'MuseHub',
  [string]$ShaExe = '',
  [switch]$SelfTest
)
$ErrorActionPreference = 'Stop'

if ($SelfTest) {
  # Tu kiem cu phap chinh file nay bang parser PowerShell, khong do RAM.
  $tokens = $null; $errors = $null
  [void][System.Management.Automation.Language.Parser]::ParseFile(
    $PSCommandPath, [ref]$tokens, [ref]$errors)
  if ($errors -and $errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "LOI CU PHAP: $($_.Message)" }
    exit 1
  }
  Write-Host 'SELFTEST PASS: cu phap do-cay-tien-trinh.ps1 hop le (nhan SCRIPT, chua do RAM that).'
  exit 0
}

if ($ChoGiay -gt 0) { Start-Sleep -Seconds $ChoGiay }

# Bang pid -> pid cha + ten, tu Win32_Process (du cay cha-con).
$all = Get-CimInstance Win32_Process
$byPid = @{}
$children = @{}
foreach ($p in $all) {
  $byPid[[int]$p.ProcessId] = $p
  $parent = [int]$p.ParentProcessId
  if (-not $children.ContainsKey($parent)) { $children[$parent] = @() }
  $children[$parent] += [int]$p.ProcessId
}

$roots = @($all | Where-Object { $_.Name -eq "$TenTienTrinh.exe" } |
  ForEach-Object { [int]$_.ProcessId })
if ($roots.Count -eq 0) {
  throw "Khong thay tien trinh $TenTienTrinh.exe dang chay — chua do duoc, khong ghi so."
}

# BFS tu goc Hub xuong toan bo con chau (msedgewebview2.exe...).
$tree = @()
$queue = [System.Collections.Queue]::new()
foreach ($r in $roots) { $queue.Enqueue($r) }
$seen = @{}
while ($queue.Count -gt 0) {
  $pidNow = [int]$queue.Dequeue()
  if ($seen.ContainsKey($pidNow)) { continue }
  $seen[$pidNow] = $true
  $tree += $pidNow
  if ($children.ContainsKey($pidNow)) {
    foreach ($c in $children[$pidNow]) { $queue.Enqueue($c) }
  }
}

$rows = foreach ($pidNow in $tree) {
  $info = $byPid[$pidNow]
  $proc = Get-Process -Id $pidNow -ErrorAction SilentlyContinue
  [ordered]@{
    pid = $pidNow
    pid_cha = [int]$info.ParentProcessId
    ten = $info.Name
    working_set_mb = if ($proc) { [math]::Round($proc.WorkingSet64 / 1MB, 1) } else { $null }
    private_mb = if ($proc) { [math]::Round($proc.PrivateMemorySize64 / 1MB, 1) } else { $null }
  }
}
$tongWs = ($rows | Measure-Object -Property working_set_mb -Sum).Sum
$tongPrivate = ($rows | Measure-Object -Property private_mb -Sum).Sum

$record = [ordered]@{
  moc = $Moc
  do_luc = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
  sha_exe = $ShaExe
  so_tien_trinh_cay = $tree.Count
  tong_working_set_mb = [math]::Round($tongWs, 1)
  tong_private_mb = [math]::Round($tongPrivate, 1)
  chi_tiet = @($rows)
  nguon = 'script do-cay-tien-trinh.ps1 tren Windows that, cong du cay cha-con'
}

$file = Join-Path $PSScriptRoot 'phieu-do-cay-tien-trinh.json'
$allRecords = @()
if (Test-Path $file) { $allRecords = @(Get-Content $file -Raw | ConvertFrom-Json) }
$allRecords += $record
$allRecords | ConvertTo-Json -Depth 5 | Set-Content $file -Encoding UTF8

Write-Host "Moc $Moc luc $($record.do_luc): $($tree.Count) tien trinh trong cay $TenTienTrinh, tong WorkingSet $($record.tong_working_set_mb) MB, tong Private $($record.tong_private_mb) MB."
$rows | Format-Table pid, pid_cha, ten, working_set_mb, private_mb
Write-Host "Da ghi vao $file"
