"""Finds a sentence that gets fewer values than it has places. It would end in an error at the moment when the person needs it.
It also finds words that nothing says any more. A test that presses a button by such words waits for something that is gone.
With "break" it takes a value away and adds such words in memory, and shows that it notices."""
import json, pathlib, re, sys
home = pathlib.Path(__file__).resolve().parent.parent
words = json.loads((home/'app/Words/App.json').read_text(encoding='utf-8'))
code = {str(file.relative_to(home)): file.read_text(encoding='utf-8') for file in sorted((home/'app').glob('*.cs'))}


def places(key):
    """How many values the sentence needs, in every language and form."""
    forms = [form for text in words[key].values() for form in ([text] if isinstance(text, str) else text)]
    return max((int(place) + 1 for form in forms for place in re.findall(r'\{(\d)', form)), default=0)


def values(text, at):
    """What stands between the brackets that open before `at`, one by one."""
    found, one, depth, quote = [], '', 0, ''
    while at < len(text):
        letter = text[at]
        if quote:
            if letter == '\\': one += letter; at += 1; letter = text[at]
            elif letter == quote: quote = ''
        elif letter in '"\'': quote = letter
        elif letter in '([{': depth += 1
        elif letter in ')]}':
            if depth == 0: return found + [one]
            depth -= 1
        elif letter == ',' and depth == 0: found.append(one); one = ''; at += 1; continue
        one += letter; at += 1
    return found


def short(files):
    """Each call with too few values, and how many calls there are."""
    wrong, calls = [], 0
    for file, text in files.items():
        for call in re.finditer(r'\b(?:Say|Count)\(', text):
            given = values(text, call.end())
            for key in re.findall(r'"([A-Za-z]+\.[A-Za-z.]+)"', given[0] if given else ''):
                if key not in words: continue
                calls += 1
                if places(key) > len(given) - 1: wrong.append(f'{file}:{text[:call.start()].count(chr(10)) + 1}: {key} needs {places(key)} values and gets {len(given) - 1}')
    return wrong, calls


def idle(keys, files):
    """Words that the program never names, neither whole nor put together from a beginning such as "half." or an end such as "Text"."""
    text = '\n'.join(files.values())
    whole = {key for key in keys if f'"{key}"' in text}
    begins = tuple(set(re.findall(r'"([a-z]+\.)" \+', text)))
    ends = tuple(set(re.findall(r'\+ "([A-Z][a-z]+)"', text)))
    return [key for key in keys if key not in whole and not key.startswith(begins) and not any(key.endswith(end) and key[:-len(end)] in whole for end in ends)]


wrong, calls = short(code)
wrong += [f'app/Words/App.json: nothing says {key}' for key in idle(words, code)]
if wrong: sys.exit('\n'.join(wrong))
if sys.argv[1:] == ['break']:
    file, old = 'app/NewDiskPanel.cs', 'Lang.Say("new.taken", other.Title, other.Drive)'
    assert code[file].count(old) == 1, old
    if not any('new.taken needs 2' in line for line in short(code | {file: code[file].replace(old, 'Lang.Say("new.taken", other.Title)')})[0]): sys.exit('NOT NOTICED: a value that is missing')
    print('noticed: a value that is missing')
    if idle([*words, 'new.nobody'], code) != ['new.nobody']: sys.exit('NOT NOTICED: words that nothing says')
    print('noticed: words that nothing says')
print(f'Each of {calls} sentences gets all its values, and nothing among {len(words)} words is left over.')
