# A script gets five minutes in the VM, and the download alone can need more. So this can run again until Linux is there, and each time it goes on where it stopped.
if (!(Is-There)) {
    & wsl.exe --version
    if ($distro -like 'CentOS*') {
        $file = "$base\centos.wsl"; $whole = '20a6f7dbc578a6df1efcf908c0264a11ae9b94c02d9c7eb6e3ce6c6ae2a81200'
        $from = 'https://mirror.stream.centos.org/SIGs/10-stream/altimages/images/wsl/x86_64/CentOS-Stream-Image-WSL-Base.x86_64-10-202608080808.wsl'
        if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $whole) {
            $said = (& curl.exe -fsSL --connect-timeout 15 --max-time 180 -C - -o $file $from 2>&1 | Out-String).Trim()
            "load -> $LASTEXITCODE  size $((Get-Item $file -ErrorAction SilentlyContinue).Length)  $(($said -split "`r?`n")[0])"
        }
        if ((Get-FileHash $file).Hash -ne $whole) { 'not complete yet'; return }
        Try-Wsl --import $distro "$base\linux" $file --version 2
    } else { "install: $((Run-Limited 'wsl.exe' "--install $distro --no-launch --web-download" 200) -join ' ') -> $code" }
    if (!(Is-There)) { return }
}
# The app needs python3 there, and not every Linux brings it.
L '. /etc/os-release; echo "$PRETTY_NAME, $(uname -r), python3: $(command -v python3 || echo none)"'
$ready = L 'has() { command -v python3 >/dev/null && command -v mkfs.ext4 >/dev/null && command -v setfacl >/dev/null; }; has || if command -v dnf >/dev/null; then dnf install -y -q python3 e2fsprogs acl; else export DEBIAN_FRONTEND=noninteractive; apt-get update -qq; apt-get install -y -qq python3 e2fsprogs acl; fi 2>&1 | tail -5; has && echo ready' $distro 200
$ready
if ($ready -contains 'ready') { "linux is there: $distro" }
