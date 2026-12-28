<#
do-ram-hub.ps1 — script do RAM CAY TIEN TRINH Hub tren Windows that
(nhan SCRIPT, so chi that khi Quan chay tren Windows; Rocky Linux
khong do duoc, khong bia so).
Cay = tien trinh MuseHub goc + moi tien trinh con/chau (WebView2
msedgewebview2 renderer/GPU/utility) theo ParentProcessId.
Cach chay: mo Hub, roi chay tung moc:
  .\do-ram-hub.ps1 -Moc mo-lanh -ShaExe <sha256-exe>
  .\do-ram-hub.ps1 -Moc mo-so-chat -ShaExe <sha256-exe>
  .\do-ram-hub.ps1 -Moc thu-khay-5-phut -ChoGiay 300 -ShaExe <sha256-exe>
Ghi noi vao phieu-do-ram.json canh script: tung tien trinh trong cay
+ tong cay working/private MB, kem gio do + SHA exe.
#>
param(
  [Parameter(Mandatory=$true)][ValidateSet('mo-lanh','mo-so-chat','thu-khay-5-phut')]
  [string]$Moc,
  [int]$ChoGiay = 0,
  [string]$TenTienTrinh = 'MuseHub',
  [string]$ShaExe = ''
)
$ErrorActionPreference = 'Stop'
if ($ChoGiay -gt 0) { Start-Sleep -Seconds $ChoGiay }
$roots = @(Get-Process -Name $TenTienTrinh -ErrorAction SilentlyContinue)
if (-not $roots) { throw "Khong thay tien trinh $TenTienTrinh dang chay — chua do duoc, khong ghi so." }
$all = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, Name)
$children = @{}
foreach ($p in $all) {
  $k = [int]$p.ParentProcessId
  if (-not $children.ContainsKey($k)) { $children[$k] = @() }
  $children[$k] += $p
}
$treeIds = [System.Collections.Generic.HashSet[int]]::new()
$queue = [System.Collections.Generic.Queue[int]]::new()
foreach ($r in $roots) { $queue.Enqueue([int]$r.Id) }
while ($queue.Count -gt 0) {
  $id = $queue.Dequeue()
  if (-not $treeIds.Add($id)) { continue }
  if ($children.ContainsKey($id)) {
    foreach ($c in $children[$id]) { $queue.Enqueue([int]$c.ProcessId) }
  }
}
$doLuc = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
$rows = @()
foreach ($id in $treeIds) {
  $p = Get-Process -Id $id -ErrorAction SilentlyContinue
  if (-not $p) { continue }
  $rows += [ordered]@{
    moc = $Moc
    do_luc = $doLuc
    pid = $p.Id
    ten = $p.ProcessName
    la_goc_hub = ($roots.Id -contains $p.Id)
    working_set_mb = [math]::Round($p.WorkingSet64 / 1MB, 1)
    private_mb = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
    sha_exe = $ShaExe
    nguon = 'script do-ram-hub.ps1 cay tien trinh tren Windows that'
  }
}
$tong = [ordered]@{
  moc = $Moc
  do_luc = $doLuc
  tong_cay = $true
  so_tien_trinh_goc_hub = $roots.Count
  so_tien_trinh_cay = $rows.Count
  working_set_mb = [math]::Round(($rows | Measure-Object working_set_mb -Sum).Sum, 1)
  private_mb = [math]::Round(($rows | Measure-Object private_mb -Sum).Sum, 1)
  sha_exe = $ShaExe
  nguon = 'script do-ram-hub.ps1 cay tien trinh tren Windows that'
}
$file = Join-Path $PSScriptRoot 'phieu-do-ram.json'
$allRows = @()
if (Test-Path $file) { $allRows = @(Get-Content $file -Raw | ConvertFrom-Json) }
$allRows += $rows
$allRows += $tong
$allRows | ConvertTo-Json -Depth 4 | Set-Content $file -Encoding UTF8
$rows | Format-Table moc, do_luc, pid, ten, la_goc_hub, working_set_mb, private_mb
Write-Host "TONG CAY $Moc $doLuc : $($tong.so_tien_trinh_cay) tien trinh (goc Hub $($roots.Count), mong doi 1), WorkingSet $($tong.working_set_mb) MB, Private $($tong.private_mb) MB. Da ghi vao $file."
