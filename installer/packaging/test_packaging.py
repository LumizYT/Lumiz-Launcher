#!/usr/bin/env python3
"""Tests isolés du packaging payload et des icônes.

Lancer : python3 -m unittest test_packaging -v
"""

from __future__ import annotations

import base64
import hashlib
import json
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
PACKAGE = HERE / "package_payload.py"
MAKE_ICONS = HERE / "make_icons.py"
REPO = HERE.parent.parent


def run(*args: str) -> subprocess.CompletedProcess:
    return subprocess.run(
        ["python3", str(PACKAGE), *args],
        capture_output=True, text=True, check=False)


class PackagingTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.build = self.root / "build-public"
        self.build.mkdir()
        (self.build / "Launcher.exe").write_bytes(
            b"MZ-faux-exe-de-test" + "https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports".encode("utf-16le")
            # Marqueurs des DLL natives embarquées dans le bundle
            # single-file (garde v0.9.7).
            + b"e_sqlite3.dll\x00D3DCompiler_47_cor3.dll\x00")
        (self.build / "Launcher.dll").write_bytes(b"dll")
        (self.build / "Launcher.pdb").write_bytes(b"pdb-a-exclure")
        (self.build / "assets").mkdir()
        (self.build / "assets" / "logo.png").write_bytes(b"png")
        self.uninstaller = self.root / "Uninstaller.exe"
        self.uninstaller.write_bytes(b"MZ-faux-desinstallateur")
        self.out = self.root / "dist"

    def tearDown(self) -> None:
        self.tmp.cleanup()

    def package(self, *extra: str) -> subprocess.CompletedProcess:
        return run(
            "--build-dir", str(self.build),
            "--version", "1.2.3",
            "--base-url", "https://example.org/launcher/",
            "--uninstaller-exe", str(self.uninstaller),
            "--out", str(self.out),
            *extra)

    def test_payload_and_manifest(self) -> None:
        result = self.package()
        self.assertEqual(result.returncode, 0, result.stderr)
        payload = self.out / "launcher-payload-1.2.3.zip"
        self.assertTrue(payload.is_file())
        with zipfile.ZipFile(payload) as archive:
            names = archive.namelist()
        self.assertIn("Launcher.exe", names)
        self.assertIn("Uninstaller.exe", names)
        self.assertNotIn("Uninstall Launcher.exe", names)
        self.assertIn("assets/logo.png", names)
        self.assertNotIn("Launcher.pdb", names)

        manifest = json.loads((self.out / "manifest.json").read_text())
        self.assertEqual(manifest["version"], "1.2.3")
        self.assertEqual(
            manifest["payloadUrl"],
            "https://example.org/launcher/launcher-payload-1.2.3.zip")
        self.assertEqual(
            manifest["sha256"],
            hashlib.sha256(payload.read_bytes()).hexdigest())
        self.assertEqual(manifest["sizeBytes"], payload.stat().st_size)
        # Aucun asset désinstallateur séparé : seulement dans le payload.
        self.assertFalse((self.out / "Uninstaller.exe").exists())
        self.assertEqual(manifest["uninstallerFileName"], "Uninstaller.exe")
        self.assertNotIn("uninstallerUrl", manifest)
        self.assertNotIn("uninstallerSha256", manifest)

    def test_deterministic_zip(self) -> None:
        self.assertEqual(self.package().returncode, 0)
        first = hashlib.sha256(
            (self.out / "launcher-payload-1.2.3.zip").read_bytes()).hexdigest()
        self.assertEqual(self.package().returncode, 0)
        second = hashlib.sha256(
            (self.out / "launcher-payload-1.2.3.zip").read_bytes()).hexdigest()
        self.assertEqual(first, second)

    def test_forbidden_mark_refused(self) -> None:
        mark = "lum" + "iz"
        (self.build / f"{mark}.cer").write_bytes(b"certificat")
        result = self.package()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(f"{mark}.cer", result.stderr)

    def test_placeholder_bug_endpoint_refused(self) -> None:
        (self.build / "Launcher.exe").write_bytes(
            b"MZ" + "https://example.invalid/launcher/bug-reports".encode("utf-16le"))
        result = self.package()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("placeholder", result.stderr)

    def test_missing_bug_endpoint_refused(self) -> None:
        (self.build / "Launcher.exe").write_bytes(b"MZ-sans-endpoint")
        result = self.package()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports", result.stderr)

    def test_missing_native_libraries_refused(self) -> None:
        # Régression v0.9.6 : natives ni embarquées ni à côté de
        # l'exe, l'app ne se lançait pas.
        (self.build / "Launcher.exe").write_bytes(
            b"MZ" + "https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports".encode("utf-16le"))
        result = self.package()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("e_sqlite3.dll", result.stderr)
        self.assertIn("IncludeNativeLibrariesForSelfExtract", result.stderr)

    def test_loose_native_libraries_accepted(self) -> None:
        (self.build / "Launcher.exe").write_bytes(
            b"MZ" + "https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports".encode("utf-16le"))
        for name in ("e_sqlite3.dll", "D3DCompiler_47_cor3.dll",
                     "PenImc_cor3.dll", "PresentationNative_cor3.dll",
                     "wpfgfx_cor3.dll", "vcruntime140_cor3.dll"):
            (self.build / name).write_bytes(b"native")
        result = self.package()
        self.assertEqual(result.returncode, 0, result.stderr)
        with zipfile.ZipFile(
                self.out / "launcher-payload-1.2.3.zip") as archive:
            self.assertIn("e_sqlite3.dll", archive.namelist())

    def test_missing_uninstaller_refused(self) -> None:
        result = run(
            "--build-dir", str(self.build),
            "--version", "1.2.3",
            "--base-url", "https://example.org/launcher/",
            "--out", str(self.out))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Uninstaller.exe", result.stderr)

    def test_missing_exe_refused(self) -> None:
        (self.build / "Launcher.exe").unlink()
        result = self.package()
        self.assertNotEqual(result.returncode, 0)

    def test_http_base_url_refused(self) -> None:
        result = run(
            "--build-dir", str(self.build), "--version", "1.0.0",
            "--base-url", "http://example.org/launcher/",
            "--out", str(self.out))
        self.assertNotEqual(result.returncode, 0)

    def test_signed_manifest_verifies_with_openssl(self) -> None:
        keys = self.root / "cles"
        result = run("--generate-signing-key", str(keys))
        self.assertEqual(result.returncode, 0, result.stderr)
        private_key = keys / "manifest-signing-key.pem"
        public_key = keys / "manifest-signing-key.pub.pem"
        self.assertTrue(private_key.is_file())
        self.assertTrue(public_key.is_file())
        # Régénérer par-dessus est refusé.
        self.assertNotEqual(run("--generate-signing-key", str(keys)).returncode, 0)

        result = self.package("--signing-key", str(private_key))
        self.assertEqual(result.returncode, 0, result.stderr)
        signature = base64.b64decode(
            (self.out / "manifest.json.sig").read_text().strip())
        sig_file = self.root / "sig.der"
        sig_file.write_bytes(signature)
        verify = subprocess.run(
            ["openssl", "dgst", "-sha256", "-verify", str(public_key),
             "-signature", str(sig_file), str(self.out / "manifest.json")],
            capture_output=True, text=True, check=False)
        self.assertEqual(verify.returncode, 0, verify.stderr)
        self.assertIn("Verified OK", verify.stdout)


class IconsTest(unittest.TestCase):
    def test_icons_distinct_from_each_other_and_from_app(self) -> None:
        installer = REPO / "installer/InstallLauncher/Assets/installer.ico"
        uninstaller = REPO / "installer/UninstallLauncher/Assets/uninstaller.ico"
        self.assertTrue(installer.is_file())
        self.assertTrue(uninstaller.is_file())
        hashes = {
            hashlib.sha256(installer.read_bytes()).hexdigest(),
            hashlib.sha256(uninstaller.read_bytes()).hexdigest(),
        }
        self.assertEqual(len(hashes), 2)
        # Icône historique de l'application (dossier existant du dépôt,
        # hors nouveaux dossiers installer/server/docs).
        app_icons = [
            icon for icon in REPO.glob("*/Assets/*.ico")
            if "installer" not in icon.parts
        ]
        for app_icon in app_icons:
            self.assertNotIn(
                hashlib.sha256(app_icon.read_bytes()).hexdigest(), hashes)

    def test_make_icons_regenerates(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            result = subprocess.run(
                ["python3", str(MAKE_ICONS), tmp],
                capture_output=True, text=True, check=False)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertTrue((Path(tmp) / "installer.ico").is_file())
            self.assertTrue((Path(tmp) / "uninstaller.ico").is_file())


if __name__ == "__main__":
    unittest.main()
