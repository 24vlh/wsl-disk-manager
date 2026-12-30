# What the steps h1 to h9 share. They use wsl-disk.py alone, without the engine.
$disks = "$base\helper-disks"; New-Item -ItemType Directory -Force $disks | Out-Null
$a = "$disks\a.vhdx"; $py = 'python3 -B /root/helper/helper.py'; $size = 1GB
function Known { $k = (L 'cat /root/helper/disk.json') -join '' | ConvertFrom-Json; $script:id = $k.image; $script:uuid = $k.uuid }
function Move-Free($From, $To) { for ($i = 0; $i -lt 20; $i++) { try { [IO.File]::Move($From, $To); "moved after $i s"; return } catch { Start-Sleep 1 } }; 'could not move' }
function Can-Open([string]$File) {
    try { [IO.File]::Open($File, 'Open', 'Read', 'None').Dispose(); "exclusive open works: $File" } catch { "exclusive open fails: $File  $($_.Exception.GetBaseException().Message)" }
}
# Looks from Windows only. It never starts WSL.
function Wait-Idle([int]$Seconds = 200) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds -and (Get-Process vmmemWSL,vmmem -ErrorAction SilentlyContinue)) { Start-Sleep 1 }
    "idle: WSL $(if (Get-Process vmmemWSL,vmmem -ErrorAction SilentlyContinue) { 'STILL RUNS' } else { 'stopped' }) after $([int]$clock.Elapsed.TotalSeconds) s"
}
