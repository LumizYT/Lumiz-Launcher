#!/usr/bin/env python3
"""Packaging du payload public de Launcher.

Prend le dossier de build public de l'application (produit par un
autre chantier), et produit dans le dossier de sortie :

- launcher-payload-<version>.zip   le payload téléchargé par
  l'installateur (l'installateur lui-même ne contient pas le payload) ;
- manifest.json                    version, URL du payload, SHA-256,
  taille, nom de l'exécutable et du désinstallateur ;
- manifest.json.sig                signature ECDSA P-256 du manifeste
  (base64, format DER) si une clé de signature est fournie ;
Le désinstallateur n'est jamais un asset séparé : il est inclus
dans le payload zip (via --uninstaller-exe, ou déjà présent à la
racine du dossier de build) et installé dans le dossier de
l'application, d'où les Paramètres Windows le lancent.

Garde-fous :
- l'exécutable principal doit être à la racine du dossier de build ;
- aucun nom de fichier ne doit contenir la marque du laboratoire
  (version publique débrandée) : sinon échec avec la liste ;
- Launcher.exe doit contenir l'endpoint réel de rapports et ne pas
  contenir l'ancien placeholder example.invalid (régression v0.9.5) ;
- les .pdb sont exclus par défaut ;
- zip déterministe (entrées triées, dates fixes) pour un hash stable.

La clé privée de signature ne doit jamais être dans le dépôt ni
publiée. Génération d'une paire de clés (à faire une fois, clé
privée hors dépôt, sauvegarde sûre) :

    python3 package_payload.py --generate-signing-key ~/cles-launcher

La clé publique produite est à embarquer dans la configuration de
l'installateur (installer.config.json ou recompilation), jamais la
clé privée.

Exemple :
    python3 package_payload.py \
        --build-dir ./build-public \
        --version 1.0.0 \
        --base-url https://example.org/launcher/ \
        --uninstaller-exe "./Uninstaller.exe" \
        --signing-key ~/cles-launcher/manifest-signing-key.pem \
        --out ./dist
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import subprocess
import sys
import urllib.parse
import zipfile
from pathlib import Path

# Marque du laboratoire, interdite dans la distribution publique.
# Construite par concaténation pour que ce script lui-même ne la
# contienne pas en clair dans les livrables publics.
FORBIDDEN_MARK = "lum" + "iz"

FIXED_DATE = (2020, 1, 1, 0, 0, 0)
BUG_REPORT_ENDPOINT = "https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports"
BUG_REPORT_PLACEHOLDER = "https://example.invalid/launcher/bug-reports"


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def collect_files(build_dir: Path, keep_pdb: bool) -> list[Path]:
    files = []
    for path in sorted(build_dir.rglob("*")):
        if not path.is_file():
            continue
        if not keep_pdb and path.suffix.lower() == ".pdb":
            continue
        files.append(path)
    return files


def check_no_forbidden_mark(build_dir: Path, files: list[Path]) -> list[str]:
    offenders = []
    for path in files:
        relative = path.relative_to(build_dir).as_posix()
        if FORBIDDEN_MARK in relative.lower():
            offenders.append(relative)
    return offenders


def check_bug_report_endpoint(exe_path: Path) -> str | None:
    """Refuse un payload public sans endpoint réel intégré.

    Les chaînes .NET peuvent apparaître en UTF-8 (métadonnées) ou
    UTF-16LE (littéraux) dans l'exécutable single-file : les deux
    encodages sont acceptés, le placeholder est refusé dans les deux.
    """
    data = exe_path.read_bytes()
    for text, label in ((BUG_REPORT_PLACEHOLDER, "placeholder"),
                        (BUG_REPORT_ENDPOINT, "endpoint réel")):
        present = text.encode() in data or text.encode("utf-16le") in data
        if label == "placeholder" and present:
            return ("Distribution publique refusée : Launcher.exe contient "
                    "encore le placeholder de rapports de bug "
                    f"{BUG_REPORT_PLACEHOLDER}.")
        if label == "endpoint réel" and not present:
            return ("Distribution publique refusée : Launcher.exe ne "
                    "contient pas l'endpoint réel de rapports de bug "
                    f"{BUG_REPORT_ENDPOINT}.")
    return None


# DLL natives indispensables au démarrage (SQLite + WPF). Elles
# doivent être soit embarquées dans l'exe single-file
# (IncludeNativeLibrariesForSelfExtract=true, marqueurs présents
# dans le manifeste du bundle), soit présentes en fichiers à côté
# de l'exe dans le dossier de build. Régression v0.9.6 : publiées
# à côté, absentes du zip personnel, l'app ne se lançait pas.
REQUIRED_NATIVE_DLLS = (
    "e_sqlite3.dll",
    "D3DCompiler_47_cor3.dll",
    "PenImc_cor3.dll",
    "PresentationNative_cor3.dll",
    "wpfgfx_cor3.dll",
    "vcruntime140_cor3.dll",
)
# Marqueurs qui n'apparaissent dans l'exe que si les natives sont
# embarquées dans le bundle single-file (absents de la v0.9.6,
# présents dans la v0.9.5 qui se lançait).
EMBEDDED_NATIVE_MARKERS = ("e_sqlite3.dll", "D3DCompiler_47_cor3.dll")


def check_native_libraries(build_dir: Path, exe_path: Path) -> str | None:
    """Refuse un build sans ses DLL natives (démarrage impossible)."""
    data = exe_path.read_bytes()
    if all(marker.encode() in data for marker in EMBEDDED_NATIVE_MARKERS):
        return None  # natives embarquées dans l'exe single-file
    missing = [name for name in REQUIRED_NATIVE_DLLS
               if not (build_dir / name).is_file()]
    if missing:
        return ("Distribution refusée : DLL natives absentes de l'exe "
                "et du dossier de build : " + ", ".join(missing) +
                ". Republier avec "
                "IncludeNativeLibrariesForSelfExtract=true.")
    return None


def write_payload_zip(
    zip_path: Path,
    build_dir: Path,
    files: list[Path],
    uninstaller_exe: Path | None,
    uninstaller_name: str,
) -> list[str]:
    entries: list[str] = []
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED,
                         compresslevel=9) as archive:
        for path in files:
            arcname = path.relative_to(build_dir).as_posix()
            if arcname.lower() == uninstaller_name.lower() and uninstaller_exe:
                continue  # remplacé par le désinstallateur fourni
            info = zipfile.ZipInfo(arcname, date_time=FIXED_DATE)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            archive.writestr(info, path.read_bytes())
            entries.append(arcname)
        if uninstaller_exe:
            info = zipfile.ZipInfo(uninstaller_name, date_time=FIXED_DATE)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o755 << 16
            archive.writestr(info, uninstaller_exe.read_bytes())
            entries.append(uninstaller_name)
    return sorted(entries)


def sign_manifest(manifest_path: Path, signing_key: Path) -> Path:
    """Signe les octets exacts du manifeste (ECDSA P-256, SHA-256, DER)."""
    signature_path = manifest_path.with_suffix(".json.sig")
    result = subprocess.run(
        ["openssl", "dgst", "-sha256", "-sign", str(signing_key),
         str(manifest_path)],
        capture_output=True, check=False,
    )
    if result.returncode != 0:
        raise SystemExit(
            "Échec de signature openssl : "
            + result.stderr.decode(errors="replace").strip())
    signature_path.write_text(
        base64.b64encode(result.stdout).decode() + "\n", encoding="ascii")
    return signature_path


def generate_signing_key(directory: Path) -> int:
    directory.mkdir(parents=True, exist_ok=True)
    private_key = directory / "manifest-signing-key.pem"
    public_key = directory / "manifest-signing-key.pub.pem"
    if private_key.exists():
        print(f"Refus : {private_key} existe déjà (jamais écrasée).",
              file=sys.stderr)
        return 1
    subprocess.run(
        ["openssl", "ecparam", "-name", "prime256v1", "-genkey",
         "-noout", "-out", str(private_key)],
        check=True)
    private_key.chmod(0o600)
    subprocess.run(
        ["openssl", "ec", "-in", str(private_key), "-pubout",
         "-out", str(public_key)],
        check=True)
    print(f"Clé privée : {private_key} (à garder hors dépôt, jamais publiée)")
    print(f"Clé publique : {public_key} (à embarquer dans l'installateur)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build-dir", type=Path,
                        help="dossier du build public de l'application")
    parser.add_argument("--version", help="version publique, ex. 1.0.0")
    parser.add_argument("--base-url",
                        help="URL publique de base, ex. https://example.org/launcher/")
    parser.add_argument("--out", type=Path, default=Path("dist"))
    parser.add_argument("--app-name", default="Launcher")
    parser.add_argument("--exe-name", default="Launcher.exe")
    parser.add_argument("--uninstaller-exe", type=Path,
                        help="« Uninstaller.exe » à inclure dans le payload")
    parser.add_argument("--uninstaller-name", default="Uninstaller.exe")
    parser.add_argument("--data-directory-name", default="Launcher")
    parser.add_argument("--signing-key", type=Path,
                        help="clé privée ECDSA P-256 (hors dépôt) pour signer le manifeste")
    parser.add_argument("--keep-pdb", action="store_true")
    parser.add_argument("--generate-signing-key", type=Path, metavar="DOSSIER",
                        help="génère une paire de clés de signature et s'arrête")
    args = parser.parse_args()

    if args.generate_signing_key:
        return generate_signing_key(args.generate_signing_key)

    missing = [name for name in ("build_dir", "version", "base_url")
               if getattr(args, name) is None]
    if missing:
        parser.error("arguments requis manquants : "
                     + ", ".join("--" + m.replace("_", "-") for m in missing))

    build_dir: Path = args.build_dir
    if not build_dir.is_dir():
        print(f"Dossier de build introuvable : {build_dir}", file=sys.stderr)
        return 1
    if not (build_dir / args.exe_name).is_file():
        print(f"{args.exe_name} introuvable à la racine de {build_dir}. "
              "Le payload public doit contenir l'exécutable à sa racine.",
              file=sys.stderr)
        return 1
    if args.uninstaller_exe and not args.uninstaller_exe.is_file():
        print(f"Désinstallateur introuvable : {args.uninstaller_exe}",
              file=sys.stderr)
        return 1
    if not args.uninstaller_exe and not (build_dir / args.uninstaller_name).is_file():
        print(f"{args.uninstaller_name} introuvable : le payload doit "
              "inclure le désinstallateur (aucun asset séparé). "
              "Fournis --uninstaller-exe ou place-le à la racine du "
              "dossier de build.", file=sys.stderr)
        return 1
    if not args.base_url.startswith("https://"):
        print("L'URL de base doit être en HTTPS.", file=sys.stderr)
        return 1
    base_url = args.base_url if args.base_url.endswith("/") else args.base_url + "/"

    endpoint_error = check_bug_report_endpoint(build_dir / args.exe_name)
    if endpoint_error:
        print(endpoint_error, file=sys.stderr)
        return 1
    natives_error = check_native_libraries(
        build_dir, build_dir / args.exe_name)
    if natives_error:
        print(natives_error, file=sys.stderr)
        return 1
    files = collect_files(build_dir, args.keep_pdb)
    offenders = check_no_forbidden_mark(build_dir, files)
    if offenders:
        print("Distribution publique refusée : fichiers portant la marque "
              "du laboratoire :", file=sys.stderr)
        for offender in offenders:
            print(f"  - {offender}", file=sys.stderr)
        return 1

    args.out.mkdir(parents=True, exist_ok=True)
    payload_name = f"launcher-payload-{args.version}.zip"
    payload_path = args.out / payload_name
    entries = write_payload_zip(
        payload_path, build_dir, files, args.uninstaller_exe,
        args.uninstaller_name)

    manifest: dict[str, object] = {
        "appName": args.app_name,
        "version": args.version,
        "exeName": args.exe_name,
        "payloadUrl": base_url + urllib.parse.quote(payload_name),
        "sha256": sha256_file(payload_path),
        "sizeBytes": payload_path.stat().st_size,
        "uninstallerFileName": args.uninstaller_name,
        "dataDirectoryName": args.data_directory_name,
    }
    # Aucun asset désinstallateur séparé (v0.9.3) : il vit dans le
    # payload, le manifeste ne déclare ni URL ni hash pour lui.

    manifest_path = args.out / "manifest.json"
    manifest_path.write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8")

    signature_path = None
    if args.signing_key:
        signature_path = sign_manifest(manifest_path, args.signing_key)

    summary = {
        "payload": str(payload_path),
        "payloadSizeBytes": payload_path.stat().st_size,
        "sha256": manifest["sha256"],
        "entries": entries,
        "manifest": str(manifest_path),
        "signature": str(signature_path) if signature_path else None,
        "manifestUrl": base_url + "manifest.json",
    }
    print(json.dumps(summary, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
