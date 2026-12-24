#!/usr/bin/env python3
"""Endpoint isolé de distribution publique de Launcher.

Bibliothèque standard uniquement, aucune dépendance. Deux rôles :

1. Fichiers statiques de distribution (lecture seule) depuis un
   dossier payload : manifeste, payload zip, installateur,
   désinstallateur, signature. Aucun listing, aucun chemin libre :
   seuls des noms de fichiers simples sont servis.
2. Rapport de bug : POST /launcher/bug-reports, conforme au
   contrat v1 (docs/bug-report-contract.md) : schéma validé,
   déduplication par reportId, JSON borné à 16 Kio, rate-limité
   par adresse source et globalement, stocké en JSON Lines dans le
   dossier data. L'adresse source n'est pas stockée en clair
   (hash SHA-256), le message n'est jamais journalisé.

Par défaut, écoute sur 127.0.0.1 uniquement : rien n'est exposé au
réseau. L'exposition publique éventuelle (hébergement, reverse
proxy HTTPS, décision d'ouverture) est un choix séparé et explicite,
documenté dans docs/DISTRIBUTION-PUBLIQUE.md. Ce serveur ne touche
à aucun autre service de la machine.

Configuration par variables d'environnement :
    LAUNCHER_BIND            défaut 127.0.0.1
    LAUNCHER_PORT            défaut 8765
    LAUNCHER_PAYLOAD_DIR     défaut ./payload (à côté du script)
    LAUNCHER_DATA_DIR        défaut ./data
    LAUNCHER_BUG_RATE_LIMIT  rapports max par fenêtre et par source (défaut 5)
    LAUNCHER_BUG_RATE_WINDOW fenêtre en secondes (défaut 600)
    LAUNCHER_BUG_GLOBAL_LIMIT rapports max par fenêtre, toutes sources (défaut 100)
    LAUNCHER_MODE            all (défaut, tests privés), download
                             (GET statique seul, aucun POST),
                             bugreport (POST rapports seul, aucun
                             fichier statique) ou admin (lecture
                             authentifiée des rapports, v0.9.1) :
                             séparation prévue pour l'exposition
                             publique isolée. L'admin n'existe QUE
                             en mode admin : les modes publics
                             répondent 404 sur ses chemins.
    LAUNCHER_ADMIN_TOKEN     token Bearer admin (mode admin
                             seulement, jamais dans le code)
"""

from __future__ import annotations

import hashlib
import hmac
import ipaddress
import json
import os
import re
import threading
import time
import uuid
from collections import defaultdict, deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, unquote, urlparse

BASE_DIR = Path(__file__).resolve().parent
PAYLOAD_DIR = Path(os.environ.get("LAUNCHER_PAYLOAD_DIR", BASE_DIR / "payload"))
DATA_DIR = Path(os.environ.get("LAUNCHER_DATA_DIR", BASE_DIR / "data"))
BIND = os.environ.get("LAUNCHER_BIND", "127.0.0.1")
PORT = int(os.environ.get("LAUNCHER_PORT", "8765"))
RATE_LIMIT = int(os.environ.get("LAUNCHER_BUG_RATE_LIMIT", "5"))
RATE_WINDOW = int(os.environ.get("LAUNCHER_BUG_RATE_WINDOW", "600"))
GLOBAL_LIMIT = int(os.environ.get("LAUNCHER_BUG_GLOBAL_LIMIT", "100"))
MODE = os.environ.get("LAUNCHER_MODE", "all")
ADMIN_TOKEN = os.environ.get("LAUNCHER_ADMIN_TOKEN", "")
if MODE not in ("all", "download", "bugreport", "admin"):
    raise SystemExit(f"LAUNCHER_MODE invalide : {MODE}")

MAX_BUG_BODY = 16 * 1024
MAX_FIELD = 4000

# Noms de fichiers servis : simples, sans dossier, extensions connues.
ALLOWED_FILE = re.compile(
    r"^[A-Za-z0-9][A-Za-z0-9 ._-]*\.(json|sig|zip|exe|txt)$")
CONTENT_TYPES = {
    ".json": "application/json; charset=utf-8",
    ".sig": "text/plain; charset=utf-8",
    ".zip": "application/zip",
    ".exe": "application/octet-stream",
    ".txt": "text/plain; charset=utf-8",
}


class RateLimiter:
    """Fenêtre glissante par source, en mémoire."""

    def __init__(self, limit: int, window_seconds: int) -> None:
        self.limit = limit
        self.window = window_seconds
        self._events: dict[str, deque[float]] = defaultdict(deque)
        self._lock = threading.Lock()

    def allow(self, key: str, now: float | None = None) -> bool:
        now = time.monotonic() if now is None else now
        with self._lock:
            events = self._events[key]
            while events and events[0] <= now - self.window:
                events.popleft()
            if len(events) >= self.limit:
                return False
            events.append(now)
            return True


RATE_LIMITER = RateLimiter(RATE_LIMIT, RATE_WINDOW)
GLOBAL_LIMITER = RateLimiter(GLOBAL_LIMIT, RATE_WINDOW)
STORE_LOCK = threading.Lock()


def known_report_ids() -> set[str]:
    """reportId déjà stockés (déduplication des retries client)."""
    path = DATA_DIR / "bug-reports.jsonl"
    ids: set[str] = set()
    if path.is_file():
        for line in path.read_text(encoding="utf-8").splitlines():
            try:
                record = json.loads(line)
            except ValueError:
                continue
            if isinstance(record, dict) and isinstance(record.get("reportId"), str):
                ids.add(record["reportId"])
    return ids


def store_bug_report(source_ip: str, payload: dict) -> bool:
    """Stocke le rapport. Retourne False si reportId déjà connu
    (retry idempotent : rien n'est stocké en double)."""
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    with STORE_LOCK:
        if payload["reportId"] in known_report_ids():
            return False
        record = {
            "reportId": payload["reportId"],
            "receivedAtUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
            "sourceHash": hashlib.sha256(source_ip.encode()).hexdigest()[:16],
            "schemaVersion": payload["schemaVersion"],
            "appVersion": payload["appVersion"],
            "flavor": payload["flavor"],
            "message": payload["message"],
            "submittedAtUtc": payload["submittedAtUtc"],
        }
        with (DATA_DIR / "bug-reports.jsonl").open("a", encoding="utf-8") as handle:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")
    return True


def validate_bug_payload(data: object) -> dict | None:
    """Validation stricte du contrat v1. Tout champ inconnu est
    ignoré (compatibilité ascendante), aucune donnée supplémentaire
    n'est exigée ni conservée."""
    if not isinstance(data, dict):
        return None
    if data.get("schemaVersion") != 1:
        return None
    report_id = data.get("reportId")
    if not isinstance(report_id, str):
        return None
    try:
        report_id = str(uuid.UUID(report_id))
    except ValueError:
        return None
    app_version = data.get("appVersion")
    if not isinstance(app_version, str) or not app_version.strip() \
            or len(app_version) > 64:
        return None
    if data.get("flavor") != "public":
        return None
    message = data.get("message")
    if not isinstance(message, str) or not message.strip() \
            or len(message) > MAX_FIELD:
        return None
    submitted = data.get("submittedAtUtc")
    if not isinstance(submitted, str) or not submitted.strip() \
            or len(submitted) > 64:
        return None
    return {
        "schemaVersion": 1,
        "reportId": report_id,
        "appVersion": app_version.strip(),
        "flavor": "public",
        "message": message.strip(),
        "submittedAtUtc": submitted.strip(),
    }


ADMIN_STATUSES = ("read", "resolved")


def load_report_statuses() -> dict[str, str]:
    path = DATA_DIR / "bug-report-status.json"
    if path.is_file():
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            if isinstance(data, dict):
                return {k: v for k, v in data.items()
                        if isinstance(k, str) and v in ADMIN_STATUSES}
        except ValueError:
            pass
    return {}


def admin_reports(limit: int = 100) -> list[dict]:
    """Rapports pour la vue admin Liam : texte + version +
    horodatages + statut. Le hash source n'est jamais exposé,
    aucun champ perso n'existe dans le stockage."""
    statuses = load_report_statuses()
    path = DATA_DIR / "bug-reports.jsonl"
    reports = []
    if path.is_file():
        for line in path.read_text(encoding="utf-8").splitlines():
            try:
                record = json.loads(line)
            except ValueError:
                continue
            if not isinstance(record, dict):
                continue
            report_id = record.get("reportId")
            if not isinstance(report_id, str):
                continue
            reports.append({
                "reportId": report_id,
                "appVersion": record.get("appVersion", ""),
                "message": record.get("message", ""),
                "submittedAtUtc": record.get("submittedAtUtc", ""),
                "receivedAtUtc": record.get("receivedAtUtc", ""),
                "status": statuses.get(report_id, "new"),
            })
    reports.reverse()  # plus récents d'abord
    return reports[:max(1, min(limit, 500))]


def set_report_status(report_id: str, status: str) -> bool:
    """Marquer lu/résolu : statut séparé, rapport jamais supprimé."""
    if status not in ADMIN_STATUSES:
        return False
    try:
        report_id = str(uuid.UUID(report_id))
    except ValueError:
        return False
    with STORE_LOCK:
        if report_id not in known_report_ids():
            return False
        statuses = load_report_statuses()
        statuses[report_id] = status
        DATA_DIR.mkdir(parents=True, exist_ok=True)
        tmp = DATA_DIR / "bug-report-status.json.tmp"
        tmp.write_text(json.dumps(statuses, ensure_ascii=False),
                       encoding="utf-8")
        tmp.replace(DATA_DIR / "bug-report-status.json")
    return True


def is_private_admin_source(source_ip: str) -> bool:
    """Admin boucle locale ou Tailscale (100.64.0.0/10) seulement."""
    try:
        ip = ipaddress.ip_address(source_ip)
    except ValueError:
        return False
    return ip.is_loopback or ip in ipaddress.ip_network("100.64.0.0/10")



class Handler(BaseHTTPRequestHandler):
    server_version = "LauncherEndpoint/1.0"
    protocol_version = "HTTP/1.1"

    # Journal sobre : méthode, chemin, statut. Jamais d'adresse
    # source ni de contenu de rapport dans les logs.
    def log_message(self, format: str, *args: object) -> None:
        print(f"{self.command} {urlparse(self.path).path} "
              f"{args[1] if len(args) > 1 else ''}", flush=True)

    def _send_json(self, status: int, payload: dict) -> None:
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def do_GET(self) -> None:
        self._handle_get(head=False)

    def do_HEAD(self) -> None:
        self._handle_get(head=True)

    def _admin_authorized(self) -> bool:
        # Admin uniquement en mode admin séparé : les services
        # publics (download/bugreport/all) ne l'exposent jamais.
        if MODE != "admin" or len(ADMIN_TOKEN) < 32:
            return False
        if not is_private_admin_source(self.client_address[0]):
            return False
        header = self.headers.get("Authorization", "")
        if not header.startswith("Bearer "):
            return False
        return hmac.compare_digest(header[7:].strip(), ADMIN_TOKEN)

    def _handle_get(self, head: bool) -> None:
        parsed = urlparse(self.path)
        path = unquote(parsed.path)
        if path == "/launcher/admin/bug-reports":
            if MODE != "admin":
                self._send_json(404, {"error": "not found"})
                return
            if not self._admin_authorized():
                self._send_json(401, {"error": "unauthorized"})
                return
            try:
                limit = int(parse_qs(parsed.query).get("limit", ["100"])[0])
            except ValueError:
                limit = 100
            self._send_json(200, {"reports": admin_reports(limit)})
            return
        if MODE == "admin" and path not in ("/", "/health"):
            self._send_json(404, {"error": "not found"})
            return
        if path in ("/", "/health"):
            self._send_json(200, {"status": "ok", "service": "launcher-endpoint"})
            return
        if path.startswith("/launcher/"):
            if MODE == "bugreport":
                self._send_json(404, {"error": "not found"})
                return
            self._serve_payload_file(path[len("/launcher/"):], head)
            return
        self._send_json(404, {"error": "not found"})

    def _serve_payload_file(self, name: str, head: bool) -> None:
        # Nom simple uniquement : ni dossier, ni remontée, ni fichier caché.
        if "/" in name or "\\" in name or name.startswith(".") \
                or not ALLOWED_FILE.match(name):
            self._send_json(404, {"error": "not found"})
            return
        file_path = (PAYLOAD_DIR / name).resolve()
        if PAYLOAD_DIR.resolve() not in file_path.parents or not file_path.is_file():
            self._send_json(404, {"error": "not found"})
            return

        size = file_path.stat().st_size
        etag = f'"{hashlib.sha256(file_path.read_bytes()).hexdigest()[:32]}"' \
            if size <= 1024 * 1024 else f'"{size}-{int(file_path.stat().st_mtime)}"'
        if self.headers.get("If-None-Match") == etag:
            self.send_response(304)
            self.send_header("ETag", etag)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return

        start, end, status = 0, size - 1, 200
        range_header = self.headers.get("Range", "")
        match = re.match(r"bytes=(\d*)-(\d*)$", range_header.strip())
        if match and size > 0:
            start = int(match.group(1)) if match.group(1) else 0
            end = int(match.group(2)) if match.group(2) else size - 1
            if start > end or start >= size:
                self.send_response(416)
                self.send_header("Content-Range", f"bytes */{size}")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            end = min(end, size - 1)
            status = 206

        length = end - start + 1 if size > 0 else 0
        self.send_response(status)
        self.send_header(
            "Content-Type",
            CONTENT_TYPES.get(file_path.suffix.lower(), "application/octet-stream"))
        self.send_header("Content-Length", str(length))
        self.send_header("ETag", etag)
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("X-Content-Type-Options", "nosniff")
        if status == 206:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.end_headers()
        if head or length == 0:
            return
        with file_path.open("rb") as handle:
            handle.seek(start)
            remaining = length
            while remaining > 0:
                chunk = handle.read(min(1024 * 256, remaining))
                if not chunk:
                    break
                self.wfile.write(chunk)
                remaining -= len(chunk)

    def do_PATCH(self) -> None:
        path = unquote(urlparse(self.path).path)
        prefix = "/launcher/admin/bug-reports/"
        if MODE != "admin" or not path.startswith(prefix):
            self._send_json(404, {"error": "not found"})
            return
        if not self._admin_authorized():
            self._send_json(401, {"error": "unauthorized"})
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            length = 0
        if length <= 0 or length > 1024:
            self._send_json(413, {"error": "body size invalid"})
            return
        try:
            data = json.loads(self.rfile.read(length).decode("utf-8"))
        except (ValueError, UnicodeDecodeError):
            self._send_json(400, {"error": "invalid json"})
            return
        status = data.get("status") if isinstance(data, dict) else None
        if status not in ADMIN_STATUSES:
            self._send_json(400, {"error": "invalid status"})
            return
        if not set_report_status(path[len(prefix):], status):
            self._send_json(404, {"error": "not found"})
            return
        self._send_json(200, {"reportId": path[len(prefix):],
                              "status": status})

    def do_POST(self) -> None:
        path = unquote(urlparse(self.path).path)
        if MODE in ("download", "admin") or path not in ("/launcher/bug-reports", "/api/bug-report"):
            self._send_json(404, {"error": "not found"})
            return

        content_type = self.headers.get("Content-Type", "")
        if "application/json" not in content_type:
            self._send_json(415, {"error": "application/json expected"})
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            length = 0
        if length <= 0 or length > MAX_BUG_BODY:
            self._send_json(413, {"error": "body size invalid"})
            return
        raw = self.rfile.read(length)
        try:
            data = json.loads(raw.decode("utf-8"))
        except (ValueError, UnicodeDecodeError):
            self._send_json(400, {"error": "invalid json"})
            return
        cleaned = validate_bug_payload(data)
        if cleaned is None:
            self._send_json(400, {"error": "invalid bug report schema"})
            return

        # Retry idempotent : un rapport déjà reçu est accepté sans
        # être stocké en double, et sans consommer le rate-limit.
        if cleaned["reportId"] in known_report_ids():
            self._send_json(201, {"reportId": cleaned["reportId"]})
            return

        source = self.client_address[0]
        if not RATE_LIMITER.allow(source) or not GLOBAL_LIMITER.allow("global"):
            body = json.dumps({
                "error": "too many reports, try again later",
            }).encode("utf-8")
            self.send_response(429)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Retry-After", str(RATE_WINDOW))
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(body)
            return

        store_bug_report(source, cleaned)
        self._send_json(201, {"reportId": cleaned["reportId"]})


def main() -> int:
    PAYLOAD_DIR.mkdir(parents=True, exist_ok=True)
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    server = ThreadingHTTPServer((BIND, PORT), Handler)
    print(f"launcher-endpoint mode={MODE} écoute sur {BIND}:{PORT} "
          f"(payload={PAYLOAD_DIR}, data={DATA_DIR})", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
