# Windows ends a script after five minutes. This one ends before, so it can still say how far it came.
$until = [DateTime]::Now.AddSeconds(280)
# Each build has a folder of its own, so a turn that goes on with a newer one never runs the old one.
$lab = "$base\lab-$((Get-FileHash (Join-Path $PSScriptRoot 'lab.zip')).Hash.Substring(0, 8))\Lab.exe"; if (!(Test-Path $lab)) { Expand-Archive -LiteralPath (Join-Path $PSScriptRoot 'lab.zip') -DestinationPath (Split-Path $lab) }
"the program is there: $(Test-Path $lab)"
function Start-Case([string]$Case, [string]$Place) {
    if (!$Place) { $Place = $Case }
    $run = @{ Case = $Case; Out = "$base\$Case.out"; Err = "$base\$Case.err"; Began = [DateTime]::Now }
    $run.Process = Start-Process $lab "--data $base\$Place --seconds $([int]($until - [DateTime]::Now).TotalSeconds) case $Case $distro $base\$Place-disks $second\$Place" -NoNewWindow -PassThru -RedirectStandardOutput $run.Out -RedirectStandardError $run.Err
    $null = $run.Process.Handle  # Without it Windows PowerShell forgets the exit code.
    $run
}
# At the time limit everything ends that the case started. Otherwise a program that it began goes on in the next case.
function End-Case($Run) {
    $left = [Math]::Max(0, [int]($until - [DateTime]::Now).TotalMilliseconds)
    $end = if ($Run.Process.WaitForExit($left)) { "exit $($Run.Process.ExitCode)" } else { & taskkill.exe /T /F /PID $Run.Process.Id 2>&1 | Out-Null; 'TIME LIMIT' }
    "== $($Run.Case)"
    Get-Content $Run.Out, $Run.Err -Encoding UTF8 | Where-Object { $_ }
    "$end, $([int]([DateTime]::Now - $Run.Began).TotalSeconds) s"
}
# One after the other, or all at once when each has a disk and a folder of its own.
function Cases([string[]]$Names, [string]$Place) { foreach ($case in $Names) { End-Case (Start-Case $case $Place) } }
function Together([string[]]$Names) { $runs = @($Names | ForEach-Object { Start-Case $_ }); $runs | ForEach-Object { End-Case $_ } }
# All at once, and each goes on where it stopped in the last run. A step with + in turn.sh repeats this until it says ALL DONE.
function In-Runs([string[]]$Names) {
    $said = @(Together $Names); $said
    $open = @($Names | Where-Object { $name = $_; -not ($said | Where-Object { $_ -match "^${name}: " -and $_ -notmatch ', goes on at ' }) })
    if ($open) { "MORE: $open" } else { 'ALL DONE' }
}
# One part of the test with the real window. Its pictures come back in a ZIP. -Killed: the program has to end itself in the middle.
function Part([string]$Name, [switch]$Killed) {
    $app = "$base\app-$((Get-FileHash (Join-Path $PSScriptRoot 'app.zip')).Hash.Substring(0, 8))"; if (!(Test-Path "$app\Tests.exe")) { Expand-Archive -LiteralPath (Join-Path $PSScriptRoot 'app.zip') -DestinationPath $app }
    $out = "$base\real-$Name.out"; $err = "$base\real-$Name.err"
    $run = Start-Process "$app\Tests.exe" "real $Name $base\real $distro $second" -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
    $null = $run.Handle
    $end = if ($run.WaitForExit([Math]::Max(0, [int]($until - [DateTime]::Now).TotalMilliseconds))) { "exit $($run.ExitCode)" } else { & taskkill.exe /T /F /PID $run.Id 2>&1 | Out-Null; 'TIME LIMIT' }
    $said = @(Get-Content $out, $err -Encoding UTF8 | Where-Object { $_ }); $said
    if ($Killed) { if ($said -match 'KILLED$') { "ALL RIGHT, part $Name ended itself in the middle" } else { "1 WRONG, part $Name did not end in the middle" } }
    $end
    if (Test-Path "$base\real\pictures\*.png") {
        $zip = Join-Path $PSScriptRoot "real${turn}.zip"
        Compress-Archive -Update -Path "$base\real\pictures\*.png" -DestinationPath $zip; Remove-Item "$base\real\pictures\*.png"
    }
}
function App-Log { "== log of the app"; Get-ChildItem "$base\real" -Recurse -Filter '*log*' -File -ErrorAction SilentlyContinue | ForEach-Object { "-- $($_.FullName)"; Get-Content -LiteralPath $_.FullName -Encoding UTF8 | Select-Object -Last 80 } }
