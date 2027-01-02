# What the parts about an automatic backup at its hour and about the limits have in common, m05 to m11. It follows carry.ps1 and uses its words.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$app = "$base\hour\$one"; $disk = 'music'
function Picture($Name) {
    $at = [Windows.Forms.SystemInformation]::VirtualScreen; $image = New-Object Drawing.Bitmap $at.Width, $at.Height; $draw = [Drawing.Graphics]::FromImage($image)
    try { $draw.CopyFromScreen($at.Location, [Drawing.Point]::Empty, $at.Size); $image.Save("$base\$Name.png"); Compress-Archive -Update -Path "$base\$Name.png" -DestinationPath (Join-Path $PSScriptRoot "real${turn}.zip") } catch { "no picture $Name, $($_.Exception.Message)" } finally { $draw.Dispose(); $image.Dispose() }
}
function Start-App { $script:run = Start-Process "$app\$name" -PassThru; $null = $run.Handle }
function Expand($What) {
    foreach ($try in 1..25) {
        foreach ($button in Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Button|MenuItem' -and $_.Current.Name -match $What -and $_.Current.IsEnabled }) {
            $way = $null
            if ($button.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$way)) { $way.Expand(); Start-Sleep 1; return }
        }
        Start-Sleep -Milliseconds 400
    }
    "WRONG  nothing to open '$What'. There is: $((Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Button' } | ForEach-Object { $_.Current.Name }) -join ' | ')"
}
# The list can be drawn again while a menu opens, and that closes it. So both are tried again together.
function Pick($Row, $What) {
    foreach ($try in 1..5) { Expand "^More for $Row$"; if (Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'MenuItem' -and $_.Current.Name -match $What }) { break }; Start-Sleep 2 }
    Press $What
}
function Choose($What) {
    $pick = Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'RadioButton' -and $_.Current.Name -match $What } | Select-Object -First 1; $way = $null
    if ($pick -and $pick.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$way)) { $way.Select(); Start-Sleep 1 } else { "WRONG  nothing to choose '$What'" }
}
function Tick($What) {
    $box = Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'CheckBox|Button' -and $_.Current.Name -match $What -and $_.GetSupportedPatterns().ProgrammaticName -contains 'TogglePatternIdentifiers.Pattern' } | Select-Object -First 1
    if ($box) { $box.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 600 } else { "WRONG  nothing to tick '$What'" }
}
function Kept { Get-Content "$app\Data\log.txt" -Tail 12 -ErrorAction SilentlyContinue | ForEach-Object { "  log: $_" } }
function Hourly-Task { Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like 'WSL Disk Manager backups*' } }
# Moves the clock of this machine close to the next full hour, and waits until Windows has done what it does then. Only an administrator moves the clock.
function To-The-Hour([int]$Days = 0) {
    $before = (Get-ScheduledTaskInfo (Hourly-Task)).LastRunTime
    $now = (Get-Date).AddDays($Days); Set-Date $now.Date.AddHours($now.Hour + 1).AddSeconds(-15) | Out-Null; "the clock says $(Get-Date -Format 's')"
    $end = (Get-Date).AddSeconds(200); do { Start-Sleep 3; $info = Get-ScheduledTaskInfo (Hourly-Task) } while ((Get-Date) -lt $end -and ($info.LastRunTime -eq $before -or (Hourly-Task).State -eq 'Running'))
    "ran $($info.LastRunTime.ToString('s')), result $($info.LastTaskResult), now $(Get-Date -Format 's')"; Tell ($info.LastRunTime -ne $before -and $info.LastTaskResult -eq 0) 'Windows started it at the full hour'; Kept
}
# The three disks of m10 and m11.
$all = $disk, 'red', 'blue'
function There { @($all | Where-Object { (L "findmnt -n -o TARGET /$_" $distro) -match "/$_" }) -join ' ' }
function All-Off { $all | ForEach-Object { Tick "^$_$" }; Press '^Disconnect$'; Press '^Disconnect \d disks?$'; $null = Wait-Words 'disks? (is|are) disconnected\.' 90 }
