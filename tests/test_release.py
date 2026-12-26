"""Offline tests only. Never call the live Releases API."""
from hashlib import sha256
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import release


class ReleaseTest(unittest.TestCase):
    @patch("release.subprocess.check_output", return_value='!define VERSION "1.9.0"\n')
    def test_compare_numeric_versions_against_push_base(self, read):
        before = "1" * 40
        self.assertEqual(release.plan("1.10.0", before), "v1.10.0")
        self.assertEqual(read.call_args.args[0], ["git", "show", before + ":" + release.INSTALLER])
        self.assertIsNone(release.plan("1.9.0", before))
        self.assertIsNone(release.plan("1.8.9", before))
        self.assertIsNone(release.plan("2.0.0", "0" * 40))

    def test_malformed_version(self):
        for bad in ["1.2", "01.2.3", "1.2.3-beta", "1.2.3 extra"]:
            with self.assertRaises(ValueError):
                release.version(f'!define VERSION "{bad}"')

    def test_only_current_notes(self):
        log = "## v1.5.0\n\nNew\n\n## v1.4.1\n\nOld"
        body = release.notes("v1.5.0", log)
        self.assertIn("New", body)
        self.assertNotIn("Old", body)
        with self.assertRaises(ValueError):
            release.notes("v1.6.0", log)

    def test_only_verified_assets(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            setup = root / "YunZhan-v1.5.0-Setup-x64.exe"
            portable = root / "YunZhan-v1.5.0-win-x64.zip"
            sums = root / "SHA256SUMS.txt"
            (root / "YunZhan-v1.4.1-win-x64.zip").write_bytes(b"old")
            setup.write_bytes(b"setup")
            with ZipFile(portable, "w") as archive:
                archive.writestr("YunZhan.exe", b"app")
            sums.write_text(f"{sha256(b'setup').hexdigest()}  {setup.name}\n"
                            f"{sha256(portable.read_bytes()).hexdigest()}  {portable.name}\n"
                            f"{sha256(b'app').hexdigest()}  YunZhan.exe\n", encoding="ascii")
            self.assertEqual(release.verify("v1.5.0", root), [setup, portable, sums])
            setup.write_bytes(b"changed")
            with self.assertRaises(ValueError):
                release.verify("v1.5.0", root)

    @patch("release.subprocess.run")
    @patch("release.subprocess.check_output")
    def test_no_overwrite_or_downgrade(self, read, create):
        for releases, tags in [("v1.5.0", ""), ("", "v1.5.1"), ("v1.10.0", "v1.4.1")]:
            read.side_effect = [releases, tags]
            release.publish("v1.5.0", "owner/repo", "sha", [], "notes")
            create.assert_not_called()

    @patch("release.subprocess.run")
    @patch("release.subprocess.check_output", side_effect=subprocess.CalledProcessError(1, "gh"))
    def test_api_failure_stops_publication(self, read, create):
        with self.assertRaises(subprocess.CalledProcessError):
            release.publish("v1.5.0", "owner/repo", "sha", [], "notes")
        create.assert_not_called()

    @patch("release.subprocess.run")
    @patch("release.subprocess.check_output", side_effect=["", "v1.5.0\n"])
    def test_incomplete_publication_requires_review(self, read, create):
        with self.assertRaisesRegex(RuntimeError, "without a release"):
            release.publish("v1.5.0", "owner/repo", "abc", [], "notes")
        create.assert_not_called()

    @patch("release.subprocess.run")
    @patch("release.subprocess.check_output", return_value="v1.4.1\n")
    def test_create_at_tested_commit(self, read, create):
        files = ["setup.exe", "portable.zip", "SHA256SUMS.txt"]
        release.publish("v1.5.0", "owner/repo", "abc", files, "notes")
        create.assert_called_once()
        command = create.call_args.args[0]
        self.assertEqual(command[:4], ["gh", "release", "create", "v1.5.0"])
        self.assertEqual(command[command.index("--target") + 1], "abc")
        self.assertEqual(command[-3:], files)
        self.assertEqual(create.call_args.kwargs["input"], "notes")


if __name__ == "__main__":
    unittest.main()
