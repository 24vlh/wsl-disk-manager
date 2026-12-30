# What can go wrong, and what must be true afterwards

The list from which the tests were made on 24 December 2026, before the engine was built. It says what a person may expect, not how each case is solved. Not every row was compared again with the finished 1.0.0. Look into the tests before you rely on one.

**Where it is tested.** C: on the model of a PC, `tests/Engine`. W: the window with an invented PC, `tests/Window`. L: the Linux programs with a folder of their own, `linux/*-checks.py`. V: on real disks in a test machine, `tests/vm`.

## Names in Linux

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| N1 | The helper is killed after each single change of a connect | After the next start of Linux: no folder, no line, no entry. The same name connects again | L, V |
| N2 | The same for each change of a disconnect | The same | L, V |
| N3 | Both again with Auto-mount | Either connected with its files, or nothing left. Never half | L, V |
| N4 | WSL is shut down at the same moment | N1 and N2, also when Windows no longer has the disk attached | V |
| N5 | A normal disconnect | The answer proves that the name is free. `mkdir` of the same folder works | L, V |
| N6 | The disk file is missing | *Free its name* works, the start step does not wait for the file any more | L, V |
| N7 | The distribution was stopped | It is started, the name is freed and proved | C, V |
| N8 | The distribution does not start | File free, name noted as open. Freed at the next look | C |
| N9 | Leftovers of an earlier helper, without a list | Empty locked folder and marked line are found and freed | L, V |
| N10 | Files in the folder | Nothing is removed. Names and number of the files are reported. After moving them the name is free | L, V |
| N11 | A line that somebody else wrote | Reported with its number, unchanged byte for byte | L, V |
| N12 | An empty locked folder of another program | Shown, never freed without a press | L |
| N14 | An empty folder of root without any trace, as an early version left it | Found as probable with its date. Freed only on a press, only while empty | L, V |
| N15 | Empty folders with another reason: other owner, package, standard folder, mount unit, line of someone else, unclear answer of the package tool | Not shown, and `free` leaves them | L, V |
| N16 | A fresh CentOS, Ubuntu and Debian | Nothing is shown | V |
| N17 | `names` is only asked | Not one byte in Linux is different | L, V |
| N18 | A disk that a command mounted | Shown without a record, can be taken over. Its folder goes at Disconnect, with and without taking over | L, V |
| N20 | A folder that the person adds by hand | The same checks. Always an answer: it can go, or the reason why not | L, V |
| N21 | Each candidate | Path, maker, date, owner, contents, last disk, sure or probable, reason | L, V |
| N19 | A name can't be freed at the start | The disks with Auto-mount still come back | L |
| N13 | WSL goes idle, no Auto-mount | The first command after it reads the file on the disk | V |

## Data on the disk

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| D1 | Linux could not write the last changes | Result "changes were lost", red, kept until read. Never success | C, L |
| D2 | A write fails between the last sync and the unmount | The error count of ext4 is read after the unmount, and D1 follows | V |
| D3 | Stop is pressed during a repair | The press is refused with the reason. The repair ends by itself | C, L |
| D4 | The app is ended during a repair | The repair goes on in Linux. The next start of the app shows its result | V |
| D5 | The PC goes off during a repair | State "not finished". Check again, or restore the copy that was made before | C, V |
| D6 | ext4 finds an error while the disk is used | The disk becomes read-only at once. The app shows "Has errors" at its next look | V |
| D7 | The Windows drive has less than 5 GB | Warning in the row. A job that does not fit is refused before it starts | C |
| D8 | The drive gets full during a copy | The copy waits before the drive is full, says so and goes on after room was made | C, V |
| D10 | Another program has the disk file open, such as a copy tool or a virus scanner | The row says so. The disk is not called damaged, no older state is offered, and nothing is changed until the file is free | C, L |
| D11 | Windows refuses the file for a moment, for example after a restart | The file itself is asked. Only one that this account cannot read belongs to an administrator | C, V |
| D9 | Two files of the same disk | The second is refused, or gets its own number. Never both connected | L, V |

## Backups and copies

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| B1 | The disk was changed after its backup | "Changed since", never "verified" without a date | C |
| B2 | The backup file was damaged on its drive | Reading it back finds it, because it is read past the cache of Windows | V |
| B3 | A copy ended but its last step did not | The next look finishes it or offers Continue. It never fails for good | L |
| B4 | The app ends in the middle of a copy | Continue goes on where it stopped. The original is unchanged. Unfinished files keep a hidden name | C, L, V |
| B5 | Full-size files are left after a crash | Named with their size, removed after a press | C |
| B6 | Files change while they are copied | Named, with the program that writes them. Not counted as copied | L, V |
| B7 | A file can't be read | Named. The rest is copied and compared | L |
| B9 | Another program has a backup open | It stays what it was. It is not called changed, and nothing offers to delete it | C |
| B10 | Backups are found again after Windows was installed anew | Each can be checked, and after that it can be put back | C |
| B8 | Move to another drive is stopped at each step | One complete disk is used, and it is the one in the list. The old file goes only after a yes | C, V |

## The choice of the person

Added on 29 December 2026, with the first half of the new screens. The rows with a V wait for a machine with real disks.

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| P1 | A disk was connected by something else | Named as such. Its switch for a restart is no empty promise. Kept, it is there after idle | C, W, V |
| P2 | The file chosen for such a disk is another one | Refused as changed. Nothing comes into the list | C, W |
| P3 | A program uses such a disk, and another folder is wanted | Nothing changes, and the program is named | C, V |
| P4 | A disk is connected for one time somewhere else | The saved Linux, folder and wish are the same afterwards, also after a stop at each step | C, W, V |
| P5 | The Linux of a disk was removed | The disk waits. No other Linux is taken | C, W, V |
| P6 | WSL does not answer | No Linux is called gone | C, V |
| P7 | WSL still holds the file after a disconnect | Never called free. Tried again, and the restart of WSL frees it without connecting it again | C, W, V |
| P8 | Everything is paused, and WSL or the PC restarts | Nothing comes back, and no switch is different. After *Go on* all of it is as before | C, W, V |
| P9 | One Linux does not answer while everything is paused | It is named and can be asked again | C |
| P10 | A search is stopped | What it found stays. The next one begins with what was left out | C, W |
| P11 | An empty list, or a damaged one | Nothing is searched. Four ways to begin | C, W |
| P12 | A disk file was moved by hand and is chosen again | The same row, name and folder. With the old file still there it is a copy, not a moved disk | C, W |
| P13 | A new disk is stopped at any moment | Nothing of it is left, or it has a row with both ways out | C, W |
| P14 | The account may only read a disk, or not open it | Said in the row. Never "Connected" alone | C, W, V |
| P15 | The Linux of a disk is off, and another one runs and sees the disk | The row says which Linux is off, and nobody is told to disconnect it. After *Restart WSL* it is back in its own Linux | C, V |
| P16 | The drive of connected disks was unplugged while WSL was on, and it is back | Nothing begins with such a disk, and nothing speaks of a copy. The row says that its last changes may be missing. *Restart WSL* writes the other disks and brings all of them back. A real copy with the same ID is still refused | C, W, V |
| P17 | The same, and the drive is still away | *Restart WSL* names its disk and waits for nothing | C, W |

## Files, copies and several disks

Added on 29 December 2026, with the second half of the screens. V is said only where the turn in the test machine has a step for it.

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| F1 | Files are copied to a disk that has the same names | Nothing is copied before each name has an answer. The same content is not copied again. No file is ever deleted | C, W, L, V |
| F2 | A copy between two disks is stopped at any step | What is copied is hidden and complete, or has its place. Continue ends with the same result, Undo leaves the destination as it was | C, W, L |
| F3 | The source of a copy is a backup | The backup is never given to WSL. It is the same afterwards, byte by byte | C, V |
| F4 | A disk or a backup is only looked into | Nothing on it changes, not even its date | C, W, V |
| F5 | Files are taken out that Windows cannot hold: links, pipes, names such as `a:b` | They are named with the reason, or with the new name. Everything else is complete and compared | C, W, V |
| F6 | Taking out is stopped, or the drive gets full | No half folder with the final name | C |
| F7 | A new folder directly on a drive is chosen | It is made, also for a backup | C, V |
| F8 | A place in the network is chosen | Refused with the reason, before anything begins | C |
| F9 | A move waits for the yes, and somebody writes to the old disk | Counted, said, and copied before the change | C, W, V |
| F10 | A move waits for the yes, and somebody writes to the new disk | The change is refused, because that would be lost. Both stay | C, W |
| F11 | Going back after new files were written | The person reads how many before. Nothing is deleted, and the newer disk stays complete | C, W |
| F12 | A backup is put back over the disk of today | The file of today stays beside it until the person decides. A stop at any step leaves one of the two in place, complete | C, W, V |
| F13 | A disk file has no description | What it is and what nobody knows is said. A disk can be made of it. The file stays as it is | C, W |
| F14 | One of several disks cannot leave for a set | No backup is made, and all are where they were | C, W |
| F15 | One backup of a set fails | The others count. The missing one can be tried again and is marked as later | C, W |
| F16 | One disk is in use while a new WSL is prepared | It is named. The ones before it are out and in the list on Windows, and the same step goes on | C, W |
| F17 | The list is opened on a new Windows, where a Linux has another number or is missing | Linux is recognised by its name, or the person chooses | C, W, V |
| F18 | A repair is wanted without a fresh backup | One is made first, or the person says yes to going on without. Otherwise nothing begins | C, W, V |
| F19 | A repair or a change of size is stopped | Before the first change everything is as it was. After it the button is off and says why | C, W |
| F20 | A check finds errors | Said with numbers, never green. The disk does not go back to Linux by itself | C, W, V |
| F21 | A disk with errors was connected anew | The row says that Linux writes to it again. Its size cannot be changed | W |
| F22 | Unfinished work is ended on a disk that has errors | The panel says that the work is finished and that the disk needs a repair, never "in order" | W, V |
| F23 | A look at the disks ends after a newer one, or work ends during a look | The list shows the newest answer. Finished work is never called stopped | C, W, V |

## The app itself

| # | Cause | Must be true afterwards | Where |
| --- | --- | --- | --- |
| A1 | The app is killed at each written step of each job | The next start offers Continue, Undo or Remove, and what is real decides | C |
| A2 | `settings.json`, `display.json` or the record of work is damaged | The app starts with the defaults, keeps the damaged file under another name and says so | C |
| A3 | `disks.json` is damaged | The list is made again from Windows and Linux. The damaged file is kept | C |
| A4 | A lock file stays after a power cut | It is ignored when its program is gone | C |
| A5 | A new disk was not finished | Continue or Remove, also after a restart | C, V |
| A6 | One distribution does not answer | Its rows say so after 8 seconds. All other rows work | C, V |
| A7 | A press while a job uses the same disk | Refused, with the name of the job. Other disks go on | C |
| A8 | The permission of a file has to be changed | One question from Windows. The app says what was changed | V |
| A9 | The app is closed or in the back for a minute | No program of the app runs in Linux. WSL goes idle | V |
| A10 | Linux lacks Python 3.9, util-linux or e2fsprogs | Said before a disk is touched. Where the app knows the package manager it asks, installs after a yes and goes on with the same work. Without a yes nothing is installed | C, L, V |
| A11 | The start step has several disks and one hangs | The others are connected. The reason is kept and shown | L, V |
| A12 | Fields of `disks.json` and `backups.json` | Another reader of today still reads both files | C |
| A13 | The installation of Python or the tools has no internet, no package source, no room or a busy package manager, or it was cut off | Each has its own reason and “Try again”. A second attempt finishes what was cut off. It counts as done only when Python really starts | C, L, V |
