"""Plan on Windows, then publish only the tested main push from GitHub Actions."""
import os
import re
import subprocess
import sys
from hashlib import sha256
from pathlib import Path
from zipfile import ZipFile

INSTALLER = "installer/YunZhan.nsi"
VERSION = r"(?:0|[1-9]\d*)(?:\.(?:0|[1-9]\d*)){2}"


def version(text):
    value, = re.findall(r'^!define VERSION "(' + VERSION + r')"$', text, re.MULTILINE)
    return value


def numbers(value):
    return tuple(map(int, value.split(".")))


def plan(current, before):
    if not re.fullmatch("[0-9a-f]{40}", before):
        raise ValueError("Missing or invalid previous push SHA")
    if before == "0" * 40:
        return None
    previous = subprocess.check_output(
        ["git", "show", f"{before}:{INSTALLER}"], encoding="utf-8")
    if numbers(current) > numbers(version(previous)):
        return "v" + current
    return None


def notes(tag, changelog):
    section = re.search(r"^## " + re.escape(tag) + r"\n(.*?)(?=^## |\Z)",
                        changelog, re.MULTILINE | re.DOTALL)
    if not section or not section[1].strip():
        raise ValueError(f"Missing release notes for {tag}")
    return (section[1].strip() + "\n\n"
            "### Windows x64\n\n"
            "- 安装版请选择 `Setup-x64.exe` 结尾的文件，便携版请选择 `win-x64.zip` 结尾的文件。\n"
            "- 两个版本均附带 `SOURCE.zip`。程序尚未签名，请对照 `SHA256SUMS.txt` 校验下载文件。\n")


def verify(tag, dist):
    setup = dist / f"YunZhan-{tag}-Setup-x64.exe"
    portable = dist / f"YunZhan-{tag}-win-x64.zip"
    sums = dist / "SHA256SUMS.txt"
    files = [setup, portable, sums]
    if any(not p.is_file() or p.is_symlink() for p in files):
        raise ValueError("Missing or redirected release files")
    with ZipFile(portable) as archive:
        exe = archive.read("YunZhan.exe")
    expected = "".join(f"{sha256(p.read_bytes()).hexdigest()}  {p.name}\n"
                       for p in (setup, portable))
    expected += f"{sha256(exe).hexdigest()}  YunZhan.exe\n"
    if sums.read_text(encoding="ascii") != expected:
        raise ValueError("Release checksum mismatch")
    return files


def existing(repo, route, field):
    return subprocess.check_output(
        ["gh", "api", "--paginate", f"repos/{repo}/{route}?per_page=100",
         "--jq", f".[].{field}"], encoding="utf-8").splitlines()


def publish(tag, repo, commit, files, body):
    # Include unpublished drafts. Never edit releases, replace assets or move tags.
    releases = existing(repo, "releases", "tag_name")
    tags = existing(repo, "tags", "name")
    if tag in tags and tag not in releases:
        raise RuntimeError(f"{tag} exists without a release. Verify its commit and assets manually. No tags were changed.")
    if any(re.fullmatch("v" + VERSION, t) and numbers(t[1:]) >= numbers(tag[1:])
           for t in releases + tags):
        print(f"Skipping {tag}: same or newer version already exists.")
        return
    subprocess.run(["gh", "release", "create", tag, "--repo", repo, "--target", commit,
                    "--title", f"云栈 {tag}", "--notes-file", "-", *map(str, files)],
                   input=body, encoding="utf-8", check=True)


def main(mode):
    current = version(Path(INSTALLER).read_text(encoding="utf-8"))
    tag = "v" + current
    if mode == "plan":
        if plan(current, os.environ["BEFORE"]):
            with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
                print(f"tag={tag}", file=output)
        else:
            print("No version increase. Skipping release.")
        return
    files = verify(tag, Path("dist"))
    body = notes(tag, Path("CHANGELOG.md").read_text(encoding="utf-8"))
    if mode == "check":
        if "GITHUB_OUTPUT" in os.environ:
            with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
                print(f"version={tag}", file=output)
        print(f"Verified {tag} files and release notes.")
    elif mode == "publish":
        if os.environ["RELEASE_TAG"] != tag:
            raise ValueError("Release plan differs from checkout")
        publish(tag, os.environ["GITHUB_REPOSITORY"], os.environ["GITHUB_SHA"], files, body)
    else:
        raise ValueError("Use check, plan or publish")


if __name__ == "__main__":
    main(*sys.argv[1:])
