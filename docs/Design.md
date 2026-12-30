# How the window is made

The decisions behind the screens, with their reasons. What the engine does with a disk is in [Engine.md](Engine.md).

## Who uses it, and in which moments

One person who keeps Linux work on disks of its own, so that a reinstall never takes it away. Usually one to six disks.

| Moment | What the person wants to know or do |
| --- | --- |
| Opens the app for a second | Is my work there, is there room, is it safe? |
| Leaves with an external drive, moves a file, reinstalls | Let go of the disk now, for certain |
| A disk or a drive gets full | More room, room back, or another drive |
| New PC, or Windows was reinstalled | Which of these files is my work? Bring it back |
| Something is wrong | What happened, are my files complete, what do I do now |

## Rules for every screen

1. **One window, one list, no tabs.** Everything else opens beside the list and goes back to it. An empty list shows its ways to begin side by side: open files, make a disk, find disks, restore a backup. When Linux uses a disk already that is not in the list, a way to it comes first. None of them starts by itself.
2. **One sentence on top answers first,** with the one button that helps.
3. **Each row answers three questions:** does Linux use the disk and where, can I take it away, how much room is left. Good news is quiet. Only what differs from good has colour.
4. **One press for the daily things.** Connect and Disconnect ask nothing, because each undoes the other. Connect uses the Linux and the folder that were saved. Without a saved choice, or when that Linux is gone, it asks once and takes no other Linux by itself.
5. **Ask only what the app cannot know.** Everything else has a good value, stands in one line and can be changed. What belongs together is decided in one form: Linux, folder and the return after a restart. Saving, connecting and using it once are three buttons, so none of them happens as a side effect.
6. **What differs from person to person is a setting,** such as where new disks go. A new disk comes back after a restart only when the person says so, for this one or for all new ones. Changing the setting never changes a disk of the list.
7. **Before something is deleted or ends, a page says what goes and what stays.** The button names it: "Delete the old disk", not "OK".
8. **A button that cannot work now is off and says why.** Work that cannot be stopped says so before it starts.
9. **No answer is an answer of its own.** The app says that it does not know, never that all is well.
10. **Take away means proved.** Only when Windows can open the file for itself, the row says that nothing holds it.
11. **Every visible thing is a part of JSY Desktop.** The app gives it words and has no size, colour or control of its own. When a part is missing, the library gets it.
12. **All words are in `app/Words`,** in English and Romanian. The code has codes only.

## What the list shows, and when

- **Search field, filters and ticks come with the fifth disk.** Before that they only take room. The menu of the page brings the field earlier, and the choice is kept.
- **Searching is an order.** The person says where and for what. A search can be stopped, keeps what it found and goes on where it was. What it finds comes into the list only when it is added.
- **A chosen file is only looked into.** The panel says what it is before anything is added. When it is the moved file of a disk of the list, that row follows it.
- **Look again** stands in the menu of the page and on F5. It asks Windows and every Linux that runs, and starts none.
- **A disk that something else connected** says so. It would vanish at the next pause of WSL, so one step keeps it.
- **One switch keeps Linux awake,** because WSL has one such setting for the whole PC. WSL Manager shows the same one. The app reads it each time and remembers nothing about it.
- **A disk that WSL still holds** is never called free. The app goes on trying, shows who holds it when asked, and offers the restart of WSL last.

## Limits

Measured on the program that ships, on the test machine.

| What | Limit |
| --- | --- |
| Window with the saved list | 0.6 s |
| Facts from Windows in the list | 0.3 s later |
| States from a Linux that runs | 1.5 s after the start |
| A press shows a reaction | 0.1 s |
| Connect, Linux runs | 2 s |
| Disconnect, nothing left to write | 3 s |
| One distribution that does not answer | Its own rows say so after 8 s, all others work |
| In Linux while the app is closed | Nothing runs |
| Memory with six disks | 150 MB |
| Unpacked size | 160 MB |

## Work with files, copies and backups

- **Everything that the engine can do has a way in the window.** `tests/reach.py` fails when an operation loses its last control. In an earlier version four jobs of the engine had no screen, and nobody noticed it by the checks.
- **Before the change, the panel says what goes and what stays.** A question names the file, the place and the time, never only "Are you sure?".
- **Nothing is deleted on the way.** A move, a change of size and a restored backup keep the old file beside the new one, and the row asks about it. Until then **Go back** is there too, and it says first what was written since.
- **A new disk can be looked at before it takes over.** The person chooses that before the move begins.
- **Equal names are a question with a safe first answer:** keep both. It can be answered once for all or for each name.
- **A look into a disk or a backup only reads.** What Windows cannot hold is named before and after the copy.
- **A check and a repair are two things.** The check says what is wrong, with numbers, and offers the repair. The repair makes and compares a copy first. Going on without one is a separate choice with its consequences beside it.
- **A disk with errors gets the repair first.** Its size cannot be changed before. The row says whether Linux still writes to it, because after a new connection Linux may write again.
- **The end of work tells what is true now, not that the button worked.** After "Go on" the panel looks at the disk and says in order only when it is.
- **Several disks work together where their files belong together:** a set of backups at one moment, and the preparation of a new WSL.
- **Version and licences are the last subject of the help,** and open without the internet.
