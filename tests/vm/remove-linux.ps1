# What a person does who wants a new Linux. Its own files are gone after this, and the disks of the app are not.
if (Is-There) { Try-Wsl --unregister $distro }
"removed: $(-not (Is-There))"
