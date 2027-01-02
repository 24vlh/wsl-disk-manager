$turn = 'm10'
"== several disks at once, when the app opens, and from a shortcut"
Start-App; $null = Wait-Words "Connected . /$disk\b" 60
foreach ($new in 'red', 'blue') { Press '^New disk$'; Fill '^Name' $new; Press '^Create and connect'; Tell (Wait-Words "$new is ready at" 150) "the disk $new is made"; Press '^Close$|^Done$' }
foreach ($new in 'red', 'blue') { Pick $new '^Linux, folder and restart'; $null = Wait-Words 'Connect it when this app opens' 20; Tick '^Connect it when this app opens'; Press '^Save$' }
All-Off; Tell ((There) -eq '') "all three are disconnected in Linux too: '$(There)'"
$all | ForEach-Object { Tick "^$_$" }; Picture 'three are ticked'; Press '^Connect$'
Tell (Wait-Words '3 disks are connected\.' 120) 'one press connects three'; Tell ((There) -eq "$disk red blue") "Linux has them: $(There)"; Picture 'three are connected'
All-Off; Close
