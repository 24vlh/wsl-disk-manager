# What the two parts about the folder that a person carries along have in common, m03 and m04.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [Windows.Automation.AutomationElement]; $under = [Windows.Automation.TreeScope]
$one = 'wsl-disk-manager'; $name = 'WSL Disk Manager.exe'; $disk = 'carried'
$zip = Join-Path $PSScriptRoot 'program.zip'; $before = Join-Path $PSScriptRoot 'before.zip'
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
function Tell($Good, $What) { if ($Good) { "ok     $What" } else { "WRONG  $What"; if ($script:said) { "       the window said last: $($script:said.Substring(0, [Math]::Min(1500, $script:said.Length)))" } } }
function Unpack($Package, $To) { Expand-Archive -LiteralPath $Package -DestinationPath $To; if (Test-Path "$To\$one\$name") { "$To\$one" } else { $To } }
function Every { foreach ($window in $ui::RootElement.FindAll($under::Children, [Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty, $run.Id))) { $window.FindAll($under::Descendants, [Windows.Automation.Condition]::TrueCondition) } }
function Words { (Every | Where-Object { $_.Current.Name } | ForEach-Object { $_.Current.Name } | Select-Object -Unique) -join ' | ' }
function Wait-Words($What, $Seconds) { $until = (Get-Date).AddSeconds($Seconds); do { $script:said = Words; if ($said -cmatch $What) { return $true }; Start-Sleep -Milliseconds 400 } while ((Get-Date) -lt $until); $false }
function Press($What) {
    foreach ($try in 1..40) {
        $button = Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Button|MenuItem' -and $_.Current.Name -match $What -and $_.Current.IsEnabled } | Select-Object -First 1; $way = $null
        if ($button -and $button.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$way)) { $way.Invoke(); Start-Sleep 1; return }
        Start-Sleep -Milliseconds 400
    }
    "WRONG  no button '$What'"
}
function Fill($What, $Value) {
    foreach ($try in 1..25) {
        $field = Every | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Edit' -and $_.Current.Name -match $What } | Select-Object -First 1; $way = $null
        if ($field -and $field.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$way)) { $way.SetValue($Value); Start-Sleep 1; return }
        Start-Sleep -Milliseconds 400
    }
    "WRONG  no field '$What'"
}
function Open($Folder) { $script:run = Start-Process "$Folder\$name" -PassThru; $null = $run.Handle; if (!(Wait-Words 'New disk' 60)) { "WRONG  no window from $Folder" } }
function Close { $run.Refresh(); $null = $run.CloseMainWindow(); if (!$run.WaitForExit(15000)) { 'WRONG  it does not close'; & taskkill.exe /T /F /PID $run.Id | Out-Null } elseif ($run.ExitCode -ne 0) { "WRONG  exit $($run.ExitCode)" } }
# Everything in the folders of this account and of all accounts that is newer than the start. Windows writes there too, so all names are shown and only ours are judged.
function Written($Since, $Own) {
    $all = Get-ChildItem $env:USERPROFILE, $env:ProgramData -Recurse -File -Force -ErrorAction SilentlyContinue | Where-Object { ($_.LastWriteTime -gt $Since -or $_.CreationTime -gt $Since) -and $_.FullName -notlike "$Own\*" } | ForEach-Object { $_.FullName }
    $all | ForEach-Object { "  written: $_" }
    # The small disk that shows whether WSL really started again belongs to WSL on this computer, and WSL keeps it open. In Data it would hold the folder and its drive.
    $ours = $all | Where-Object { $_ -match 'WSL.?Disk.?Manager|WslData|Jsy|[\\][.]net[\\]' -and $_ -notmatch '[\\]WslDataDisks[\\]session-[0-9a-f-]+\.vhdx$' -and $_ -notmatch '\\(Prefetch|Recent|WER|CrashDumps|INetCache|Windows Defender)\\' }
    Tell (!$ours) "nothing of the app is written outside its folder $($ours -join ', ')"
}
