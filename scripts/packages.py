"""Fetches the packages of JSY Desktop into a folder and checks them: packages.py FOLDER. Files that are there already are only checked."""
from hashlib import sha256
from pathlib import Path
import re
import sys
from urllib.request import urlopen

VERSION = re.search(r"<JsyDesktop>(.+?)</JsyDesktop>", (Path(__file__).resolve().parent.parent/"Directory.Build.props").read_text())[1]
RELEASE = "v" + VERSION.partition(".build.")[0]
DIGESTS = {
    "JSY.Desktop.Wpf": "937d57c5494d7b706879ed87d97ad8bb676254e3d28cb5d52c41cdaa34f4038b",
    "JSY.Desktop.Testing": "357a2a6a31540ad5b9ec73af3966311734fe0349fa567e238aebc7eae1ca4d6b",
    "JSY.Desktop.Administrator": "3ecb77e026a43df2b448bd3f59cb8d96241f37befca148b7bbc10ae0e877b1dc",
}


def main():
    folder = Path(sys.argv[1])
    folder.mkdir(parents=True, exist_ok=True)
    for name, digest in DIGESTS.items():
        file = folder/f"{name}.{VERSION}.nupkg"
        if not file.exists():
            with urlopen(f"https://github.com/24vlh/jsy-desktop/releases/download/{RELEASE}/{file.name}", timeout=60) as response:
                payload = response.read(16 << 20)
            if sha256(payload).hexdigest() != digest:
                raise SystemExit(f"{file.name} is not the expected package")
            file.write_bytes(payload)
        elif sha256(file.read_bytes()).hexdigest() != digest:
            raise SystemExit(f"{file.name} is not the expected package")


if __name__ == "__main__":
    main()
