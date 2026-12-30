# Connect a disk

**Connect** puts a disk into the Linux and the folder that are saved for it. A disk without them asks once.

Open the menu of a disk and choose **Linux, folder and restart…** to change them.

- **Save** keeps your choice and connects nothing.
- **Save and connect** does both.
- **Use it once** connects it somewhere else for now. What is saved stays.

## After a restart

A disk comes back only when you say so. The page menu has **After a restart…**. There you see what came back and what waits, and you can pause all of them.

When the PC is busy, Linux can open a terminal a few seconds before the disks are back. Their folders are locked until then, so nothing is written beside them.

## Something else connected it

A script may have connected a disk before this app was there. The page menu has **Disks in Linux…**, and an empty list shows it too when there is such a disk. **Keep…** takes it into your list. It stays connected, also while programs use it.

## It doesn't connect

The panel says why and what helps.

- **The folder is used.** Give the disk another folder in Linux.
- **Your account may not use the file.** Allow it once. Windows asks you for it.
- **Its Linux is gone.** The disk waits until you choose another one. The app never takes one by itself.
- **Linux doesn't answer.** Try again. If that doesn't help, restart WSL. That ends every program in Linux. Every disk that was connected comes back.
