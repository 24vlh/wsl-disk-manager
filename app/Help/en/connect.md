# Connect a disk

**Connect** puts a disk into the Linux and the folder that are saved for it. A disk without them asks once.

Open the menu of a disk and choose **Linux, folder and restart…** to change them.

- **Save** keeps your choice and connects nothing.
- **Save and connect** does both.
- **Use it once** connects it somewhere else for now. What is saved stays.

Connected disks have two symbols in their row: one opens the folder in Windows, the other opens a terminal there. In a narrow window both are in the menu of the disk.

## Several disks at once

Tick the disks and choose **Connect**. They are connected one after another, and each says how it went. One that fails doesn't stop the others.

Disks that belong together can have a group. Choose **Group…** in the menu of a disk. The list then shows them under the name of the group, and **Groups** above the list connects or disconnects all of them. A group changes nothing on the disks.

## When the app opens

**Connect it when this app opens** is a choice for each disk, beside **Connect it again after a restart**. The first one also brings back a disk that you disconnected by hand. The second one works without the app, but only after a restart of WSL or the PC. While everything is paused, neither connects anything.

## From a shortcut or a script

**Make a shortcut…** puts a shortcut on your desktop that connects a disk, several ticked disks or a whole group. The same panel has the command for a script. It opens no window, writes one line for each disk and ends with a number:

- **0**: every disk is connected.
- **1**: at least one disk isn't connected.
- **2**: a name fits no disk, or more than one. Nothing was connected.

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
