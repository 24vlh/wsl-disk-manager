# Take a disk away

1. Press **Disconnect**. The steps show that nothing holds the disk any more.
2. For an external drive, choose **Eject** in Windows.
3. Unplug the drive, or move or copy the file.

## A program still uses it

The panel names every program with its folder. Close them, and the disk disconnects while the panel is open. The app can also ask them to end.

## Windows can't have it yet

Sometimes Linux lets go of a disk and WSL still has its file. Your files are safe. The app goes on trying while the panel is open. **Find out why…** says who still has it. A restart of WSL frees it, and ends every program in Linux.

## The drive was unplugged too early

Linux then can't read the disk any more, and the last changes may be missing. Plug the drive in again and press **Connect**. Linux lets go of the old connection and connects the disk again, and your other disks and programs go on. If that doesn't work, the panel offers a restart of WSL.
