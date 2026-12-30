# The program as it ships from two other folders: one with a space in its name, and one that can only be read. It has to open in both, and in the second one to say that nothing is kept.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$zip = Join-Path $PSScriptRoot 'program.zip'
$me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
"works as administrator: $(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)); .NET of its own on this PC: $(Test-Path "$env:ProgramFiles\dotnet")"
foreach ($folder in "$base\My disk tools", "$base\Only read") {
    if (Test-Path $folder) { & icacls.exe $folder /remove:d "*$me" | Out-Null; Remove-Item -LiteralPath $folder -Recurse -Force }
    Expand-Archive -LiteralPath $zip -DestinationPath $folder
    $app = "$folder\wsl-disk-manager"
    $closed = $folder -like '*Only read'
    # What is in it can still be read and started. Nothing can be written, neither beside the program nor below it.
    if ($closed) { & icacls.exe $folder /deny "*${me}:(OI)(CI)(WD,AD,WEA,WA)" | Out-Null; try { [IO.File]::WriteAllText("$folder\try.txt", 'x'); 'WRONG  the folder can still be written to' } catch { "nothing can be written there: $($_.Exception.InnerException.GetType().Name)" } }
    "== $folder"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $run = Start-Process "$app\WSL Disk Manager.exe" -PassThru; $null = $run.Handle
    while ($run.MainWindowHandle -eq 0 -and !$run.HasExited -and $watch.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 20; $run.Refresh() }
    if ($run.MainWindowHandle -eq 0) { "WRONG  no window, exit $(if ($run.HasExited) { $run.ExitCode })"; continue }
    "a window after $([Math]::Round($watch.Elapsed.TotalSeconds, 2)) s"
    $window = [Windows.Automation.AutomationElement]::FromHandle($run.MainWindowHandle); $says = ''
    while ($watch.Elapsed.TotalSeconds -lt 40 -and $says -notmatch 'No disk in the list yet|disks? (is|are) connected') {
        Start-Sleep -Milliseconds 500
        $says = ($window.FindAll('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text)) | ForEach-Object { $_.Current.Name }) -join ' | '
    }
    "  $says"
    $told = $says -match 'Settings are not kept'
    if ($told -ne $closed) { "WRONG  it says that nothing is kept: $told" } else { "ok     it says that nothing is kept: $told" }
    $null = $run.CloseMainWindow()
    if (!$run.WaitForExit(10000)) { 'WRONG  it does not close'; & taskkill.exe /T /F /PID $run.Id | Out-Null } elseif ($run.ExitCode -ne 0) { "WRONG  exit $($run.ExitCode)" } else { 'ok     it closes' }
    $data = Test-Path "$app\Data\settings.json"
    if ($data -eq $closed) { "WRONG  settings beside the program: $data" } else { "ok     settings beside the program: $data" }
    if ($closed) { & icacls.exe $folder /remove:d "*$me" | Out-Null }
}
