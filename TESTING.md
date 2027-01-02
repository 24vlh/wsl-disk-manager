# Test WSL Disk Manager

Everything that uses a real disk runs in a virtual machine with disposable disks. The programs that change real disks refuse to start anywhere else. The window with an invented PC also runs in a container, where no desktop and no WSL can be reached.

## On any computer

```sh
python scripts/privacy.py
python linux/wsl-disk-checks.py
python linux/wsl-disk-crash.py
python linux/disk-tasks-checks.py
dotnet run --project tests/Engine -c Release
```

The three programs in `linux` need Linux. They work in a folder that they make and remove, and need no administrator rights.

`python linux/install-real.py` runs `linux/install.sh`, which brings Python 3 and the tools for disks into a Linux, against the real package managers of Debian, Ubuntu, Fedora and CentOS. It needs Podman and the internet, so the other tests do not start it. Run it after a change of that script. It takes away the internet, the package source, the room and the right to write, keeps the package manager busy and cuts an installation off in the middle. At the end it runs the three programs above with the Python and the tools that each system then has.

`tests/Engine` runs every operation against a model of a PC. The model can lose its power before and after each single step. After every one of them the tests look for lost files, a wrong list and a job without a way out. Several processes share the tests. A name behind the command runs only tests that contain it. A test that has no answer after three minutes, or after fifteen in Windows, where every saved file goes to a real drive, fails with its name, and the others run on. What the tests write lies in one folder in `/dev/shm` and goes with them, because it would take the memory of the PC. Two kinds of tests run only in Linux: those that start its programs, such as the reader of a disk that Linux made, and four that stop one job in the middle of another and save more than a million times, which Linux does in memory and a drive should not have to. In Windows the first line says how many were left out.

In Windows a run takes long, because about 167,000 saves wait for the drive, one after the other within each process. `dotnet run --project tests/Engine -c Release -- : 1-5/40` runs the first five of forty parts side by side. With a folder in `TESTS_NAMES` each process writes down which tests it ran.

`python tests/reach.py` compares the engine with the window: every operation, every choice and every answer needs a control that reaches it. `python tests/words.py` looks for a sentence that gets too few values and for words that nothing says any more. With `break` behind them, both first show that they notice a fault. `scripts/work.py FOLDER test` runs all of this.

`python tests/broken-rules.py` breaks one rule of the engine at a time in a copy. It shows that the tests notice each one. A word behind the command tries only the rules that contain it, and `3/8` the third of eight parts. Each worker keeps its copy and tries the quickest tests first. A rule that ends with `NOT NOTICED` needs a test. The test that noticed a broken rule runs once more on the whole source. When it fails there too, for example because the disk is full, the rule ends with `NO ANSWER` and proves nothing.

**Without a trace in this folder.** `python scripts/work.py FOLDER test` does the same in a copy in `FOLDER`, where it also keeps the packages. Its other commands pack the tests for the virtual machine, renew the package locks and build the candidate. Without a command it lists them.

**On GitHub.** `.github/workflows/tests.yml` does all of this after every push to the main branch. Eight computers with Windows Server share the forty parts of `tests/Engine`, and one with Linux runs them all. A last step compares the names and shows that no test was left out or ran twice. `install-real.py` runs for each of the four systems, and the app is built twice and compared. `.github/workflows/windows.yml` builds the ZIP and checks what is in it. Neither starts the app. When somebody starts `tests.yml` by hand, as before every candidate, eight more computers share `broken-rules.py`, and a last step shows that a test noticed every rule.

## The window, without Windows

```sh
python scripts/work.py FOLDER window FEED
```

This compiles the program for Windows, brings .NET with it and runs it with Wine in a container of Podman, in several shares side by side. The container has no network and an own screen that nobody sees. Its image is built once from `tests/Window/wine` and named after the digest of these files. The invented PC writes to its drives `D:` and `E:`.

| Behind `FEED` | What it does |
| --- | --- |
| nothing, or words | Uses the window as a person does, in about 40 seconds. Words run only the tests that contain one of them |
| `widths` | Shows every screen at every width, in about 7 minutes |
| `pictures TO` | Draws every screen in all languages, looks and sizes into the folder `TO`. Names behind it, such as `first,stuck`, draw only these, and a language only its plain pictures |

It proves the flows, the words and what fits. It does not prove how Windows draws, speaks and gives the keyboard. Wine has no UI Automation client, so `tests/Window/InWine.cs` presses buttons through the same parts of WPF that a screen reader uses. A picture is drawn by WPF itself and shows no frame of Windows.

Drawing a screen is a test too. It fails when the app shows an error of its own, when a place for a name or a number stayed empty, and when a list breaks a name or a state in the middle of a word.

## The window, with an invented PC

`python scripts/work.py FOLDER pack FEED` builds `app.zip` with `Tests.exe`. `FEED` is the folder with the packages of JSY Desktop. In the virtual machine:

| Command | What it does |
| --- | --- |
| `Tests.exe` | Uses the window with mouse, keyboard and UI Automation |
| `Tests.exe widths` | Shows every screen at every width |
| `Tests.exe pictures FOLDER 1/20 review` | Photographs every screen in English and Romanian, each in light, dark, contrast, narrow and with two sizes of large text. Three screens are also taken in each of the other colours that a person can choose. This takes the first of twenty equal parts. `review` leaves out the large text of most screens, which the review does not need. `Tests.exe 1/3` and `Tests.exe widths 1/6` take a part in the same way |
| `Tests.exe tour FILE` | Goes through every screen with the Tab key |
| `Tests.exe try` | Opens the app with the invented PC, to look around |

## The window, with real disks

You need a virtual machine with WSL 2, one Linux and a second drive. Run the parts in the order of the table and restart Windows where it says so:

```sh
Tests.exe real 1 FOLDER LINUX DRIVE
```

| Part | What it does |
| --- | --- |
| 1 | Makes a disk and waits until WSL goes idle. Tries names that are taken |
| 2 | After a restart of Windows: the file is still there. Disconnects while a program uses the disk, and connects again |
| 3 | Moves everything to a new disk and to the other drive |
| 4 | Removes old folder names, repairs a damaged disk with a backup first, backs up, changes and puts back, restarts WSL |
| 5 | Makes the disk larger and its file smaller. Stops a move and undoes it. Tries a drive without room |
| 6a to 6d | Ends the app in the middle of a move and of a backup. The next start undoes one and finishes the other |
| 2a | After another restart of Windows: the file is still there |
| 7 | Damages the list. Leaves only a backup |
| 8 | Moves a file by hand. Forgets a disk and finds it again |
| 9 | Makes two disks, copies files between them with equal names, takes files out to Windows, checks a disk |
| 10 | Backs up several disks at one moment. Makes a portable backup and a second disk from it |
| 11 | Backs up a disk and removes it. Prepares all disks for a new WSL and brings them back |
| 12 | Prepares all disks again. After it, remove the Linux with `wsl --unregister` and install it anew |
| 13 | Brings the disks to the new Linux, with the same files |
| 16 | A terminal connects and disconnects a disk with the scripts of the project wsl while the app is open. The row follows, and after the person comes back it never calls a connected disk free |

After each job the test asks Linux and Windows whether the result is true. `tests/Lab` does the same with the engine alone, one operation for each start. It is in `lab.zip`.

## Everything in one go

`tests/vm/turn.sh` does all of this in a Hyper-V machine: it starts the machine clean, installs WSL and Linux, adds a second drive, runs every part, fetches texts and pictures and gives the machine back. `window`, `real`, `engine` and `crashes` together are the complete test, and `helper` belongs to it when `linux/wsl-disk.py` has changed. The first lines of the script say what it needs.

`CVM` names the program that controls the machine, and `CVM_VM` the machine. That program takes one order for each call and answers in JSON:

| Order | What it has to do |
| --- | --- |
| `acquire`, `release`, `status` | Take the machine, give it back, and say its state and whose it is |
| `restore -Discard`, `start`, `restart`, `shutdown`, `stop -Discard` | Go back to the clean Windows, switch it on and off, and cut its power |
| `push -FileName NAME`, `pull -FileName NAME` | Bring a file from the present folder into the machine, and back |
| `exec` and `desktop`, with `-FileName NAME -Sha256 DIGEST` | Run a PowerShell script that was brought there: as administrator, or on the desktop of the account that is signed in |
| `desktop-check`, `cancel`, `reconcile` | Say whether the desktop is ready, give up an order without an answer, and find out how an interrupted one ended |

A script has five minutes. A long part therefore stops before that and goes on in its next run, until every step was ended once. Its text then ends with `ALL DONE`. `NOT DONE` in the log of the turn is a failure. Windows sometimes installs an update while it restarts. The turn then asks again until Windows is there.

With `program.zip`, the ZIP that a person downloads, the turn `real` also tests the package: how fast it starts and rests, a folder with a space in its name and one that cannot be written to. `m03` starts it as an ordinary account and lists every file that is written. With `before.zip`, an earlier version, it then takes over a copy of its `Data`. `m04` moves the folder to the other drive, replaces `App` and the program while `Data` stays, and moves the folder again after a disk was disconnected.

`m05` to `m09` make an automatic backup with the program from the ZIP. It is closed, the clock of the machine moves to the next full hour, and Windows starts it. The same again a day later. Then the plan goes, and WSL gets limits for memory, processors and swap. `m10` and `m11` connect three disks with one press, two of them when the program opens, one from a shortcut on the desktop and one from a script.

**Without WSL.** The turns install WSL themselves, so this way is gone by hand before a release: start the program from the ZIP in a Windows without WSL, with the rights of an administrator, because no program sees the question of Windows. Press **Install WSL and Ubuntu**, restart Windows when the app says so, press **Install Ubuntu** in the app that Windows has opened again, and answer the questions of Ubuntu. The list of disks has to be ready then. Once more without these rights and without an answer to the question of Windows: after two minutes the app has to say that nothing was installed.

A correction needs no new machine. `KEEP=1` leaves the machine on and reserved at the end. `ON=b` with a letter that was not used yet goes on in it with the newest `app.zip` and `lab.zip`, `STEPS` names the parts. The packages are unpacked first in every turn. The step `clean` then attaches the second drive and removes the disks and the Linux of the turn before from both drives. Without it the next turn finds old files with the names that it wants to use.

A screen in `tests/Window/Program.cs` names its buttons in English. `Speech.cs` finds the same button in Romanian and waits until it is there, so a new screen needs nothing more.

A window refuses to close while its work runs. A test that holds the invented PC in the middle of work therefore lets it go at its end with `LetGo()`. Otherwise the runner says that its window stayed open.

## Not tested by a program

- **The question of Windows** for a file that belongs to an administrator. A person has to answer Yes and No once.
- **A drive that is really unplugged.** The tests take the drive away by software.
