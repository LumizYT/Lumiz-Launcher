#!/bin/sh
# Publication de fichiers dans /srv/lumiz-download/public —
# PRÉPARÉ, à lancer par un administrateur (sudo) uniquement après
# autorisation de Liam. Le service de téléchargement ne peut pas
# écrire : seul ce geste d'administration publie.
#
# Liste blanche stricte : manifeste, signature, payload zip,
# installateur, désinstallateur. Tout autre fichier est refusé.
# Vérification du SHA-256 du payload contre le manifeste avant
# publication, sauvegarde de l'ancien contenu, jamais de suppression
# d'ancienne sauvegarde.
set -eu

SRC="${1:?Usage : publish-files.sh DOSSIER_DIST}"
DEST=/srv/lumiz-download/public
BACKUP="/srv/lumiz-download/backup-public-$(date +%Y%m%d-%H%M%S).tar.gz"

for f in "$SRC"/*; do
  base=$(basename "$f")
  case "$base" in
    manifest.json|manifest.json.sig|launcher-payload-*.zip|"Install Launcher.exe"|"Uninstall Launcher.exe")
      ;;
    *)
      echo "Refus : fichier hors liste blanche : $base" >&2
      exit 1
      ;;
  esac
done

python3 - "$SRC" <<'PYEOF'
import hashlib, json, pathlib, sys
src = pathlib.Path(sys.argv[1])
manifest = json.loads((src / "manifest.json").read_text(encoding="utf-8"))
payload_name = manifest["payloadUrl"].rsplit("/", 1)[-1]
payload = src / payload_name
digest = hashlib.sha256(payload.read_bytes()).hexdigest()
if digest != manifest["sha256"]:
    raise SystemExit("SHA-256 du payload différent du manifeste : publication refusée.")
print(f"SHA-256 vérifié : {payload_name}")
PYEOF

if [ -d "$DEST" ] && [ -n "$(ls -A "$DEST")" ]; then
  echo "Sauvegarde de l'ancien contenu : $BACKUP"
  tar -czf "$BACKUP" -C /srv/lumiz-download public
  tar -tzf "$BACKUP" > /dev/null
  sha256sum "$BACKUP"
fi

install -d -o root -g lumiz-download -m 0750 "$DEST"
for f in "$SRC"/*; do
  install -o root -g lumiz-download -m 0640 "$f" "$DEST/$(basename "$f")"
done
ls -la "$DEST"
echo "Publication terminée. Contrôle : curl -s http://127.0.0.1:8765/launcher/manifest.json"
