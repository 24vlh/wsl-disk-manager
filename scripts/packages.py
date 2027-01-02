"""Fetches the packages of JSY Desktop into a folder and checks them: packages.py FOLDER. Files that are there already are only checked."""
from hashlib import sha256
from pathlib import Path
import re
import sys
from urllib.request import urlopen

VERSION = re.search(r"<JsyDesktop>(.+?)</JsyDesktop>", (Path(__file__).resolve().parent.parent/"Directory.Build.props").read_text())[1]
RELEASE = "v" + VERSION.partition(".build.")[0]
DIGESTS = {
    "JSY.Desktop.Wpf": "0333afc0e17a54da1dfb448e447bf112a13414b2c3f48bcd1fb06897843f4be3",
    "JSY.Desktop.Testing": "72a1cf99ddfb90dc62f88bcb309eac3c119541b68eddb8324884ec446dbe5876",
    "JSY.Desktop.Administrator": "f60627398935c2c3c9aa753558c699c71e86b3dbbdb3d0c6773397e4dca758dd",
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
