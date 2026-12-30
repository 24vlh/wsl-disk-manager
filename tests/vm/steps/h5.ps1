# Dies after each single change, restarts Linux and looks what is left. The script goes on where it stopped, until it says ALL DONE.
$clock = [Diagnostics.Stopwatch]::StartNew()
$plan = if ($distro -like 'CentOS*') { @('', 'disconnect', 'off', 'shutdown'), @('', 'connect', 'off', 'shutdown'), @('', 'disconnect', 'on', 'terminate'), @('', 'connect', 'on', 'terminate') }
        else { @('--short', 'disconnect', 'off', 'terminate'), @('--short', 'connect', 'off', 'terminate'), @('--short', 'disconnect', 'on', 'shutdown'), @('--short', 'connect', 'on', 'shutdown') }
$place = "$base\next.txt"
$row, $step = if (Test-Path $place) { (Get-Content $place) -split ' ' | ForEach-Object { [int]$_ } } else { 0, 1 }
while ($row -lt $plan.Count -and $clock.Elapsed.TotalSeconds -lt 230) {
    $kind, $what, $auto, $how = $plan[$row]
    $null = L "$py clean"
    $null = Try-Wsl --mount $a --vhd --bare
    $stop = (L "$py $kind crash $what $step $auto '$a'") -join ' '
    if ($stop -match '"at": "(end|could)' -or $stop -notmatch '"at"') { "$row|$kind|$what|$auto|$how|END|$step|$stop"; $row++; $step = 1 }
    else {
        if ($how -eq 'shutdown') { $null = Try-Wsl --shutdown } else { $null = Try-Wsl --terminate $distro }
        "$row|$kind|$what|$auto|$how|$step|$stop|$((L "$py look") -join ' ')"
        $step++
    }
    [IO.File]::WriteAllText($place, "$row $step")
}
"$(if ($row -ge $plan.Count) { 'ALL DONE' } else { 'MORE' }) after $([int]$clock.Elapsed.TotalSeconds) s"
