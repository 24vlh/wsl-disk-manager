# One part of the test with the invented PC: some of the pictures (a number), of the checks or of the widths, or the way with Tab. turn.sh writes which one.
$part = '0'
# A turn that goes on in a VM marks all its files, and unpacks its program beside the one of before. write.py fills it.
$mark = ''
# A script has five minutes and a picture takes 2.3 seconds, more while the computer is busy, so 60 pictures are enough for one part. turn.sh reads this number.
$parts = 30
# The checks, the widths and the tour are too long for one script as well. turn.sh reads this number too.
$thirds = 8
$text = Join-Path $PSScriptRoot "${mark}p$part.txt"
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$base = "$env:SystemDrive\t"; $app = "$base\app-window$mark"; $pics = "$base\pics$mark$part"
# The first start of WSL opens its welcome window, and that would lie in front of every picture.
Get-Process wslsettings -ErrorAction SilentlyContinue | ForEach-Object { [void]$_.CloseMainWindow() }
if (Test-Path $pics) { Remove-Item -Recurse -Force $pics }
if (-not (Test-Path "$app\Tests.exe")) { [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $PSScriptRoot 'app.zip'), $app) }
# The invented PC has the drives D:, E: and F:, and the fields for folders look at the real ones. letters.ps1 made them.
foreach ($drive in 'D', 'E', 'F') { if (-not (Test-Path "${drive}:\Backups")) { throw "There is no drive ${drive}:, so letters.ps1 did not do its work." } }
"free on C: $([math]::Round((Get-PSDrive C).Free / 1GB)) GB" | Out-File -Encoding utf8 $text
# The test VM shows 1024 by 768, and Windows makes no window larger than its display. The largest pictures have 1500 by 970. The size holds until the next start of Windows.
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class Display {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Version, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed; public short Colour, Duplex, Lines, Fonts, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short Dots; public int Bits, Width, Height, Flags, Rate, A, B, C, D, E, F, G, H; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int which, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref Mode mode, int how);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);
    public static string Now() { return GetSystemMetrics(0) + " by " + GetSystemMetrics(1); }
    public static int Resize(int width, int height) {
        var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode));
        if (!EnumDisplaySettings(null, -1, ref mode)) return -99;
        if (mode.Width == width && mode.Height == height) return 0;
        mode.Width = width; mode.Height = height; mode.Fields = 0x80000 | 0x100000; return ChangeDisplaySettings(ref mode, 0); } }
'@
$was = [Display]::Now(); $answer = [Display]::Resize(1920, 1080); if ($was -ne [Display]::Now()) { Start-Sleep -Seconds 2 }
"display: $was, now $([Display]::Now()), answer $answer" | Out-File -Encoding utf8 -Append $text
$clock = [Diagnostics.Stopwatch]::StartNew()
Get-Process | Where-Object MainWindowTitle | ForEach-Object { "in the way: $($_.ProcessName), $($_.MainWindowTitle)" } | Out-File -Encoding utf8 -Append $text
if ($part -match '^(checks|again)(\d+)$') {
    # They run twice in a turn, before and after the widths and the tour, because a check that passes only by chance proves nothing.
    & "$app\Tests.exe" "$($Matches[2])/$thirds" 2>&1 | Out-File -Encoding utf8 -Append $text
    "checks: exit $LASTEXITCODE, $([int]$clock.Elapsed.TotalSeconds) s" | Out-File -Encoding utf8 -Append $text
    exit 0
}
if ($part -match '^widths(\d+)$') {
    # The widths need no keyboard, so six run side by side.
    $first = 6 * ([int]$Matches[1] - 1)
    Remove-Item "$base\widths*.txt", "$base\widths*.err" -ErrorAction SilentlyContinue
    $runs = foreach ($share in ($first + 1)..($first + 6)) { Start-Process "$app\Tests.exe" "widths $share/$(6 * $thirds)" -NoNewWindow -PassThru -RedirectStandardOutput "$base\widths$share.txt" -RedirectStandardError "$base\widths$share.err" }
    foreach ($run in $runs) { $null = $run.Handle }
    foreach ($run in $runs) { if (-not $run.WaitForExit([Math]::Max(1, 270000 - $clock.ElapsedMilliseconds))) { $run.Kill(); 'TIME LIMIT in the widths' | Out-File -Encoding utf8 -Append $text } }
    Get-Content (Get-ChildItem "$base\widths*.txt", "$base\widths*.err") -Encoding utf8 | Out-File -Encoding utf8 -Append $text
    "widths: exit $(($runs | ForEach-Object ExitCode) -join ' '), $([int]$clock.Elapsed.TotalSeconds) s" | Out-File -Encoding utf8 -Append $text
    exit 0
}
if ($part -match '^tour(\d+)$') {
    & "$app\Tests.exe" tour "$PSScriptRoot\$mark$part.txt" "$($Matches[1])/$thirds" 2>&1 | Out-File -Encoding utf8 -Append $text
    "tour: exit $LASTEXITCODE, $([int]$clock.Elapsed.TotalSeconds) s" | Out-File -Encoding utf8 -Append $text
    exit 0
}
& "$app\Tests.exe" pictures $pics "$part/$parts" review 2>&1 | Out-File -Encoding utf8 -Append $text
"pictures: exit $LASTEXITCODE, $([int]$clock.Elapsed.TotalSeconds) s" | Out-File -Encoding utf8 -Append $text
$zip = Join-Path $PSScriptRoot "${mark}pics$part.zip"; if (Test-Path $zip) { Remove-Item $zip }
[IO.Compression.ZipFile]::CreateFromDirectory($pics, $zip)
exit 0
