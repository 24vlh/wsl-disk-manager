# The engine of WSL Disk Manager 1.0.0

It does everything that works without a window. It knows no window, no JSY library and no sentence for a person: it answers with codes and facts, and the app has the words. Source: `engine/`, its tests in `tests/`.

## Parts

| Project | Holds | Must not know |
| --- | --- | --- |
| `Core` (net10.0) | Facts, states, rules, operations, record of work. Its ports: `IDiskFiles`, `IWsl` with `ILinux`, and `IDiskReader` | Windows, WSL, processes |
| `Platform` (net10.0-windows) | The ports for real: disk files, room on drives, permission, `wsl.exe`, the helper in Linux, and a reader of ext4 that needs no Linux | The app |
| `tests/Engine` | Core against a model of a PC that can lose its power at every single step. Platform where it runs without Windows | |
| `tests/Lab` | Small program for the test VM: the same operations on real disposable disks | |

## Rules

1. The real state decides, never the record. Every operation looks first, so it can run again from the start after any stop.
2. `jobs.json` gets the next step before it is done, flushed to the drive. It is empty when nothing is unfinished.
3. The IDs of a new disk and its filesystem are chosen and written down before the file exists. So the engine knows its own unfinished file and never touches another one.
4. Right before each change the file is read again: same path, file ID, disk ID, size. No links, no other hard link.
5. A disk has one operation at a time. Others go on. The lock is an open file in Data for each disk, so it also counts when the app runs twice, and Windows frees it 1 to 20 milliseconds after the program ended, however it ended. The empty file stays. An operation takes the lock first and looks at the disk only then. Open work is answered before anything else is done with the disk. Only the short changes of a connection take the lock that the disk scripts use too.
6. Nothing is replaced. A copy gets its final name only after every byte was compared. The old file goes only after a yes, and only if it has not changed since.
7. A time limit is `unknown`, never success and never failure.
8. Administrator rights are asked for one thing: full control of one disk file for this account, and only after WSL refused the file. Measured on 25 December: WSL takes every file that belongs to the account, also one that it may only read, and refuses the files of an administrator. The signed `icacls.exe` of Windows does it, so there is no program of ours with these rights. Enlarging and compacting need nothing more.
9. Nothing works on the thread that started it. A window keeps moving while a drive wakes up or Windows shows its question. Progress comes from other threads, and the app brings it to its window.

## Flows

**Create.** Needs: name, folder and size on Windows, distribution, folder in Linux, Auto-mount.

| Step | Can go wrong | Way out |
| --- | --- | --- |
| check | name, folder, room, already there | code at the field, nothing changed |
| linux | does not start, tools missing | nothing changed |
| file | no right, drive full | nothing changed, or `unfinished` |
| attach | refused, no permission | one question of Windows, then again. Otherwise `unfinished` |
| format, connect | Linux refuses | `unfinished`: Continue, or Undo removes only this file |
| save | list not writable | `unfinished` |

**Connect.** Needs: disk, distribution, folder, Auto-mount on, off or as it is. Steps: check, linux, attach, guard, connect, save. A refused connection gives the file back. Wrong folder: `occupied` or `folder` with its files. Same disk twice: `twin`. File still set up elsewhere: `elsewhere`.

**Disconnect.** Needs: disk, and whether it should stay away for good. Steps: flush, linux, detach, prove, save. The engine asks Linux where the disk really is, also when a script connected it. Programs in use: `busy` with who they are, nothing changed. Linux released it, Windows has it not: `held`. Lost writes: `lost`, kept in the result also when a later step fails. Facts back: folder, state of each folder name, whether it returns by itself.

**Choose.** Needs: disk, distribution, folder, return after a restart. `Choose` saves what Connect uses from now on and connects nothing. For a connected disk it counts from the next time: the choice waits in `once.json` until the disk is disconnected. `Connect` with `isOnce` does the reverse. The disk goes to another Linux or folder for one time, and the saved choice waits there. Linux may bring a disk back only where the person wants it, so it learns the wish only for the saved place.

**Keep.** Needs: a disk that something else connected, its file, folder. The file must have the ID that Linux showed: `changed` otherwise. The list gets the disk only together with its connection.

**A Linux that is gone.** `HomeOf` says where a disk belongs. When WSL lists other distributions but not this one and the file is free, the state is `LinuxGone` and Connect answers `no-choice`. When WSL does not answer, nothing is called gone. `linux-names.json` keeps the names, because WSL forgets them.

**A file that WSL still holds.** Disconnect ended in Linux, but Windows cannot open the file: `held`. The record stays open. The window repeats `Continue` with longer pauses while its panel is open. `Why` looks who has the disk, in every Linux that runs and in Windows. It starts nothing and changes nothing. `Restart` ends WSL after a yes. It frees such a disk and does not connect it again. All others come back to where they were.

**A drive that was away.** While WSL runs, it keeps the disks of a drive that is pulled out. After the drive is back, Windows calls their files free, but Linux still shows the disks and can read nothing on them. `Reach` asks Linux for data from the disk itself. With data it is a copy with the same ID: `twin`, and nothing is touched. When every read fails as on a drive that is gone, the state is `CutOff`. WSL lets go of such a disk only when it ends. Asked before, it takes the folder away and keeps the rest, so every work would stop halfway. Connect, Disconnect and all work that begins with one of them therefore look first and refuse with `cut-off` before anything changes, also without a clear answer. `Restart` is the way out. It has the living disks written one by one, asks nothing of the dead ones and brings all of them back. `Unconfirmed` names every disk whose last changes may be missing. The step `unsure` comes before WSL ends, so the window never says that everything was written when it was not. When the drive is still away, its disk is answered at once with `drive-missing`.

**After a restart.** `PauseAll` takes the wish out of every Linux and keeps it in `returns.json`, so nothing comes back until `GoOn`. What is connected stays. A Linux that does not answer is named and can be asked again. `BringBack` connects now what should have come back, and answers for each disk. `SetKeepsRunning` writes `vmIdleTimeout` and `instanceIdleTimeout` into `.wslconfig` and changes no other line.

**Search.** Needs: places, or none for the whole PC. It reads only and follows no link. After a stop, `Findings.Left` has the places that are still to do, and the next search begins there. `Inspect` looks into single files and asks neither WSL nor Linux. `Compare` says whether two of them are the same disk and which one was written later. Whether every byte is equal it does not say.

**Move.** Needs: disk, new folder on Windows. Steps: check, disconnect, copy, compare, name, save, connect, then the question about the old file.

| Stopped at | True then | Way out |
| --- | --- | --- |
| copy, compare | The old file is used and complete | Continue at that byte, or Undo removes the part |
| name, save | Both files are complete and equal | Finished by itself at the next start |
| connect | The new file is in the list | Continue |
| question | Both files are there | Keep, or delete the old one after a look at both |

A disconnected disk can still have Auto-mount. Then its Linux learns the new place before the copy begins, and Undo sets it back. Otherwise the next real start of WSL would bring back the old file, and somebody would go on writing to it.

Auto-mount is off in Linux while the move of a connected disk is open. Otherwise a restart of WSL would bring the old file back and somebody would write to it. It is on again when the new file is connected. If somebody used the old file while the move was stopped, the copy starts again.

**Check.** Needs: a disk. It reads the whole filesystem and writes nothing. Errors are an answer and no refusal, with numbers of files, folders and room. A connected disk is disconnected for it and comes back, and then the default account tries to read and to write on it. A disk with errors does not go back to Linux by itself. For a disk whose Linux sleeps the check starts that Linux, so the disk is connected again at the end when it has the wish.

**Repair.** It can be started for every disk, also for one that seems healthy. The order protects the only copy:

1. **A copy first.** `Repair` gets a folder and makes a compared backup there, as a disk file or in one file. Without a folder there must be a verified backup of the disk exactly as it is now (`IsCovered`), or the person has said yes to going on without one (`accepted`). Otherwise the answer is `needs-backup` and nothing changes.
2. **Until the first change it can be stopped.** Then the disk goes back to where it was, and a finished backup stays.
3. **From then on Linux has to finish.** Progress comes with `CanStop` false, and the window says so before. When the app ends, the program that writes finishes in Linux and keeps its lock until then. The next repair waits for it.
4. **Afterwards it checks again.** Continue also checks the disk again, so the result comes from the disk and not from a note.

**Enlarge and compact.** Needs: disk, for enlarge the new size. With room on the drive the work is done in a copy beside the original. Without it the file itself is changed, and that needs a backup or a yes. The caller can choose either way. A disk with errors is refused until it is repaired, because nobody knows what a change of size does to it.

It can be stopped until the first change to the disk itself. A copy can be stopped at any time, because it is only a copy.

| Step | Can go wrong | Way out |
| --- | --- | --- |
| check | size, room, no backup | code, nothing changed |
| disconnect, health | in use, errors on the disk | nothing changed. A disk with errors stays disconnected, as after a check |
| copy, compare | stopped | Continue at that byte, or Undo |
| change | Windows or Linux refuses | the disk comes back by itself as it was |
| change in the file itself | power cut while Linux writes | Continue or Undo corrects what the cut left. Only damage that needs a decision leaves the disk disconnected |
| switch, save, connect | stopped | Continue |
| question | the old file is `NAME.before-DATE.vhdx` | keep, or delete after a look at both |

Compact lets Linux mark the unused room first. Without that Windows gives nothing back. A disk that is larger than its filesystem can be finished with the same size.

**A way out, whatever happened.** Between a stop and the answer something can change outside: the file is deleted or moved, a drive is unplugged, a Linux is removed or does not start, a script uses the disk. Continue and Undo try first. When Continue has failed, `Settle` is offered. It needs no Linux. It gives the original its name back, deletes only a copy that is not needed any more, corrects the list and closes the work. The last file with the data always stays, and `Left` names it when it still has its working name. If somebody used the original after a move had stopped, the copy is outdated and is made again.

**Back up.** Needs: disk, folder, and whether it is for another PC. The usual backup is a plain, exact copy, `NAME-DATE.vhdx`, with a description beside it, `NAME-DATE.vhdx.json`: IDs, sizes, SHA-256, title, folder in Linux, and the date of the disk file at that moment. It names no place on Windows. It opens without unpacking, and while the description is there, the engine never connects or changes the file.

A portable backup is one ZIP file with both in it, `disk.vhdx` and `disk.json`. It holds the disk without compression, so everything below works on it where it lies and nothing is unpacked. It is read back from its drive before it gets its name. After a stop it begins again, because a ZIP cannot go on in the middle.

`Next` says what follows a good backup: the disk goes back to where it was, Linux repairs it, it leaves Linux for good, or it leaves Linux and the list. Without a good backup the disk always goes back, and none of these happens.

| Step | Can go wrong | Way out |
| --- | --- | --- |
| check | room, folder | code, nothing changed |
| disconnect | in use | nothing changed |
| copy, compare | stopped | Continue at that byte, or Undo |
| name, save | stopped | Continue writes only what is missing |
| connect | Linux refuses | the backup is complete, Continue connects |

The disk stays disconnected while it is copied and compared, about two minutes for 7 GB. It could be connected again after the copy, and then only the backup would be read back. That is faster and less strict, so it is not done.

`Backups` compares each time: the file is there, it is the one that was verified, and the disk is still as it was then. Such a backup is enough for a repair or a change in the file itself. `Verify` reads the whole file from its drive. `FindBackups` finds them by their descriptions, without any list. `Compare` compares a disk with a backup now, first byte by byte. When they differ, the reader goes through both and names what is new, gone or changed.

**Several disks at one moment.** `BackUpSet` lets all disks leave Linux first, because only then their files fit together. Then one after the other is copied, compared and goes back. When one cannot leave, nothing is backed up. A copy that fails leaves the others as they are, and `BackUpMissing` tries it again. That one is marked as later. Every backup carries the whole set in its description, so `Sets` knows it again without a list.

**Put back.** Needs: backup, place. It copies and compares, checks the sum of the day when the backup was made and only then gives the final name. The disk keeps its row, title and folder.

| The disk today | What happens |
| --- | --- |
| Its file is gone | It is made again and stays disconnected. Its Linux learns another place |
| Its file is at this place | It stays connected until the copy is compared. Then the file of today steps aside under another name and is never changed. The disk is connected again as before, and the question about the old file stays open |
| It is at another place | Refused, because Linux cannot tell two disks with the same IDs apart. `Clone` makes a second disk of the backup |

**A file without a description.** `Clone` takes any disk file, also one that is in no list, and makes a disk with its own IDs of it. The file stays as it is. Nobody can say whether it was ever compared with the disk, and the window says that.

**ZIP backups of 4.0.0 and 4.1.0.** They hold the whole disk without compression, so the engine reads it where it lies and unpacks nothing. `FindBackups`, `Verify`, `PutBack`, `Clone`, `LookInside`, `TakeOut` and `CopyFiles` take them like any other backup. A new portable backup has format 2 and is read in the same way.

**Clone.** Needs: a disk or a backup, place, name. The result is a second disk with the same files that can be connected beside the first. Steps: check, disconnect, copy, compare, new disk ID, new filesystem ID, name, save, connect the first one again.

| Stopped at | True then | Way out |
| --- | --- | --- |
| copy, compare | The original is as it was | Continue at that byte, or Undo |
| new IDs | Only the copy changes | Continue, or Undo deletes the copy |
| Linux refuses the new ID, for example after errors on the disk | | Undone by itself |
| name, save, connect | The clone is complete | Continue |

The first disk stays disconnected until the copy has both new IDs, because Linux could mix the two up.

**Copy files.** Needs: a source, a disk of the list as destination, and a `CopyChoice`: which files and folders, which folder, and what happens with names that are there already. The source is only read. It can be a disk, a backup or a plain disk file. A backup is never given to WSL: the app reads it and sends the files to Linux. Disks may be connected and in use. One that is not is given to WSL for this work alone and goes back afterwards. That is written down first, in `Lent`.

Linux copies into a hidden folder on the destination, compares every file until a whole round finds no difference, and only then moves them to their place. Owner, rights, times and links stay.

**Names that both have.** A file with the same content is not copied again. For the others `Clash` says what happens, for all or for each name: `Ask` gives the names back and copies nothing, `Both` keeps both and puts the date into the name of the new one, `Replace` gives the name to the new one and keeps the other in a folder of its own on that disk, `Skip` leaves the one that is there. Nothing is ever deleted.

| Stopped at | True then | Way out |
| --- | --- | --- |
| before the first file | Nothing was begun | code, nothing stays open |
| copy, compare | The part is hidden | Continue goes on there, Undo removes it |
| moving to their place | What has its place stays | Continue |
| right after the end | Linux keeps a note with the number of the work, so Continue gets the same answer and no conflict with our own files | Finished by itself |

**Move everything to another disk.** `MoveAll` needs: source, destination, and for a disk with files a new folder on it. It is one piece of work with one record, because two records for the same two disks could disagree after a stop.

1. **Look.** An empty destination is really empty, also of files that the default account may not see, and no program uses it. A refusal here changes nothing.
2. **The source leaves Linux for good.** Its wish to come back by itself goes into the record and out of Linux. Otherwise a restart of WSL in the middle would bring it back, and somebody would write to it.
3. **The destination gives up its own folder**, when it takes the place of the source.
4. **Every file is copied and compared**, as `CopyFiles` does it.
5. **The destination is connected.** An empty one gets the folder, the name and the wish of the source. One with files stays at its own folder.
6. **The question about the old disk.** Until then its file stays, under the name that the app gives. It is deleted only when it is exactly as after the copy.

| Stopped at | True then | Way out |
| --- | --- | --- |
| 1 | Nothing has changed | None needed |
| 2 to 4 | The source is whole and not in Linux | Continue goes on in the copy. Undo removes the hidden part and puts both disks back, also the wish |
| 5 | Everything is copied and compared | Continue |
| 6 | Both are complete | Keep or delete the old one |

A refusal when the copy begins, such as no room on the drive, puts everything back by itself. After Stop by the person the copied part stays, because they may want to go on. A move to another drive stays `Move`: the same file is faster and keeps its backups.

**A look before the change.** With `look` the work stops after step 4 with a question. The old disk goes back to its place and is used as before, and the copy can be looked into. `Since` counts what was written meanwhile. `Switch` lets the old disk leave, copies what changed, compares once more and then goes on with step 5. It is refused when somebody wrote to the copy, because that would be lost. `EndLook` ends the work and keeps or deletes the new disk. It deletes only one that was made for this move.

**Going back.** While the old disk or the old file is still there, `GoBack` turns the work round. The old one gets its place again, the newer one steps aside, complete, and is now the one that the question is about. What was written to the newer one is only there. So the window asks `Since` first and says it.

**Who holds a disk.** `Holders` names every program of every running Linux with its folder, its start and whether it is a terminal. `Look` has them for each connected disk. `EndHolders` asks programs to end and answers after ten seconds at most with those that still run. A shell with a terminal gets the signal of a closed window, because it does not listen to the usual one. A program is named by its number and its start together, and the signal goes to exactly that one. By force only after a second yes. A Windows program can only be closed in Windows.

**Look inside and take files out.** Needs: a disk, a backup or any disk file. `LookInside` lists one folder, `CountInside` says how many files are meant and how large they are, and `TakeOut` copies them into a new folder on Windows. Its folder gets its name only when everything in it is complete and compared.

A disk that Linux uses is read there. Everything else the app reads itself with `IDiskReader`, because WSL writes into every file that it gets. So a look into a backup changes nothing, not even its date. Both ways read with the rights of root and see every file. When Windows or Linux was stopped before its last writes, the answer says that something can be missing (`IsBehind`).

What Windows cannot hold is named with its reason: a link, a pipe or a device, a file that the disk does not give back, a file that was deleted meanwhile. A name that Windows does not allow gets the nearest one that it does, and the answer has both.

**A new WSL.** `PrepareRebuild` lets every chosen disk leave Linux for good and writes a list on Windows: which file, which Linux by its name, which folder, and whether it came back by itself. When one disk is in use, it stops there, and the same call goes on. Afterwards the disks wait (`Waiting`). On the new Windows `OpenList` reads the list and brings its rows in. The window connects them again, one by one, with the Linux that has the same name or the one that the person chooses.

**Errors on a disk.** ext4 goes on writing after it found an error, unless the disk says otherwise. `Guard` writes that into the disk itself before each connection, so it holds wherever and by whom it is mounted, also after idle. Linux keeps a mark of every error. A check that only reads does not mention it and says that all is well, so the engine reads the mark itself, in Linux on a connected disk and in Windows on a free one. The state is *Has errors* until a repair. Enlarge, compact and clone are refused until then. Connecting is allowed, because the files can still be read and copied.

**Allow.** For a file that this account may not even read, for example one from before a reinstall of Windows. Windows asks the person, only this file changes, and what it is can be seen only afterwards.

**Search this PC.** Needs: nothing. `Search` walks through all drives of this PC, follows no link, leaves out the folder of Windows and only reads. It puts together what belongs to one disk by the disk ID and the filesystem ID: disk files, backups, old files of a changed size and rests. One file is the best with a reason: it is used now, the only one, the last one that was written, or the one in the list. Exact copies of the same date have no best one, because only a look inside can help. Windows cannot say what is on a disk that is in use, so the running distributions are asked at the same time. So also a connected disk is found when the list was lost, and `Add` takes its folder and its Linux into the new list. The number of folders that this account may not open is part of the answer. After a stop it says what it found until then.

**A file that was moved by hand.** When a disk of the list is missing its file and the same disk turns up elsewhere, the list follows it with its name, folder and backups. It doesn't follow while the old drive is away, because the file may come back with it.

**Rests.** A working file that no open work knows. `DeleteRest` deletes only a file with a working name, and only the one that the person saw. A rest can look like a whole disk. Then another whole file of the same disk must be there, or the person has said yes to losing it.

**Names in Linux.** `Names` asks only, for one distribution, with folders that the person added. `FreeNames` does one folder after the other and has an answer for each. `FinishNames` completes our own unfinished job. Folders that the person wants to keep are remembered and left out.

**List.** `Look` answers for every disk with its state, room and open work. It starts no Linux and changes nothing. A Linux that says nothing for 8 seconds holds up only its own rows. Several looks can run at the same time, and one that began earlier can end later. So the window numbers them and drops an answer that is older than the one it shows. Work counts as stopped halfway only when nobody holds the disk and its record is there before that moment and after it. Otherwise work that ends during a look would seem to be stopped. `Add` and `Forget` change only the list.

## What the person decides after a stop

| Record | Continue | Undo | Question |
| --- | --- | --- | --- |
| New disk not finished | Goes on at the open step | Deletes only this new file and frees its name | |
| Connect stopped | Connects | Disconnects | |
| Disconnect stopped | Disconnects | | |
| Move stopped before the new file is complete | Goes on in the copy | Deletes the part, connects the old file again | |
| Move stopped after that | Connects the new file | | |
| Move finished | | | Delete or keep the old file |
| Move waits after its copy | | | Switch, or end it and keep or delete the new disk |
| Check stopped | Checks again | Connects as before | |
| Repair stopped before its first change | Goes on | The disk goes back, a finished backup stays | |
| Repair stopped after that | Repairs again | | |
| Backup or putting back stopped before the copy was complete | Goes on in the copy | Deletes the part, connects the disk again | |
| The same, after that | Writes down what is missing | | |
| Copying files stopped | Goes on where it was | Removes the hidden part. Files that have their place stay | |
| A look inside stopped | Gives the disk back, removes a half file | | |
| Putting back over the disk of today, finished | | | Delete or keep the file of today |
| Clone stopped before it has its name | Goes on in the copy | Deletes the copy, connects the first disk again | |
| A disconnect freed the disk, but its Linux did not start | Frees the name there. The disk is not touched, also when it is connected somewhere else by now | | |
| Any of them, after Continue failed | Tries again | As above | Close it as things stand now (`Settle`) |

## Files in Data

| File | Content |
| --- | --- |
| `disks.json` | The list of disks. Its fields stay as they are, because another program may read them |
| `backups.json` | One row for each finished backup. `output` names its disk file |
| `jobs.json` | Operations that are not finished |
| `returns.json` | Disks that are not connected and should come back by themselves after the next connection. While a disk is connected only Linux knows it |
| `once.json` | The saved choice of a disk that is connected somewhere else for one time |
| `linux-names.json` | The last known name of each distribution, for the day when it is gone |
| `pause.json` | Since when nothing comes back by itself, and which Linux did not answer then |
| `rebuild.json` | Disks that were prepared for a new WSL and wait to come back |
| `kept-names.json` | Folder names that the person wants to keep, per distribution |

Each is replaced as a whole. One that makes no sense is kept under another name, and the engine starts with an empty one and says so.

**One file stays outside `Data`:** `%LOCALAPPDATA%\WslDataDisks\session-ID.vhdx`, 4 MB, one for each Linux. After a stop Linux cannot tell an idle WSL from one that really started again. WSL attaches this disk again after idle and not after a real start, so a disk that a person disconnected stays away until WSL really starts. `wsl-disk.ps1` uses the same file, and both may work with the same Linux. It was measured in `Data` on 30 December 2026: Windows refuses to move the folder of the app while WSL runs, and for about a minute after the last Linux stopped. When the folder has moved, WSL starts without this disk, and the disconnected disk would come back by itself. When the file is missing, the app makes it again.

**Progress** comes as codes, such as `files`, `compare`, `check`, `repair`, `grow`, `trim`, `wait`, `identity`, with a number when there is one and whether the work can still be stopped. The window has the words.

## What the window uses

`app/Contract.cs` says what the window can ask for, and `app/EngineWork.cs` passes it on to the engine. It decides nothing itself. Everything that the engine can do has a way in the window. `tests/reach.py` compares both and fails for an operation, a choice or an answer that no control reaches.

**Where something may go.** A new disk file needs a folder of its own. Files that are taken out, backups and searches also accept a drive itself, such as `D:`. Only drives of this PC count, fixed or removable. A place in the network is refused, because it can go away in the middle of the work.

**A list that cannot be read.** Only the program that holds the lock puts it aside, after a second look. Otherwise a slow program could move the good new list of another one.

**An unfinished disk file.** After a power cut a `.vhdx` has an open log, and Windows refuses it to somebody who only looks. `Volumes.Read` then reads size, disk ID and filesystem from the file itself.

**Podman.** Its helper keeps every disk that is connected when it starts, also after the last container. `EndPodman` gets the names that the person saw. The helper in Linux ends Podman only while exactly these containers run, as the account of that process, and answers with what holds the disk afterwards.
