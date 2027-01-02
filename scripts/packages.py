"""Fetches the packages of JSY Desktop into a folder and checks them: packages.py FOLDER. Files that are there already are only checked."""
from hashlib import sha256
from pathlib import Path
import re
import sys
from urllib.request import urlopen

VERSION = re.search(r"<JsyDesktop>(.+?)</JsyDesktop>", (Path(__file__).resolve().parent.parent/"Directory.Build.props").read_text())[1]
RELEASE = "v" + VERSION.partition(".build.")[0]
DIGESTS = {
    "JSY.Desktop.Wpf": "e8d9da037e0e4a5e92653bfb26c9444882f55c487334738d16603da3d06614d8",
    "JSY.Desktop.Testing": "7cf0288122724e027a53bee09b4622a5c911ac9e26ff6f769f1dcdb1ab9aadf3",
    "JSY.Desktop.Administrator": "1778e3cda1b15ec2f6f6a710aff1b701b3f52fdec60ae8c02c2d59f29a479b42",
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
