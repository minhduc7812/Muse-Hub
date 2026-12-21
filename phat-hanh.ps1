param([Parameter(Mandatory=$true)][string]$Version)
# Dung: .\phat-hanh.ps1 10.1.0  -> gan tag v10.1.0 va day len GitHub, Actions tu build + Release.
git add -A
git commit -m "Muse Hub $Version"
git tag "v$Version"
git push origin HEAD --tags
Write-Host "Da day tag v$Version. GitHub Actions se build exe + latest.json + Release."
