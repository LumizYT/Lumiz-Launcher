#!/usr/bin/env python3
"""Tests isolés de l'endpoint (localhost, dossiers temporaires).

Lancer : python3 -m unittest test_server -v
"""

from __future__ import annotations

import json
import os
import tempfile
import threading
import unittest
import urllib.error
import urllib.request
from http.server import ThreadingHTTPServer
from pathlib import Path

# Configuration avant import du module serveur.
_TMP = tempfile.mkdtemp(prefix="launcher-endpoint-test-")
os.environ["LAUNCHER_PAYLOAD_DIR"] = str(Path(_TMP) / "payload")
os.environ["LAUNCHER_DATA_DIR"] = str(Path(_TMP) / "data")
os.environ["LAUNCHER_BUG_RATE_LIMIT"] = "3"
os.environ["LAUNCHER_BUG_RATE_WINDOW"] = "600"

import launcher_server  # noqa: E402


class EndpointTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        launcher_server.PAYLOAD_DIR.mkdir(parents=True, exist_ok=True)
        (launcher_server.PAYLOAD_DIR / "manifest.json").write_text(
            '{"version": "0.0.0-test"}', encoding="utf-8")
        (launcher_server.PAYLOAD_DIR / "payload.bin.zip").write_bytes(
            b"0123456789abcdef")
        (Path(_TMP) / "secret.txt").write_text("hors payload", encoding="utf-8")
        cls.server = ThreadingHTTPServer(("127.0.0.1", 0), launcher_server.Handler)
        cls.port = cls.server.server_address[1]
        cls.thread = threading.Thread(target=cls.server.serve_forever, daemon=True)
        cls.thread.start()

    @classmethod
    def tearDownClass(cls) -> None:
        cls.server.shutdown()
        cls.server.server_close()

    def url(self, path: str) -> str:
        return f"http://127.0.0.1:{self.port}{path}"

    def get(self, path: str, headers: dict | None = None):
        request = urllib.request.Request(self.url(path), headers=headers or {})
        try:
            with urllib.request.urlopen(request, timeout=5) as response:
                return response.status, response.read(), response.headers
        except urllib.error.HTTPError as error:
            return error.code, error.read(), error.headers

    def post_bug(self, payload: object, raw: bytes | None = None):
        body = raw if raw is not None else json.dumps(payload).encode()
        request = urllib.request.Request(
            self.url("/launcher/bug-reports"), data=body, method="POST",
            headers={"Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(request, timeout=5) as response:
                return response.status, json.loads(response.read())
        except urllib.error.HTTPError as error:
            return error.code, json.loads(error.read())

    def test_health(self) -> None:
        status, body, _ = self.get("/health")
        self.assertEqual(status, 200)
        self.assertEqual(json.loads(body)["status"], "ok")

    def test_manifest_served(self) -> None:
        status, body, _ = self.get("/launcher/manifest.json")
        self.assertEqual(status, 200)
        self.assertEqual(json.loads(body)["version"], "0.0.0-test")

    def test_range_request(self) -> None:
        status, body, headers = self.get(
            "/launcher/payload.bin.zip", {"Range": "bytes=4-7"})
        self.assertEqual(status, 206)
        self.assertEqual(body, b"4567")
        self.assertEqual(headers["Content-Range"], "bytes 4-7/16")

    def test_traversal_refused(self) -> None:
        for path in ("/launcher/../secret.txt",
                     "/launcher/%2e%2e%2fsecret.txt",
                     "/launcher/sous/manifest.json",
                     "/launcher/.hidden.json",
                     "/launcher/manifest.json.exe.bak",
                     "/autre"):
            status, _, _ = self.get(path)
            self.assertEqual(status, 404, path)

    def bug_payload(self, index: int) -> dict:
        return {
            "schemaVersion": 1,
            "reportId": f"3f6b2c1e-0000-4000-8000-{index:012d}",
            "appVersion": "0.9.0",
            "flavor": "public",
            "message": f"bug {index}",
            "submittedAtUtc": "2026-12-24T09:00:00Z",
        }

    def test_bug_report_dedupe_and_rate_limit(self) -> None:
        # Limite configurée à 3 pour les tests.
        for index in range(3):
            status, body = self.post_bug(self.bug_payload(index))
            self.assertEqual(status, 201)
            self.assertEqual(body["reportId"], self.bug_payload(index)["reportId"])
        # Retry idempotent du même rapport : accepté, pas de doublon,
        # même rate-limit atteint.
        status, _ = self.post_bug(self.bug_payload(0))
        self.assertEqual(status, 201)
        # Nouveau rapport au-delà de la limite : 429.
        status, _ = self.post_bug(self.bug_payload(99))
        self.assertEqual(status, 429)

        stored = (launcher_server.DATA_DIR / "bug-reports.jsonl").read_text(
            encoding="utf-8").strip().splitlines()
        self.assertEqual(len(stored), 3)
        first = json.loads(stored[0])
        self.assertEqual(first["message"], "bug 0")
        self.assertNotIn("127.0.0.1", stored[0])  # source hashée, jamais en clair

    def test_bug_report_validation(self) -> None:
        valid = self.bug_payload(7)
        self.assertIsNotNone(launcher_server.validate_bug_payload(valid))
        # Champ inconnu ignoré (compatibilité ascendante).
        self.assertIsNotNone(launcher_server.validate_bug_payload(
            {**valid, "champFutur": 123}))
        for broken in (
            {**valid, "schemaVersion": 2},
            {**valid, "reportId": "pas-un-uuid"},
            {**valid, "flavor": "autre"},
            {**valid, "message": ""},
            {**valid, "message": "x" * 4001},
            {**valid, "appVersion": ""},
            {k: v for k, v in valid.items() if k != "submittedAtUtc"},
            "texte",
        ):
            self.assertIsNone(
                launcher_server.validate_bug_payload(broken), broken)

    def test_modes_separation(self) -> None:
        original = launcher_server.MODE
        try:
            launcher_server.MODE = "download"
            status, _, _ = self.get("/launcher/manifest.json")
            self.assertEqual(status, 200)
            status, _ = self.post_bug(self.bug_payload(50))
            self.assertEqual(status, 404)
            launcher_server.MODE = "bugreport"
            status, _, _ = self.get("/launcher/manifest.json")
            self.assertEqual(status, 404)
            status, body, _ = self.get("/health")
            self.assertEqual(status, 200)
        finally:
            launcher_server.MODE = original

    # ---- Admin v0.9.1 : mode séparé, jamais public ----

    def admin_request(self, method, path, token=None, payload=None):
        body = json.dumps(payload).encode() if payload is not None else None
        headers = {"Content-Type": "application/json"}
        if token:
            headers["Authorization"] = f"Bearer {token}"
        request = urllib.request.Request(
            self.url(path), data=body, method=method, headers=headers)
        try:
            with urllib.request.urlopen(request, timeout=5) as response:
                return response.status, json.loads(response.read())
        except urllib.error.HTTPError as error:
            return error.code, json.loads(error.read())

    def test_admin_absent_des_modes_publics(self) -> None:
        original = launcher_server.MODE
        try:
            for mode in ("all", "download", "bugreport"):
                launcher_server.MODE = mode
                status, _ = self.admin_request(
                    "GET", "/launcher/admin/bug-reports",
                    token="x" * 40)
                self.assertEqual(status, 404, mode)
        finally:
            launcher_server.MODE = original

    def test_admin_auth_lecture_et_statut_sans_suppression(self) -> None:
        original_mode = launcher_server.MODE
        original_token = launcher_server.ADMIN_TOKEN
        token = "t" * 40
        try:
            # Un rapport stocké directement (hors rate-limit HTTP).
            payload = launcher_server.validate_bug_payload(
                self.bug_payload(777))
            launcher_server.store_bug_report("127.0.0.1", payload)
            launcher_server.MODE = "admin"
            launcher_server.ADMIN_TOKEN = token
            # Sans token / mauvais token : refusé.
            status, _ = self.admin_request(
                "GET", "/launcher/admin/bug-reports")
            self.assertEqual(status, 401)
            status, _ = self.admin_request(
                "GET", "/launcher/admin/bug-reports", token="mauvais")
            self.assertEqual(status, 401)
            # Avec token : lecture, aucun hash source exposé.
            status, body = self.admin_request(
                "GET", "/launcher/admin/bug-reports", token=token)
            self.assertEqual(status, 200)
            mine = [r for r in body["reports"]
                    if r["reportId"] == payload["reportId"]]
            self.assertEqual(len(mine), 1)
            self.assertEqual(mine[0]["status"], "new")
            self.assertNotIn("sourceHash", mine[0])
            # Statique et POST public refusés en mode admin.
            status, _, _ = self.get("/launcher/manifest.json")
            self.assertEqual(status, 404)
            # Marquer résolu : statut changé, rapport toujours là.
            status, _ = self.admin_request(
                "PATCH",
                f"/launcher/admin/bug-reports/{payload['reportId']}",
                token=token, payload={"status": "resolved"})
            self.assertEqual(status, 200)
            status, body = self.admin_request(
                "GET", "/launcher/admin/bug-reports", token=token)
            mine = [r for r in body["reports"]
                    if r["reportId"] == payload["reportId"]]
            self.assertEqual(mine[0]["status"], "resolved")
            # Suppression impossible via l'API admin.
            status, _ = self.admin_request(
                "PATCH",
                f"/launcher/admin/bug-reports/{payload['reportId']}",
                token=token, payload={"status": "deleted"})
            self.assertEqual(status, 400)
        finally:
            launcher_server.MODE = original_mode
            launcher_server.ADMIN_TOKEN = original_token
            # Nettoyage du rapport de test admin (dossier temporaire
            # des tests uniquement) pour ne pas fausser les comptes.
            store = launcher_server.DATA_DIR / "bug-reports.jsonl"
            if store.is_file():
                kept = [line for line in store.read_text(
                    encoding="utf-8").splitlines()
                    if "000000000777" not in line]
                store.write_text(
                    "\n".join(kept) + ("\n" if kept else ""),
                    encoding="utf-8")



if __name__ == "__main__":
    unittest.main()
