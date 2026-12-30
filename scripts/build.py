"""Builds the program and packs it: build.py FEED. FEED is the folder with the packages of JSY Desktop. The ZIP and its digest are in artifacts/release afterwards."""
from hashlib import sha256
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
from xml.sax.saxutils import quoteattr
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

root = Path(__file__).resolve().parent.parent
# The one folder in the ZIP. A person carries it along, so it keeps this name in every version.
name, program = 'wsl-disk-manager', 'WSL Disk Manager.exe'


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def publish(feed, folder):
    # The two sources stand in a file. As --source on the command line, the SDK in Windows took the address for a folder. Only the feed gives packages of JSY.
    sources = root/'artifacts/NuGet.Config'
    sources.parent.mkdir(exist_ok=True)
    sources.write_text(f'''<configuration>
  <packageSources><clear/><add key="feed" value={quoteattr(str(feed))}/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping><clear/>
    <packageSource key="feed"><package pattern="JSY.*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
''', encoding='utf-8')
    subprocess.run(['dotnet', 'restore', root/'app', '--locked-mode', '--configfile', sources], check=True, cwd=root)
    subprocess.run(['dotnet', 'publish', root/'app', '-c', 'Release', '--no-restore', '-o', folder], check=True, cwd=root)


def names(folder):
    return {path.name for path in folder.iterdir()}


def check(folder, version):
    """What a person gets is this build and nothing else: the program, App with .NET and the licences, and an empty Data."""
    require(names(folder) == {program, 'App', 'Data'} and names(folder/'App') == {'runtime', 'Licences'} and not names(folder/'Data'), 'Another file is in the program folder')
    net = re.search(r'<BundledNETCoreAppPackageVersion>([\d.]+)<', (root/'app/App.csproj').read_text(encoding='utf-8'))[1]
    parts = {path.relative_to(folder/'App/runtime').as_posix() for place in ('host/fxr', 'shared/*') for path in (folder/'App/runtime').glob(place + '/*')}
    require(parts == {f'{place}/{net}' for place in ('host/fxr', 'shared/Microsoft.NETCore.App', 'shared/Microsoft.WindowsDesktop.App')}, f'The program does not bring .NET {net} along: {sorted(parts)}')
    exe = (folder/program).read_bytes()
    pe = struct.unpack_from('<I', exe, 60)[0]
    require(exe[:2] == b'MZ' and exe[pe:pe + 6] == b'PE\0\0\x64\x86' and struct.unpack_from('<H', exe, pe + 92)[0] == 2, 'This is no Windows program with a window for x64')
    require((version + '\0').encode('utf-16le') in exe, 'The program has another version')
    for helper in (root/'linux/wsl-disk.py', root/'linux/disk-tasks.py'):
        require(helper.read_bytes() in exe, f'{helper.name} is not in the program as it is here')
    # Without the zero bytes the texts of Windows are found too.
    for text in (exe, exe.replace(b'\0', b'')):
        require(str(root).encode() not in text and not re.search(rb'\b[\w-]+_(?:html|www)\b|\.[\w-]+-work\b|BEGIN \w+ PRIVATE KEY', text), 'Something private is in the program')


def main():
    feed = Path(sys.argv[1]).resolve()
    version = re.search(r'<Version>(\d+\.\d+\.\d+(?:-[\w.-]+)?)</Version>', (root/'Directory.Build.props').read_text(encoding='utf-8'))[1]
    archive = f'WSL-Disk-Manager-{version}-win-x64.zip'
    require((root/'README.md').read_text(encoding='utf-8').count(archive) == 2, f'The README does not name {archive}')
    folder, release = root/'artifacts/program'/name, root/'artifacts/release'
    for old in (folder, release):
        if old.exists():
            shutil.rmtree(old)
    publish(feed, folder)
    shutil.copytree(root/'licences', folder/'App/Licences')
    check(folder, version)
    require((root/'LICENSE').read_bytes() == (root/'licences/WSL-Disk-Manager.txt').read_bytes(), 'The licence in the package is not the one of the project')
    release.mkdir(parents=True)
    archive = release/archive
    with ZipFile(archive, 'w', ZIP_DEFLATED, compresslevel=9) as package:
        # Each file has the same date, so the same build gives the same archive.
        for path in sorted(folder.rglob('*')):
            inside, day = f'{name}/{path.relative_to(folder).as_posix()}', (2026, 12, 25, 0, 0, 0)
            if path.is_file():
                package.writestr(ZipInfo(inside, day), path.read_bytes(), ZIP_DEFLATED)
            elif not names(path):  # Data has nothing in it yet, and a person should see where their lists will be.
                package.writestr(ZipInfo(inside + '/', day), b'')
    digest = sha256(archive.read_bytes()).hexdigest()
    (release/'SHA256SUMS.txt').write_text(f'{digest}  {archive.name}\n', newline='\n')
    size = sum(path.stat().st_size for path in folder.rglob('*') if path.is_file()) / 1e6
    print(f'{digest}  {archive.name}, {archive.stat().st_size / 1e6:.0f} MB, {size:.0f} MB unpacked')


if __name__ == '__main__':
    main()
