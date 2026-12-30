# The two programs in Linux

`linux/wsl-disk.py` does all connecting, disconnecting and formatting. The project `wsl` has the same file, byte for byte, with the same tests. Change it in both or in none. `linux/disk-tasks.py` belongs to this app: copies between disks and from the app to a disk, checks, repairs, sizes, and what a look inside a disk needs.

**One program for one piece of work.** The app starts it once and sends one request per line. Each answer is one line of JSON, and the lines in between tell the progress. "cancel" or a closed input stops at the next safe point. For files of a backup the app sends the content after the request, because Linux never gets the backup itself. Linux writes them into a hidden folder and answers with their sums.

Both are part of the program and travel to Linux for each piece of work. `wsl-disk.py` also stays in `/usr/local/lib` while a disk is connected or shall come back.

## Names in Linux

A connected disk reserves a folder in Linux: an empty, locked folder, a marked line in `/etc/fstab` and, with Auto-mount, an entry in `/etc/wsl-disks.json`. A stop in the middle could leave them behind for good, and nobody could use the name again.

1. **Written down first, crossed out last.** Before a folder is made and locked, its name goes into `/etc/wsl-disk-names.json`. It is crossed out only after the folder is gone. So a name can be left over, but never forgotten.
2. **Linux finishes by itself.** The start step in Linux frees every name of the list that has no disk and no line. It stays installed until the list is empty. If the app is opened first, it finishes them with an action of its own and says so in one line. Connect and Disconnect do the same.
3. **Proof, not hope.** After each disconnect the helper reads the folder, the table and its own lists again, and makes the same check as for a new disk. Only then the app says "/projects can be used again".
4. **Search.** At each look at a running distribution the app asks the helper for all names. Asking changes nothing in Linux. The helper finds names of its list, lines with our mark, entries of the start step, disks that something else mounted, and empty folders that nothing explains.
5. **Facts, not guesses.** For each folder the helper says: path, who made it as far as Linux knows, date, owner, empty or how many files and how large, its last disk, sure or probable, and whether it can go, with the reason. *Sure*: our own list, line or entry names it. *Probable*: an empty folder of root, directly below `/` or where disks are usually connected, without a mount, a line, a mount unit of systemd or an owner package, and not a standard folder. An early version left such folders without any note.
6. **The person decides.** A guess can be wrong, so the page *Old folder names* shows the candidates of every distribution with ticks. A folder with files has no tick. One button removes what is ticked, with a result for each. *Another folder* takes any other path and makes the same checks. A folder that the person leaves is not mentioned again, and Settings still shows it. Only a job that this app itself did not finish is cleaned up without a question.
7. **Only `rmdir`.** Freeing removes our line and entry, and the folder only if it is empty at that very moment. A folder with files stays. The app shows them.
8. **Lines of others stay.** A line that the app did not write is shown with its number and its text. The person removes it.
9. **A disk that something else connected** has no marked line, so it is gone after the next pause of WSL, whatever a switch says. *Disks in Linux…* shows it with the button *Keep…*. Keeping it writes the line, in the same folder while it is in use, or in another one when no program uses it. Linux says which disk it is, and only a file with that ID is taken.

| Situation | What the app does |
| --- | --- |
| Linux is stopped | Says that it starts Linux for a moment, frees the name and proves it. WSL stops it again when nothing uses it |
| Linux doesn't start | The disk file is free, the name is not. Both are said apart. The app remembers the name and frees it at the next look |
| The disk file is missing | Freeing a name needs no file. *Old folder names* shows it |
| The app or the PC stopped halfway | Points 1 and 2. A notice says what was finished |
| The disk should come back after a restart (Auto-mount) | Disconnect removes the entry. The app remembers the wish and gives it back with the next connection |
| Several distributions | Each one is looked at by itself. One that is off is only started when the person asks for it |
| The distribution was removed | Its names are gone with it. The app forgets them |

**The start step is quick, because WSL waits for ten seconds only.** Then it opens the terminal without the disks and tries for ten more seconds to begin a session, and meanwhile no Linux program can ask Windows for anything. So the step asks for all disks at once. One after another took 20 seconds for three disks at a slow start on 29 December 2026. The empty folders are locked until their disks are there. A refusal that can pass, such as a file that Windows still holds right after a stop, gets one more try. What stays away is written down with its reason, and the window shows it.

**Connected stays connected.** A disk stays connected until WSL really stops or the person disconnects it. When WSL goes idle, Windows attaches the disk again at the next start and the marked line connects it before the first program runs. After a real stop it comes back only with Auto-mount. Without Auto-mount the next start frees the name.

## Who uses a disk

A refusal because of a disk in use has `programs`, each with number, name, folder and since when. `python3 wsl-disk.py programs IMAGE` asks for it alone and changes nothing. `kind` says what a person can do:

| `kind` | What it is | The way out |
| --- | --- | --- |
| `program`, `terminal` | It has a file or folder open there | Close it |
| `windows` | A Windows program | Close it in Windows |
| `container` | A container that has a part of the disk | Stop it where it was started |
| `podman` | Podman's helper. `containers` has the names of those that run under the same account, and `words` the sentence | `podman system migrate` |
| `copy` | Any other program that has no file open there and only keeps a copy of the disk. `words` has the sentence | Close it |

## What a disk with errors says

| Situation | Answer |
| --- | --- |
| Linux just found an error | The disk stays where it is and can be read. Writing says "Read-only file system" |
| `status` then | "Linux found errors in the filesystem of this disk. It takes no more changes, so nothing gets worse. Save the files that matter, then repair it before you go on." |
| `connect` while it is still connected | Refused, with the same text |
| `disconnect` | Works. It adds that the files changed last may be missing, because Linux stopped before it wrote them |
| `connect` after that | Works, because the files must stay reachable, and says the first and last sentence of the same text |

Since kernel 6.15 Linux leaves such a disk marked `rw` and only adds the word `emergency_ro`, or `shutdown` when the drive went away. The helper knows both and the older `ro`.

The scripts have no repair. `e2fsck` does it. The mark of the error stays until then, also when an ordinary check says that all is well.
