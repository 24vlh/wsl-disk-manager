"""Condenses what the kills of a "helper" turn left: judge.py FOLDER [all]. It names every case in which a name is neither free nor explained."""
import json, re, sys
from pathlib import Path
run, full = Path(sys.argv[1]), 'all' in sys.argv
D = json.JSONDecoder()
def objects(text):
    out, i = [], 0
    while (i := text.find('{', i)) >= 0:
        try: value, i = D.raw_decode(text, i); out.append(value)
        except ValueError: i += 1
    return out
rows, bad, notes = 0, [], []
f = run/'h5.txt'
count = {}
for line in (f.read_text(errors='replace').replace('\0', '').split('\n') if f.exists() else []):
    m = re.match(r'(\d)\|(.*?)\|(\w+)\|(\w+)\|(\w+)\|(END\|)?(\d+)\|', line)
    if not m:
        if line.strip() and 'ALL DONE' not in line and not line.startswith(('MORE', 'the program is there: True')): bad.append('unread: ' + line[:200])
        continue
    kind, what, auto, how, end, step = m[2], m[3], m[4], m[5], m[6], int(m[7]); found = objects(line)
    key = f'{kind or "all"} {what} auto {auto}, {how}'
    if end: count[key] = (step - 1, found[0].get('at') if found else '?'); continue
    if len(found) < 2: bad.append(f'{key} step {step}: no answer: {line[-300:]}'); continue
    at, look = found[0].get('at'), found[1]; rows += 1
    states = {n['folder']: (n['state'], n['message']) for n in (look.get('names') or {}).get('names', [])}
    state = states.get('/srv/deep/data', ('', ''))
    good = look['reusable'] or bool(look['mounted']) or state[0] in ('returns', 'files', 'line')
    if look.get('only_read') is False: bad.append(f'{key} step {step} {at}: asking changed something')
    if look.get('app') and not look['mounted'] and state[0] != 'returns': bad.append(f'{key} step {step} {at}: left {look["app"]}')
    if not good: bad.append(f'{key} step {step} {at}: {json.dumps(look)[:500]}')
    if auto == 'on' or full: notes.append(f'{key} {step} {at}: mounted {bool(look["mounted"])}, state {state[0]}, before the app {look["start"]}, after it {look["app"]}')
print(run, '\nkills read:', rows, '\nfinished:', count, '\nfaults:', len(bad)); print('\n'.join(bad)); print('\n'.join(notes))
sys.exit(bool(bad) or not rows)
