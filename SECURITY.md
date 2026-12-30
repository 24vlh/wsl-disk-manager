# Security

Report a weakness privately with [Report a vulnerability](https://github.com/24vlh/wsl-disk-manager/security/advisories/new), not in a public issue. Say which version you use, what somebody could do and the steps that show it. Leave out real passwords, keys and personal data.

The newest version gets the correction. WSL Disk Manager looks for no updates by itself, so watch the [releases](https://github.com/24vlh/wsl-disk-manager/releases).

These parts deserve the closest look: the programs that run as root in Linux, the lines that the app writes into `/etc/fstab`, the installation of Python 3 and the disk tools, the permission for a disk file of an administrator, and every work that writes into a disk or deletes one.
