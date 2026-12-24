#!/bin/sh
# Installation de l'endpoint Launcher sur le serveur domestique,
# en service utilisateur systemd, SANS sudo ni root, sans toucher
# aux autres services de la machine.
#
# Périmètre exact :
#   ~/launcher-public-server/            (nouveau dossier)
#     launcher_server.py, payload/, data/, README.md
#   ~/.config/systemd/user/launcher-public-server.service
#
# Écoute sur 127.0.0.1:8765 uniquement : rien n'est exposé au
# réseau local ni à Internet. L'exposition publique est une
# décision séparée (voir docs/DISTRIBUTION-PUBLIQUE.md).
#
# À lancer depuis le dossier server/ du dépôt copié sur la machine,
# ou avec les fichiers launcher_server.py et
# launcher-public-server.service dans le dossier courant.
set -eu

TARGET="$HOME/launcher-public-server"
UNIT_DIR="$HOME/.config/systemd/user"
UNIT="launcher-public-server.service"

if [ -e "$TARGET" ]; then
    BACKUP="$HOME/launcher-public-server-backup-$(date +%Y%m%d-%H%M%S).tar.gz"
    echo "Dossier existant : sauvegarde vérifiée vers $BACKUP"
    tar -czf "$BACKUP" -C "$HOME" launcher-public-server
    tar -tzf "$BACKUP" > /dev/null
    sha256sum "$BACKUP"
    echo "Anciennes sauvegardes conservées, jamais supprimées par ce script."
fi

mkdir -p "$TARGET/payload" "$TARGET/data" "$UNIT_DIR"
cp launcher_server.py "$TARGET/launcher_server.py"
cp "$UNIT" "$UNIT_DIR/$UNIT"
if [ -f README.md ]; then
    cp README.md "$TARGET/README.md"
fi

systemctl --user daemon-reload
systemctl --user enable --now "$UNIT"
systemctl --user --no-pager status "$UNIT" | head -20
echo "Test local : curl -s http://127.0.0.1:8765/health"
curl -s http://127.0.0.1:8765/health || true
echo
