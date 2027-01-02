# Changelog

## 1.0.0

The first stable version. It works on real disks, so keep a backup of files that you cannot replace.

**What is new since 1.0.0-rc.1**

- **Chosen disks connect when the app opens.** A switch in the form of each disk. It waits while everything is paused.
- **A shortcut on the desktop** connects a disk, a group or several ticked disks. For scripts there is a command without a window.
- **Connect several disks at once.** Tick them, and press **Connect** in the bar below the list.
- **Look again** has a button above the list. F5 and the line in the menu stay.
- **Groups.** Disks that belong together have a name, and one press connects or disconnects all of them.
- **The folder and a terminal** of a connected disk open with one press in its row.
- **A disk whose drive was unplugged** connects again without a restart of WSL. Your other disks and programs go on.
- **Access to files of another account.** Your account can open and change them, their owner stays, and you can take the access back.
- **Automatic backups,** every day, every week or every 30 days. Backups that you make yourself are never deleted.
- **Limits of WSL:** memory, processors, swap and network in the settings. Lines that you wrote into the file yourself stay.
- **WSL or a first Linux is missing?** The app installs it with one button, in a window of WSL.
- **A new version** can be looked for when the app opens. This is off until you turn it on, and nothing is downloaded.
- The empty first page says what a separate disk is good for.

**What is corrected**

- A row could go on saying that a disk can be taken away after a terminal had connected it again. Now the app looks again when you come back to its window, and every 30 seconds while the window can be seen. Until the answer is there, no row says "yes". When no answer comes, the app says so.
- The app said that no other disk on a drive was connected, although one of them gave no answer. Now it names that disk and advises to leave the drive plugged in.
- **Undo the move** left a finished copy on the other disk without a word. The copy still stays, and now a notice says where.
- With three or more missing disks the first line named only two. Now it counts the rest, and it names every drive that is away.
- After **Go on** the panel said that the work is finished while the list still said that it stopped halfway.
- The help names the exact build of JSY Desktop.

**How it was tested**

Everything on real disks ran with the last candidate, 1.0.0-rc.2, which was not published. This version is built from the same source. Only the version number, this text, the README and one of the tests differ.

- **Which Windows:** Windows 11 with build 26300.9457.
- **The engine, without real disks:** all 357 tests passed in Linux. 334 of them also passed in Windows, on a computer of GitHub with Windows Server. The others run only in Linux.
- **The tests themselves:** 236 rules of the engine were broken on purpose, one after the other. A test noticed each one.
- **The window:** all 180 tests passed in Windows 11, with invented disks, and once more in a second run. Every screen was drawn in both languages, light, dark and high contrast, wide and narrow. No screen had a mistake on the way with the Tab key. At every width that the window can have, no name or text in view was broken.
- **Several disks at once,** with the program as it ships, in Windows 11 with Ubuntu and real disks: one press connected three. At its opening the app connected only the two that were chosen. A shortcut on the desktop connected its disk, and the command without a window only the disk that it named.
- **Automatic backups and limits,** with the same program: Windows started the backup at the full hour while the app was closed, and again the next day. The disk was connected again afterwards. WSL took the three limits for memory, processors and swap. The network was not tried.
- **Main tasks on real disks,** in Windows 11 with Debian: connect, disconnect, create, back up, restore, repair, change the size, and move. A move that was stopped was undone, also after the app had ended in the middle.
- **A drive that goes away:** a drive with a connected disk was taken away and came back, once while WSL went on and once with a restart of WSL. Its disk could be connected again both times.
- **A terminal beside the app:** it connected a disk while the app was open, and the row stopped saying that the disk can be taken away.
- **Installing:** WSL and a first Linux were installed from the app in Windows 11.
- **One folder:** the program starts with an ordinary account, moves to another drive, and takes over the data of an earlier version.
- **The package** was built twice, with the same file both times.
- **Not repeated since 1.0.0-rc.1:** ending the app at every point of every job, cutting the power, and the work with Fedora and CentOS Stream.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with `SHA256SUMS.txt`.
- It needs Windows 11 on a PC with an Intel or AMD processor. There is no version for ARM64, because WSL cannot connect disks on ordinary ARM PCs yet.
- The list looks again by itself every 30 seconds while its window can be seen. Press **F5** before you unplug a drive.
- An automatic backup is made only while Windows runs and you are signed in. One that was missed is made at the next full hour.
- Limits for WSL count after WSL has restarted. The app offers that, and it ends everything that runs in Linux.
- To install WSL, Windows asks for the rights of an administrator and wants one restart.
- The app is built with JSY Desktop 1.0.0-rc.5, which is a release candidate itself.
- Not tried yet: a person who works with a screen reader, a person who answers the question of Windows for administrator rights, a window that was closed on a second display which is gone at the next start, a PC with Windows Fast Startup, and older builds of Windows 11.

## 1.0.0-rc.1

The first release candidate. It works on real disks, so keep a backup of files that you cannot replace.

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

- **Which Windows:** Windows 11 with build 26300.9457, and with 26300.10251 after its December update. Most operations on real disks and all jobs that were ended in the middle ran on the newer one.
- **The engine, without real disks:** all 343 tests passed in Linux. 320 of them also passed in Windows, on a computer of GitHub with Windows Server. The other 23 run only in Linux, and they passed there. 19 of them start the programs for Linux, and four stop one job in the middle of another at every point.
- **The tests themselves:** 236 rules of the engine were broken on purpose, one after the other. A test noticed each one.
- **The window:** 237 screens in light, dark and high contrast, narrow and in both languages. The package with the window tests drew them in Windows 11, with invented disks. It is built from the same source as this program. 160 of 161 tests of the window passed there. The other one found the warning whose lower edge is cut off, see below. At every width and on the way with the Tab key no screen had a mistake.
- **Every operation on real disks,** in Windows 11 with WSL and Debian: 42 cases with 536 checks, no fault. In these the app and WSL were ended at many points in the middle of a job, and once the power was cut. Afterwards the app knew each open job and finished or undid it, and the files were whole.
- **Real disks through the window:** in Debian and in CentOS Stream 10, a person's way through the app from the first disk to a new WSL, with the app ended twice in the middle of a job and with restarts of Windows. After each job the test asked Linux and Windows whether the result was true. All steps passed in both. Two of them had no result at first in CentOS, because one ran out of its time while two test machines shared one drive. Both passed when they were repeated.
- **The app ends in the middle:** in 21 cases with 428 checks the program was ended at every point of a job, such as a backup, a move or a new size. The next start finished or undid each one, and the files were whole.
- **The program that works inside Linux:** it was killed 38 times, once after each change that it makes, and the power was cut twice. Each time the folder was free or the program said why it was not.
- **A drive that goes away:** in Windows 11 a drive with connected disks was taken away while a program wrote to them, and came back while Linux stayed on. The app named the disks that Linux had lost, restarted WSL and connected them again, also when the drive came back only after the restart. A real copy of a disk with the same ID was refused while the other one was connected. Two disks held 599,000 and 601,500 lines afterwards, none of them wrong, and the check of Linux found no fault on any of the three disks.
- **Linux without Python 3 or the disk tools:** the app installed them in a new Fedora in WSL. The same steps passed with the real package managers of Debian 13, Ubuntu 24.04, Fedora 43 and CentOS Stream 10.
- **One folder:** with an ordinary account it starts, moves to another drive, takes a newer version beside the same `Data`, and says so when it cannot write there.
- **Speed:** the first start after unpacking took 4 to 13 seconds, because Windows first reads and scans the files. Later starts took between 0.3 and 2.2 seconds. The app used 115 to 140 MB of memory.
- **The package** was built twice, with the same file both times.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with `SHA256SUMS.txt`.
- It needs Windows 11 on a PC with an Intel or AMD processor. There is no version for ARM64, because WSL cannot connect disks on ordinary ARM PCs yet.
- The list shows what the last look saw. When a terminal or another program connects a disk meanwhile, a row can still say that you can take it away. A disk whose drive you unplugged is shown as connected until the next look. Press **F5** before you unplug a drive.
- The details of a disk can say that no other disk on its drive is connected, although the app cannot tell. The row of the other disk says that nobody can tell. Read the rows before you unplug a drive with several disks.
- When three or more disks of one unplugged drive are missing, the first line names only two of them. The rows are right.
- When a backup of several disks is not complete and the window is as low as it can be, the lower edge of the second warning is cut off. You can read its text.
- When the app ends in the very moment after a move has copied everything, **Undo the move** can leave the finished copy on the other drive without saying so. No file is lost, and you can delete the copy yourself.
- **Version and licences** in the help says JSY Desktop 1.0.0. The app is built with 1.0.0-rc.2 of it.
- Not tried yet: a person who works with a screen reader, a window that moves between two real monitors, and a PC with Windows Fast Startup.
