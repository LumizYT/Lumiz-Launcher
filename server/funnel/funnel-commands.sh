#!/bin/sh
# Commandes Tailscale Funnel — PRÉPARÉES, NE PAS EXÉCUTER sans
# l'autorisation explicite séparée de Liam (exposition publique).
# Voir docs/SERVEUR-DISTRIBUTION-ISOLE.md pour le plan complet,
# les prérequis console (MagicDNS, certificats HTTPS, attribut
# funnel) et le rollback.
#
# Principe : les deux services écoutent en boucle locale seulement.
# Funnel ajoute la porte HTTPS publique, sans ouvrir aucun port du
# routeur ni de la machine sur le réseau local.
#   téléchargements : https://<machine>.<tailnet>.ts.net/launcher/…
#   rapports de bug : https://<machine>.<tailnet>.ts.net:8443/launcher/bug-reports
# Le nom public exact n'est jamais écrit dans le dépôt : il sera
# lu dans la sortie de `tailscale funnel status` au moment venu,
# puis mis dans la configuration de l'installateur.
set -eu

case "${1:-}" in
  status)
    tailscale funnel status
    ;;
  enable-download)
    # Exposition publique des téléchargements (port HTTPS 443).
    sudo tailscale funnel --bg --https=443 http://127.0.0.1:8765
    tailscale funnel status
    ;;
  enable-bugreport)
    # Exposition publique séparée des rapports (port HTTPS 8443).
    sudo tailscale funnel --bg --https=8443 http://127.0.0.1:8766
    tailscale funnel status
    ;;
  disable)
    # Rollback immédiat de l'exposition publique.
    sudo tailscale funnel --https=443 off || true
    sudo tailscale funnel --https=8443 off || true
    tailscale funnel status
    ;;
  *)
    echo "Usage : $0 status|enable-download|enable-bugreport|disable" >&2
    echo "enable-* = exposition publique : autorisation de Liam requise." >&2
    exit 2
    ;;
esac
