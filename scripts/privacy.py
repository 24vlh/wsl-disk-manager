"""Audit the local source set without consulting repository state."""
from hashlib import sha256
from pathlib import Path
import re

top = {".gitattributes", ".gitignore", "CHANGELOG.md", "Directory.Build.props", "LICENSE", "NuGet.Config", "README.md", "SECURITY.md", "TESTING.md", "global.json"}
sources = re.compile(r"(?:"
                     r"app/(?:[\w-]+\.(?:cs|csproj|manifest)|App\.ico|Words/\w+\.json|Help/(?:en|ro)/[\w-]+\.md)|"
                     r"(?:app|engine/\w+|tests/\w+)/packages\.lock\.json|engine/\w+/\w+\.(?:cs|csproj)|"
                     r"tests/(?:\w+/\w+\.(?:cs|csproj)|[\w-]+\.py|vm/(?:steps/)?[\w-]+\.(?:ps1|py|sh)|Window/wine/(?:Containerfile|fonts\.py|run\.sh))|docs/\w+\.md|"
                     r"(?:linux|scripts)/[\w-]+\.py|linux/install\.sh|licences/[\w-]+\.txt|\.github/(?:build\.ps1|workflows/(?:windows|tests)\.yml|ISSUE_TEMPLATE/\w+\.yml|pictures/disks-(?:light|dark)\.png))")
restricted = [re.compile(pattern, re.I) for pattern in (
    r"\b[a-z]:[\\/]|\\\\[\w.-]+\\|/(?:home|Users|mnt(?!/wslg/)|tmp)/|file:/{3}",
    # Flag web roots and hidden work directories even outside a full path.
    r"\b[\w.-]+_(?:html|www)\b|\.[\w.-]+-work\b",
    r"\b[\w.+-]+@[\w-]+(?:\.[a-z][\w-]*)+\b",
    r"-----BEGIN (?:[\w ]+ )?PRIVATE KEY-----|\b(?:gh[pousr]_[\w]{30,}|github_pat_[\w]{35,}|AKIA[A-Z0-9]{16})\b",
    r"(?:ssh-(?:rsa|ed25519)|ecdsa-sha2-\S+)\s+AAAA[A-Za-z0-9+/]{40,}|https?://[^/\s]+:[^/\s]+@",
    r"""(?:_authToken|api[_-]?key|password)\s*[:=]\s*["']?[\w./+-]{12,}""",
)]
# Read by a person, and unchanged since. The notices of .NET name the authors of other software with their addresses.
approved = {
    ".github/pictures/disks-dark.png": "f71a145ea5c753648744a50d39a6c34da26b4c8ac664b94b2298d328b5944bad",
    ".github/pictures/disks-light.png": "a77a6a42deff57f306becc699aa2c88c1e79ac656e194927f1ad00ca40db40e1",
    "app/App.ico": "97102cb63775667de9e020df170faf5221734ef9ee243024bd49b034b2b66497",
    "licences/Runtime-notices.txt": "30223b42688d7bd349b4dcf0008ee14b4f2364a6a7fc504ee2e4276f873c7e20",
}


def scan(folder=Path(".")):
    for path in folder.iterdir():
        if path.is_symlink():
            raise SystemExit("Unexpected source link")
        if folder == Path(".") and path.name in {".git", "artifacts"}:
            continue
        if path.is_dir():
            if path.name in {"bin", "obj", "__pycache__"} or folder == Path(".") and path.match(".?*-work"):
                continue
            yield from scan(path)
        else:
            yield path


files = list(scan())
for path in files:
    name = path.as_posix()
    if name not in top and not sources.fullmatch(name):
        raise SystemExit(f"Review the unexpected file {name}")
    data = path.read_bytes()
    if name in approved:
        if sha256(data).hexdigest() != approved[name]:
            raise SystemExit(f"Review the changed file {name}")
        continue
    text = name + "\n" + data.decode("utf-8")
    if b"\0" in data or any(p.search(text) for p in restricted):
        raise SystemExit(f"Review privacy check in {name}")
print(f"Reviewed {len(files)} source files")
