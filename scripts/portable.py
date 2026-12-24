"""Package a verified local build. Never glob a user's workspace or test output."""
from hashlib import sha256
from pathlib import Path
import sys
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
NAME = "YunZhan-v3.2.0-win-x64.zip"
SETUP = "YunZhan-v3.2.0-Setup-x64.exe"
FILES = {
    "YunZhan.exe": ROOT / "build" / "YunZhan.exe",
    "LICENSE": ROOT / "LICENSE",
    "SOURCE.zip": ROOT / "build" / "SOURCE.zip",
    "NOTICE.txt": ROOT / "NOTICE.txt",
    "GUIDE.md": ROOT / "docs" / "guide.md",
    "SECURITY.md": ROOT / "SECURITY.md",
    "THIRD_PARTY.md": ROOT / "THIRD_PARTY.md",
}


# Explicit paths only. Untracked profiles and build output must never be archived.
SOURCES = """
.gitattributes .gitignore .github/ISSUE_TEMPLATE/bug_report.md
.github/ISSUE_TEMPLATE/feature_request.md .github/pull_request_template.md
.github/workflows/ci.yml CHANGELOG.md CONTRIBUTING.md LICENSE NOTICE.txt
README.md SECURITY.md THIRD_PARTY.md build.ps1 docs/guide.md docs/preview.png
docs/testing.md installer/YunZhan.nsi scripts/get-nsis.ps1 scripts/package.ps1
scripts/portable.py scripts/release.py src/Art.xaml src/Engine.cs src/Shell.cs src/YunZhan.ico
src/icon.ps1 src/remote.py tests/Test.cs tests/installer.ps1 tests/test_remote.py
tests/test_release.py tests/check_cores.py
src/Backup.cs src/Client.cs src/DataCenter.cs src/History.cs src/Operations.cs src/Online.cs src/ProfilePolicy.cs src/Subscription.cs src/Supervision.cs
src/Protocols.cs src/SshIdentity.cs src/SshKeyFile.cs src/SshPrompt.cs src/LoginMemory.cs src/Health.cs src/Guide.cs src/NodeImport.cs src/Share.cs src/QrEncoder.cs src/SpeedTest.cs src/Workspace.cs src/Updates.cs
""".split()


def source_files():
    for name in SOURCES:
        path = ROOT / name
        if not path.is_file() or path.resolve() != path:
            raise ValueError(f"Missing or redirected source: {name}")
        yield name, path.read_bytes()


def make_source():
    dst = FILES["SOURCE.zip"]
    if dst.resolve() != dst:
        raise ValueError("Unexpected source archive location")
    with ZipFile(dst, "w", compression=ZIP_DEFLATED) as archive:
        for name, data in source_files():
            archive.writestr(name, data)


def package():
    if any(not path.is_file() or path.is_symlink() or ROOT not in path.resolve().parents
           for path in FILES.values()):
        raise ValueError("Unexpected or missing release input")
    files = {name: path.read_bytes() for name, path in FILES.items()}
    if (sha256(files["LICENSE"].replace(b"\r\n", b"\n")).hexdigest()
            != "8486a10c4393cee1c25392769ddd3b2d6c242d6ec7928e1414efff7dfb2f07ef"
            or b"SPDX-License-Identifier: AGPL-3.0-only" not in files["NOTICE.txt"]
            or b"MIT License" not in files["NOTICE.txt"]
            or b"SOURCE.zip" not in files["NOTICE.txt"]):
        raise ValueError("Check license text, prior copyright notice and source link")
    with ZipFile(FILES["SOURCE.zip"]) as z:
        if z.namelist() != SOURCES or any(z.read(n) != b for n, b in source_files()):
            raise ValueError("Source archive does not match build inputs")
    exe = files["YunZhan.exe"]
    if files["GUIDE.md"] not in exe:
        raise ValueError("The built-in guide must match the packaged manual")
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
    if sys.argv[1:] == ["--source"]:
        make_source()
    else:
        package()
