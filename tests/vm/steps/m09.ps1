$turn = 'm09'
"== two backups, the plan goes, and then the limits"
Start-App; $null = Wait-Words "Connected . /$disk\b" 60
Expand "^More for $disk$"; Press '^Backups'; $null = Wait-Words 'The last one: ' 30; Picture 'the second backup'; "it says: $said"
Press '^Change'; Press '^Turn off$'; Tell (Wait-Words 'Off. The app can make them by itself' 30) 'the plan is off'; Tell (!(Hourly-Task)) 'the task left Windows'
Press '^Close$'

$see = 'echo "$(nproc) processors, $(awk "/MemTotal/{print int(\$2/1024)} /SwapTotal/{print int(\$2/1024)}" /proc/meminfo | tr "\n" " ")MB memory and swap"'
"before: $(L $see $distro)"
Press '^Settings'; $null = Wait-Words 'Limits of WSL' 20; Press '^Set limits'; $null = Wait-Words 'Memory in GB' 20
Fill '^Memory in GB' '1'; Fill '^Processors' '1'; Fill '^Swap in GB' '0'; Picture 'the limits'; Press '^Save$'
Tell (Wait-Words 'Saved\.' 30) 'the limits are saved'; Get-Content "$env:USERPROFILE\.wslconfig" | ForEach-Object { "  file: $_" }
Press '^Restart WSL'; $null = Wait-Words 'Restart WSL\?' 15; Press '^Restart WSL$'
Tell (Wait-Words 'WSL runs again' 120) 'WSL runs again'; Picture 'WSL runs again'
$after = (L $see $distro) -join ' '; "after: $after"
Tell ($after -match '^1 processors, (\d+) 0 MB' -and [int]$Matches[1] -lt 1024 -and [int]$Matches[1] -gt 700) 'WSL took the three limits'
"the disk: $((L "cat /$disk/one /$disk/two" $distro) -join ', ')"; Close
