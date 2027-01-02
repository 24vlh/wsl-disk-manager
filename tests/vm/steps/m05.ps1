$turn = 'm05'
"== an automatic backup at its hour, while the program is closed"
Get-Process | Where-Object { $_.Path -like "$base\hour\*" } | Stop-Process -Force; Start-Sleep 1
if (Test-Path "$base\hour") { Remove-Item "$base\hour" -Recurse -Force }
$null = Unpack $zip "$base\hour"; Start-App
if (!(Wait-Words 'No disk in the list' 60)) { "WRONG  no empty list: $said" }
Press '^Create a disk'; Fill '^Name' $disk; Press '^Create and connect'
Tell (Wait-Words "$disk is ready at" 150) "the disk $disk is made"; Press '^Close$|^Done$'
L "echo first > /$disk/one; sync; sha256sum /$disk/one" $distro
Expand "^More for $disk$"; Press '^Backups'; $null = Wait-Words 'Automatic backups' 20; Press '^Turn on'; $null = Wait-Words 'How often' 20
Choose '^Every day'; Picture 'the plan'; Press '^Turn on$'
Tell (Wait-Words 'The first one is made within an hour' 30) 'it says when the first one is made'; Picture 'the plan is on'
Close
$task = Hourly-Task; Tell ($task) "Windows has the task $($task.TaskName)"; "  $($task.Actions.Execute) $($task.Actions.Arguments), next $((Get-ScheduledTaskInfo $task).NextRunTime)"
