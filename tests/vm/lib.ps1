# This formats disks and restarts WSL. On any other computer it stops here, before it has done anything.
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
$ErrorActionPreference = 'Continue'
$env:WSL_UTF8 = '1'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { }
$base = "$env:SystemDrive\t"; $second = 'V:'
New-Item -ItemType Directory -Force $base | Out-Null
$distro = '@DISTRO@'
# Runs a program with a time limit, so a call that never returns shows up as one.
function Run-Limited([string]$Program, [string]$Arguments, [int]$Seconds) {
    $info = New-Object Diagnostics.ProcessStartInfo $Program, $Arguments
    $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $info.StandardErrorEncoding = New-Object Text.UTF8Encoding $false
    $child = [Diagnostics.Process]::Start($info)
    $texts = $child.StandardOutput.ReadToEndAsync(), $child.StandardError.ReadToEndAsync()
    $script:code = 'time limit'
    if ($child.WaitForExit($Seconds * 1000)) { $script:code = $child.ExitCode } else { $child.Kill(); "!! no answer within $Seconds s: $Program $Arguments" }
    foreach ($text in $texts) { if ($text.Wait(3000)) { $text.Result -split "`r?`n" | Where-Object { $_ } } }
}
# Windows PowerShell drops quotation marks in arguments, so the command travels as base64.
function L([string]$Command, [string]$In = $distro, [int]$Seconds = 90) {
    $code = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Command.Replace("`r", '') + "`n"))
    Run-Limited 'wsl.exe' "-d $In -u root --cd / --exec /bin/sh -c `"t=/run/t.`$`$;echo $code|base64 -d>`$t;sh `$t;r=`$?;rm `$t;exit `$r`"" $Seconds
}
function Joined($Words) { ($Words | ForEach-Object { if ("$_" -match '\s') { "`"$_`"" } else { "$_" } }) -join ' ' }
function Try-Wsl { $out = Run-Limited 'wsl.exe' (Joined $args) 90; "wsl $($args -join ' ') -> $code  $($out -join ' ')" }
function Is-There { (Run-Limited 'wsl.exe' '--list --quiet' 60) -contains $distro }
