# Errors on a disk

When Linux finds an error, the disk takes no more changes. Your files can still be read. When such a disk is connected again, Linux writes to it as before, and the errors can get worse. The list says which of the two is true.

1. Press **Back up now**, also when there is an older backup.
2. Press **Repair**.

If the repair needs a decision, it stops and says so. Then the backup is the safe way.

## Check without repairing

**Check…** in the menu of a disk reads its whole file system and changes nothing. It says how many faults there are and which files they touch, how much room is free, and whether your Linux user can read and write there. You can save the report.

You can check a disk that works well, too.

## Repair

A repair changes the disk itself. So the app copies the disk first and compares the copy. You can stop until the repair begins. The copy stays until you delete it. When your backup is of today's state, it takes the place of that copy.

If no drive has room for the copy, connect an external one, or [take the important files out](inside) first. **Repair without a copy…** is the last way. Files can be lost for good, so it asks by itself.
