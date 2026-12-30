"== every check of the scripts, as the administrator of a Linux that is new"
$here = (L "wslpath '$(Split-Path $lab)'") | Select-Object -Last 1
L "rm -rf /root/checks && mkdir /root/checks && cp '$here'/linux/*.py /root/checks/ && python3 --version && sha256sum /root/checks/*.py"
foreach ($check in 'wsl-disk-checks.py', 'wsl-disk-crash.py', 'disk-tasks-checks.py') {
    "-- $check"; L "cd /root/checks && python3 -B $check 2>&1 | tail -25; cd /mnt && ls wsl" -Seconds 200; "exit $code"
}
L 'rm -r /root/checks'
