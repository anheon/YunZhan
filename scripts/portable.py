"""Package a verified local build. Never glob a user's workspace or test output."""
from hashlib import sha256
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
NAME = "YunZhan-v1.4.1-win-x64.zip"
SETUP = "YunZhan-v1.4.1-Setup-x64.exe"
FILES = {
    "YunZhan.exe": ROOT / "build" / "YunZhan.exe",
    "LICENSE": ROOT / "LICENSE",
    "NOTICE.txt": ROOT / "NOTICE.txt",
    "GUIDE.md": ROOT / "docs" / "guide.md",
    "SECURITY.md": ROOT / "SECURITY.md",
    "THIRD_PARTY.md": ROOT / "THIRD_PARTY.md",
}


def package():
    if any(not path.is_file() or path.is_symlink() or ROOT not in path.resolve().parents
           for path in FILES.values()):
        raise ValueError("Unexpected or missing release input")
    files = {name: path.read_bytes() for name, path in FILES.items()}
    if (sha256(files["LICENSE"].replace(b"\r\n", b"\n")).hexdigest()
            != "8486a10c4393cee1c25392769ddd3b2d6c242d6ec7928e1414efff7dfb2f07ef"
            or b"SPDX-License-Identifier: AGPL-3.0-only" not in files["NOTICE.txt"]
            or b"MIT License" not in files["NOTICE.txt"]
            or b"https://github.com/anheon/YunZhan/tree/v1.4.1" not in files["NOTICE.txt"]):
        raise ValueError("Check license text, prior copyright notice and source link")
    exe = files["YunZhan.exe"]
    for resource in ("remote.py", "Art.xaml"):
        expected = (ROOT / "src" / resource).read_bytes().replace(b"\r\n", b"\n")
        if expected not in exe.replace(b"\r\n", b"\n"):
            raise ValueError(f"Executable resource mismatch: {resource}")
    if DIST.is_symlink() or DIST.resolve().parent != ROOT:
        raise ValueError("Unexpected release path")
    DIST.mkdir(exist_ok=True)
    archive = DIST / NAME
    with ZipFile(archive, "w", compression=ZIP_DEFLATED) as bundle:
        for name, content in files.items():
            bundle.writestr(name, content)
    with ZipFile(archive) as bundle:
        if bundle.namelist() != list(files) or bundle.testzip() is not None:
            raise ValueError("Unexpected ZIP contents")
        for name, content in files.items():
            if content != bundle.read(name):
                raise ValueError(f"Damaged file: {name}")
    installer = DIST / SETUP
    if installer.is_symlink() or not installer.read_bytes().startswith(b"MZ"):
        raise ValueError("Missing or invalid Windows installer")
    sums = f"{sha256(installer.read_bytes()).hexdigest()}  {SETUP}\n"
    sums += f"{sha256(archive.read_bytes()).hexdigest()}  {NAME}\n"
    sums += f"{sha256(exe).hexdigest()}  YunZhan.exe\n"
    (DIST / "SHA256SUMS.txt").write_text(sums, encoding="ascii", newline="\n")
    print(sums)


if __name__ == "__main__":
    package()
