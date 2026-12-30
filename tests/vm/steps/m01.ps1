# The program as it ships, from its ZIP: what is in it, how long it takes to start, how much memory it uses, whether it rests and whether it closes.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$zip = Join-Path $PSScriptRoot 'program.zip'; $app = "$base\program"
if (!(Test-Path $app)) { Expand-Archive -LiteralPath $zip -DestinationPath $app }
$app = "$app\wsl-disk-manager"  # The one folder in the ZIP, with App, Data and the program.
$exe = "$app\WSL Disk Manager.exe"
"zip $((Get-FileHash $zip).Hash.ToLower()), $([Math]::Round((Get-Item $zip).Length / 1MB)) MB; unpacked $([Math]::Round((Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)) MB"
Get-ChildItem $app -Recurse -File | ForEach-Object { "  $($_.FullName.Substring($app.Length + 1))" }
"version $((Get-Item $exe).VersionInfo.ProductVersion), $((Get-Item $exe).VersionInfo.ProductName)"
$times = @()
foreach ($round in 0..5) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $run = Start-Process $exe -WorkingDirectory $app -PassThru; $null = $run.Handle
    while ($run.MainWindowHandle -eq 0 -and !$run.HasExited -and $watch.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 15; $run.Refresh() }
    $null = $run.WaitForInputIdle(30000); $seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 2); $times += $seconds
    if ($run.MainWindowHandle -eq 0) { "WRONG  no window, exit $(if ($run.HasExited) { $run.ExitCode })"; continue }
    # The list of disks comes from Windows and Linux, so it is measured on its own.
    $window = [Windows.Automation.AutomationElement]::FromHandle($run.MainWindowHandle)
    $rest = $run.TotalProcessorTime; $still = 0
    while ($still -lt 2 -and $watch.Elapsed.TotalSeconds -lt 40) { Start-Sleep -Seconds 1; $run.Refresh(); if (($run.TotalProcessorTime - $rest).TotalMilliseconds -lt 30) { $still++ } else { $still = 0 }; $rest = $run.TotalProcessorTime }
    $before = $run.TotalProcessorTime; Start-Sleep -Seconds 3; $run.Refresh()
    $focus = $window.FindAll('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::IsKeyboardFocusableProperty, $true)).Count
    "start $round $seconds s, title '$($run.MainWindowTitle)', responds $($run.Responding), $focus things to use, memory $([Math]::Round($run.WorkingSet64 / 1MB)) MB, private $([Math]::Round($run.PrivateMemorySize64 / 1MB)) MB, processor in 3 idle seconds $([Math]::Round(($run.TotalProcessorTime - $before).TotalMilliseconds)) ms"
    $null = $run.CloseMainWindow()
    if (!$run.WaitForExit(10000)) { 'WRONG  it does not close'; & taskkill.exe /T /F /PID $run.Id | Out-Null } elseif ($run.ExitCode -ne 0) { "WRONG  exit $($run.ExitCode)" }
}
"first start $($times[0]) s, the middle one of the next five $(($times[1..5] | Sort-Object)[2]) s"
"the folder afterwards:"; Get-ChildItem "$app\Data" -Recurse -ErrorAction SilentlyContinue | ForEach-Object { "  $($_.FullName.Substring($app.Length + 1)), $($_.Length)" }
