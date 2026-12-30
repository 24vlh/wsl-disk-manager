"""Finds what the engine can do and nobody can reach. Every operation, every choice in it, every fact and every request to Linux needs a place in the window, or a reason in `known`.
With "break" it hides one of each kind in memory and shows that it notices."""
import pathlib, re, sys
home = pathlib.Path(__file__).resolve().parent.parent

# What has no place of its own in the window, and why.
known = {
    'operation CheckNew': 'Create asks it before anything else and gives the same answer',
    'operation KeepName, keep': 'a name that is wanted again is freed instead',
    'fact Engine.Paused': 'Overview.Pause carries it to the window',
    'fact Result.Notes': 'EngineWork turns lost writes into Result.Lost',
    'fact DiskEntry.Has': 'owner and rights, which Compare and the copy use',
    'fact DiskFile.Modified': 'FileFacts.Written tells it for a file that is only looked at',
    'fact DiskFile.IsProtected': 'a backup is protected, and Role.Backup says so',
    'fact DiskFile.Offset': 'where the file system begins, only for the reader',
    'fact Distribution.User': 'DistributionView.Login is the same person by name',
    'fact LinuxDisk.Rule': 'DiskView.Returns says what comes back after a restart',
    'fact LinuxDisk.IsAttached': 'DiskView.State says it',
    'fact FolderName.Locked': 'FreeNames refuses such a name, and the window tells why',
    'fact FolderName.Line': 'State "line" says it',
}
# What stays between the engine and its helper in Linux, or in the files of the app. The person meets it only through the types above.
between = {'Work', 'BackupRecord', 'BackupNote', 'SavedDisk', 'Belongings', 'LinuxState', 'Answer', 'Met', 'NamePlan', 'Stand', 'DiskPart', 'Home', 'EntryFacts'}

# These are over in a moment or show their one step on the button, so nobody has to follow or stop them. A restart of WSL cannot be stopped, and its panel says so before.
moment = {'operation SetAuto', 'operation Choose', 'operation Allow', 'operation Start', 'operation Restart', 'window Look', 'window Start', 'window Pause', 'window Keep', 'window Places', 'window Backups',
          'window AllBackups', 'window OldNames', 'window OldName', 'window FreeNames', 'window EndLook', 'window DropRest'}


def read(*patterns): return {str(file.relative_to(home)): file.read_text(encoding='utf-8') for pattern in patterns for file in sorted(home.glob(pattern))}


def plain(code):
    """The code without comments and without the content of texts, so neither counts as a use."""
    return re.sub(r'//[^\n]*|"(?:\\.|[^"\\\n])*"', lambda found: '""' if found[0][0] == '"' else '', code)


def parts(text):
    """What stands between the commas of the first level."""
    found, depth, now = [], 0, ''
    for before, letter in zip(' ' + text, text):
        if letter in '([{<' and not (letter == '<' and before == ' '): depth += 1
        if letter in ')]}' or letter == '>' and before not in '= ' : depth -= 1
        if letter == ',' and depth <= 0: found.append(now.strip()); now = ''
        else: now += letter
    return found + ([now.strip()] if now.strip() else [])


def inside(code, at):
    """The text between the bracket at this place and its end."""
    depth = 0
    for end in range(at, len(code)):
        depth += {'(': 1, ')': -1}.get(code[end], 0)
        if depth == 0: return code[at + 1:end]
    return code[at + 1:]


def calls(code, owner, name):
    return [parts(inside(code, found.end() - 1)) for found in re.finditer(rf'\b{owner}\.{name}\(', code)]


def unused(kind, code, owner, name, parameters):
    """The operation when nobody calls it, otherwise each choice in it that nobody makes."""
    made = calls(code, owner, name)
    if not made: return [] if re.search(rf'\b{owner}\.{name}\b(?!\()', code) else [f'{kind} {name}']
    left = []
    for place, parameter in enumerate(parameters):
        if '=' not in parameter: continue
        own = parameter.split('=')[0].split()[-1]
        if not any(any(re.match(rf'{own}\s*:', given) for given in call) or len([given for given in call if not re.match(r'\w+\s*:[^:]', given)]) > place for call in made): left.append(f'{kind} {name}, {own}')
    return left


def hidden(engine, app, linux):
    work, contract = plain(app['app/EngineWork.cs']), plain(app['app/Contract.cs'])
    window = '\n'.join(plain(code) for file, code in app.items() if file not in ('app/EngineWork.cs', 'app/Contract.cs'))
    found = []
    for code in engine.values():
        begin = re.search(r'^public sealed partial class Engine\b', code := plain(code), re.M)
        if not begin: continue
        code = code[begin.start():code.index('\n}', begin.start())]
        for method in re.finditer(r'^    public (?!static|sealed|record|class|const|enum)[^=\n(]*?\b(\w+)\(', code, re.M):
            if method[1] != 'Engine': found += unused('operation', work, 'engine', method[1], parts(inside(code, method.end() - 1)))
        for fact in re.finditer(r'^    public (?!static|sealed|record|class|const|enum)[^=\n(]*?\b(\w+) (?:=>|\{ get)', code, re.M):
            if not re.search(rf'\bengine\.{fact[1]}\b', work): found.append('fact Engine.' + fact[1])
    asked = contract[contract.index('interface IDiskWork'):]
    asked = asked[:asked.index('\n}')]
    for method in re.finditer(r'^    [^=\n(]*?\b(\w+)\(', asked, re.M): found += unused('window', window, r'(?:Work|work)', method[1], parts(inside(asked, method.end() - 1)))
    for fact in re.finditer(r'^    \S+ (\w+) \{ get', asked, re.M):
        if not re.search(rf'\b[Ww]ork\.{fact[1]}\b', window): found.append('window ' + fact[1])
    # Every fact that a result or a row carries is read somewhere on the way to the person.
    for file, code in [*engine.items(), ('app/Contract.cs', app['app/Contract.cs'])]:
        for record in re.finditer(r'public sealed record (\w+)\(', code := plain(code)):
            if record[1] in between: continue
            head = inside(code, record.end() - 1)
            after = code[record.end() + len(head):]
            body = after[:after.index('\n}')] if re.match(r'\)[^;{]*\{', after) and '\n}' in after else ''
            for name in [part.split('=')[0].split()[-1] for part in parts(head)] + re.findall(r'^    public [^=\n(]*?\b(\w+) (?:=>|\{ get)', body, re.M):
                if not re.search(rf'[.?]\s*{name}\b|\b{name}\s*[:=]\s|\b{name}: ', window + work): found.append(f'fact {record[1]}.{name}')
    helper = linux['engine/Platform/LinuxHelper.cs']
    for name in re.findall(r'(\w+)=', re.search(r'^REQUESTS = dict\((.*?)\)$', linux['linux/disk-tasks.py'], re.M | re.S)[1].replace('lambda image: wait_for(identifier(image)) or {}', '')):
        if f'"{name}"' not in helper: found.append('request ' + name)
    for name in re.findall(r"add_parser\('([\w-]+)'", linux['linux/wsl-disk.py']):
        if f'"{name}"' not in helper: found.append('command ' + name)
    return found


engine, app, linux = read('engine/Core/*.cs'), read('app/*.cs'), read('linux/*.py', 'engine/Platform/LinuxHelper.cs')
found = hidden(engine, app, linux)
unknown = [one for one in found if one not in known and not (one.endswith((', progress', ', cancel')) and one.split(',')[0] in moment)]
stale = [one for one in known if one not in found] + [one for one in moment if not any(item.startswith(one + ', ') for item in found)]
for one in unknown: print('Nobody can reach it: ' + one)
for one in stale: print('It has a place now, so its reason goes: ' + one)
if unknown or stale: sys.exit(1)

if sys.argv[1:] == ['break']:
    def without(files, file, old, new=''):
        assert files[file].count(old) >= 1, (file, old)
        return files | {file: files[file].replace(old, new)}
    panels = {file: code for file, code in app.items()}
    for name, changed, expected in (
        ('an operation without a call', (engine, without(app, 'app/EngineWork.cs', 'engine.Compare(', 'engine.Other('), linux), 'operation Compare'),
        ('a choice that nobody passes', (engine, without(app, 'app/EngineWork.cs', 'engine.BackUpMissing(set, path, progress, cancel)', 'engine.BackUpMissing(set, path)'), linux), 'operation BackUpMissing, progress'),
        ('a member that no panel uses', (engine, {file: code.replace('ork.GoBack(', 'ork.Never(') if file not in ('app/EngineWork.cs', 'app/Contract.cs') else code for file, code in panels.items()}, linux), 'window GoBack'),
        ('a fact that nobody reads', (engine, {file: code.replace('.Trial', '.Never').replace('Trial:', 'Never:') for file, code in panels.items()}, linux), 'fact Result.Trial'),
        ('a request that the engine never makes', (engine, app, without(linux, 'engine/Platform/LinuxHelper.cs', '"trial"', '"never"')), 'request trial')):
        if expected not in hidden(*changed): sys.exit('NOT NOTICED: ' + name)
        print('noticed: ' + name)
print('Everything that the engine can do has a place in the window.')
