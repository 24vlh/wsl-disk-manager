$turn = 17
"== a Linux without Python, in a turn of its own: LINUX=FedoraLinux-45 STEPS=w17"
# Fedora's package manager works without Python, so there it is really removed too, and the app has to install it. A disk of an earlier part is not needed.
L 'if command -v dnf5 >/dev/null; then dnf5 remove -y -q python3-libs >/dev/null 2>&1; else echo "this Linux belongs to w15"; fi; command -v python3 || echo gone'
Try-Wsl --terminate $distro
Part 15
App-Log
