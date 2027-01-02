# WSL Disk Manager

WSL Disk Manager looks after the extra disks of your Linux on Windows. It makes a disk, puts it into a folder in Linux, tells you when you can take it away, and moves its files to another disk or drive.

A disk is one file on Windows, such as `projects.vhdx`. Linux sees it as a folder, such as `/projects`.

**This version is 1.0.0-rc.2, a release candidate.** Everything that 1.0.0 is meant to do is in it. The [changelog](CHANGELOG.md) says how it was tested and what nobody has tried yet. It works on real disks, so keep a backup of files that you cannot replace.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/pictures/disks-dark.png">
  <img src=".github/pictures/disks-light.png" alt="The list of disks. Each row says where Linux uses the disk and whether you can take it away.">
</picture>

## Open the app

You need Windows 11 on a PC with an Intel or AMD processor, and a WSL that answers `wsl --version` with a number. Your Linux has to run as WSL 2 and needs Python 3.9 or later. When Python or the tools for disks are missing there, the app offers to install them, and it asks first. If WSL is missing or too old, the app shows the command that installs it.

1. Download `WSL-Disk-Manager-1.0.0-rc.2.build.1-win-x64.zip` and `SHA256SUMS.txt` from [GitHub Releases](https://github.com/24vlh/wsl-disk-manager/releases).
2. In PowerShell, run `Get-FileHash .\WSL-Disk-Manager-1.0.0-rc.2.build.1-win-x64.zip` and compare the result with the line in `SHA256SUMS.txt`.
3. Extract the ZIP where you want to keep the app. It holds one folder, `wsl-disk-manager`. Open **WSL Disk Manager.exe** in it.

Nothing is installed, and .NET is included. The program is not signed, so Windows may ask once whether to open it.

The app needs no administrator rights. If a disk file belongs to an administrator, Windows asks you once to allow your account to use that one file.

## What you can do

| To do this | Choose |
| --- | --- |
| Make a disk, and use it in Linux now or later | **New disk** |
| Use disk files that you know | **Open files…**, or drop them on the window |
| Look for disks and backups in a folder, on a drive or on the whole PC | **Find disks…** in the menu beside **Open files…** |
| Choose the Linux and the folder of a disk, and whether it returns after a restart | **Linux, folder and restart…** in the menu of the disk |
| Take a disk away, for example to unplug its drive | **Disconnect** in its row |
| Use disks again after their drive was unplugged while WSL was on | **Restart WSL…** in the row |
| Move the files to a new disk, another disk or another drive | **Move everything…** in the menu of the disk |
| Copy files or folders to another disk | **Copy files to another disk…** in the menu of the disk |
| Make a second, independent disk with the same files | **Make an independent copy…** in the details of the disk, or **Make a second disk from it…** in a backup |
| Look into a disk or a backup, and take files out to Windows | **Look inside…** |
| Make a disk larger, or give unused room back to Windows | **Change the size…** in the menu |
| Back up a disk, compare it with a backup, put a backup back | **Backups…** in the menu |
| Back up several disks at the same moment | **Back up several disks…** in the menu of the page |
| Use a backup or a plain disk file whose description is gone | **Restore a backup…** |
| Get all disks ready before WSL is set up again, and bring them back | **Prepare for a new WSL…** in the menu of the page |
| Back up a disk and take it out of Linux and the list | **Back up and remove…** in the menu |
| Check a disk without changing it | **Check…** in the menu |
| See what came back after a restart, or pause it for all disks | **After a restart…** in the menu of the page |
| Keep a disk that a script or another program connected | **Disks in Linux…** in the menu of the page, and on the empty list when there is one |
| Repair a disk, with a backup made first | **Repair…** in its row or in the menu |
| Remove old folder names from Linux | **Settings**, then **Show the names** |

Every row says whether Linux uses the disk, and whether you can take it away now. When a program still uses it, the row names that program.

The app never searches your PC by itself and never takes another Linux than the one you chose. With five disks or more the list has a search field, filters and ticks for several at once.

Press **F1** for help and **F5** to look again. The menu of the page has **Look again** too. The app speaks English and Romanian.

## What you can rely on

- **A disk stays connected** when you close the app and when WSL goes idle. Each disk says whether it also returns after a restart of WSL. A new one does so only when you turn it on.
- **Disconnect means free.** The disk leaves Linux, its folder name is free again, and Windows can move the file. The app checks each of these before it says so.
- **Nothing is replaced unseen.** Moving and backing up compare every file. The old disk stays complete until you delete it, and until then you can go back to it.
- **A backup stays as it is.** The app only reads it, also when you look inside or take files out.
- **Stopping is safe.** If you stop a job, or the PC turns off, the row of the disk says what is unfinished and offers to go on or to undo it.
- **No program is ended without a second yes.**

## Where it keeps things

The app is one folder that you can carry along:

| In `wsl-disk-manager` | What it is |
| --- | --- |
| `WSL Disk Manager.exe` | The program |
| `App` | Everything the program needs, with .NET and the licences |
| `Data` | What the app writes: the list of your disks, the list of your backups, your settings and a log |

To move the app, close it and move the folder, also to another drive. Without the files in `Data` the app starts with an empty list, and **Open files…** or **Find disks…** brings your disks back.

Outside this folder it writes only what WSL has to find there, and what you ask for:

- A disk of 4 MB for each Linux in `%LOCALAPPDATA%\WslDataDisks`. It appears when you disconnect a disk that returns after a restart, and it keeps that disk away until WSL really starts again. WSL holds the file, so in `Data` it would stop you from moving the app. It contains nothing of yours. After a restart of WSL or of Windows you can delete it, and the app makes it again when it needs it.
- Two lines in `.wslconfig` in your user folder, which are settings of WSL, when you turn on **Keep Linux awake**. The file from before stays beside it.
- Your disks, backups and files, where you choose.

In Linux it keeps a small program in `/usr/local/lib`, so that disks return when Linux starts, and marks its own lines in `/etc/fstab`. **Disconnect** removes the line of that disk.

The app connects to nothing on the internet by itself. In **Settings** you can let it ask GitHub for a new version, once or whenever it opens. Nothing is downloaded, and GitHub hears nothing about your PC but its internet address. When you press **Install Python 3** or **Install the disk tools**, your Linux fetches them from its own package source.

For a newer version, close the app, delete `App` and extract the new ZIP to the same place, so that its files replace the old ones. `Data` stays as it is. From a preview that has its DLL files beside the program, copy the folder `Data` into the new `wsl-disk-manager` before you open the app.

## Build

Use the .NET SDK that `global.json` names, on Windows, with Python 3.

```sh
python scripts/packages.py artifacts/feed
python scripts/build.py artifacts/feed
```

The first command fetches the packages of [JSY Desktop](https://github.com/24vlh/jsy-desktop) and checks them. The second one builds the program and puts the ZIP and its digest in `artifacts/release`.

| Folder | What is in it |
| --- | --- |
| `app` | The window, its words and its help |
| `engine/Core` | What the app does with a disk, without Windows and without a window |
| `engine/Platform` | Disk files, WSL and permission on Windows |
| `linux` | The two programs that run in Linux, with their tests |
| `tests` | The tests of the engine and of the window, see [TESTING.md](TESTING.md) |
| `docs` | How the [engine](docs/Engine.md), the [programs in Linux](docs/Linux.md) and the [window](docs/Design.md) work, and [what can go wrong](docs/Cases.md) |

## Questions, problems and the licence

Something does not work, or you miss something? [Open an issue](https://github.com/24vlh/wsl-disk-manager/issues) with the version and the steps. A picture helps, but look first whether it shows private names. Report a weakness in the security privately, as [SECURITY.md](SECURITY.md) says.

WSL Disk Manager has the [MIT License](LICENSE). The licences of its parts are in the folder [licences](licences), and in **Help** under **Version and licences**.
