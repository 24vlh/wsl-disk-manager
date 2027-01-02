"""Writes the scripts of one turn into the current folder: write.py HERE KIND LINUX STEP ... Each one is complete, because the test machine gets single files and ends a script after five minutes."""
from pathlib import Path
import os
import re
import sys

here, kind, distro, steps = Path(sys.argv[1]), sys.argv[2], sys.argv[3], sys.argv[4:]


# A file name counts once in a VM. A turn that goes on in the same one marks all its files.
mark = os.environ.get('MARK', '')


def save(name, text):
    for file in ('app.zip', 'lab.zip', 'program.zip', 'before.zip', 'real${turn}.zip'): text = text.replace(file, mark + file)
    assert text.isascii(), f'{name} has a letter that Windows PowerShell may read wrongly'
    Path(mark + name).write_text(text.replace('\n', '\r\n'), newline='')


if kind == 'window':
    save('letters.ps1', (here/'letters.ps1').read_text().replace("'letters.txt'", f"'{mark}letters.txt'"))
    text = (here/'window.ps1').read_text()
    for step in steps:
        save(f'p{step}.ps1', re.sub(r"(?m)^\$mark = .*", f"$mark = '{mark}'", re.sub(r"(?m)^\$part = .*", f"$part = '{step}'", text, count=1), count=1))
else:
    lib, cases = (here/'lib.ps1').read_text().replace('@DISTRO@', distro), (here/'cases.ps1').read_text()
    helper, carry, hour = ('\n' + (here/f'{name}.ps1').read_text() for name in ('helper', 'carry', 'hour'))
    parts = [(here/f'{name}.ps1', '') for name in ('install-wsl', 'install-linux', 'remove-linux', 'prepare')] + [(here/f'steps/{step}.ps1', cases + helper * step.startswith('h') + carry * (step[:2] == 'm0' and step > 'm02') + hour * (step[:2] == 'm0' and step > 'm04')) for step in dict.fromkeys(['unpack', *(step.rstrip('+') for step in steps)]) if step not in ('R', 'X', 'N')]
    for file, more in parts:
        # Everything that a step says goes into a text beside it, line by line, so it is there also after a time limit.
        save(file.name, f'& {{\n{lib}\n{more}\n{file.read_text()}\n}} *>&1 | Out-String -Stream -Width 4000 | '
                        f'ForEach-Object {{ [IO.File]::AppendAllText("$PSScriptRoot\\{mark}{file.stem}.txt", $_ + "`r`n") }}\nexit 0\n')
