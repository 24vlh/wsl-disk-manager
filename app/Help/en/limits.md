# Limits of WSL

WSL takes up to half of the memory of this PC and all of its processors. **Settings**, **Set limits…** changes that for every Linux at once.

Leave a field empty and WSL decides. What you save counts from the next start of WSL. **Restart WSL…** does it at once, closes the programs in Linux and brings your disks back.

The limits stand in the file `.wslconfig` in your user folder. Other programs can change it too. The app writes only the values that you changed, leaves everything else as it is, and keeps the file before beside it. When another program has changed the same value meanwhile, nothing is written and you see the new one.

**Open the file by hand** opens it in Notepad. To go back to an earlier file, give the one with `backup` and the date in its name the name `.wslconfig`.
