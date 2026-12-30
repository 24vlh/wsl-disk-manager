# Changelog

## 1.0.0-rc.1

The first release candidate. It is not released yet.

**What it is**

- An app for Windows 11 that looks after the extra disks of your Linux in WSL. Each disk is one file that you can keep where you want, move to another drive and take away.
- Every row says whether Linux uses the disk, which program uses it and whether you can take it away now.
- Make, open, find, connect, disconnect, move, copy, enlarge, shrink, check and repair a disk. A repair makes a backup first, and a move keeps the old disk until you delete it.
- Back up one disk or several at the same moment, compare a backup with its disk, look inside, take single files out, put it back or make a second disk from it.
- Prepare all disks for a new WSL and bring them back afterwards.
- A disk returns after a restart of WSL or of the PC only when you turn that on.
- When a drive was unplugged while WSL was on, WSL can't read its disks any more, also after the drive is back. The row says so, and **Restart WSL…** brings all of them back and names the ones whose last changes may be missing.
- When a job is stopped, or the PC turns off in the middle, the row says what is unfinished and offers to go on or to undo it.
- When your Linux lacks Python 3 or the tools for disks, the app offers to install them and goes on with your work.
- One folder without an installation: the program, `App` with everything it needs and `Data` with what it writes. You can move it, also to another drive.
- English and Romanian, light, dark and high contrast, larger text, and everything with the keyboard.

**How it was tested**

The complete test is running. Its results come here before the release.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with `SHA256SUMS.txt`.
- It needs Windows 11 on a PC with an Intel or AMD processor. There is no version for ARM64, because WSL cannot connect disks on ordinary ARM PCs yet.
- The list shows what the last look saw. When a terminal or another program connects a disk meanwhile, a row can still say that you can take it away. Press **F5** before you unplug a drive.
- When the app ends in the very moment after a move has copied everything, **Undo the move** can leave the finished copy on the other drive without saying so. No file is lost, and you can delete the copy yourself.
- Not tried yet: a person who works with a screen reader, a window that moves between two real monitors, and a PC with Windows Fast Startup.
