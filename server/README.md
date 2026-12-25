# Endpoint Launcher — serveur domestique (privé)

Petit serveur Python (bibliothèque standard uniquement), isolé des
autres services de la machine : il ne touche ni au dashboard, ni à
la caméra, ni aux alertes, ni à SSH, ni au réseau privé.

## Rôles

- `GET /health` — état du service.
- `GET /launcher/<fichier>` — fichiers statiques de distribution
  depuis `payload/` (manifeste, payload zip, installateur,
  désinstallateur, signature). Noms simples uniquement, aucun
  listing, aucune remontée de chemin, requêtes Range et ETag.
- `POST /launcher/bug-reports` — rapport de bug conforme au
  contrat v1 (`../docs/bug-report-contract.md`) : schéma validé
  strictement, déduplication par `reportId`, corps borné à 16 Kio,
  **rate-limité** par source (défaut : 5 rapports par 10 minutes)
  et globalement, réponse 429 avec `Retry-After`, stockage en
  JSON Lines dans `data/`. L'adresse source n'est stockée que sous
  forme de hash, le message n'est jamais journalisé.

## Exposition réseau

Écoute sur **127.0.0.1:8765** par défaut : rien n'est exposé au
réseau local ni à Internet, aucun port public ouvert, aucune règle
réseau modifiée. Le serveur domestique est privé ; la distribution
publique passera par un hébergement public (voir
`../docs/DISTRIBUTION-PUBLIQUE.md`). Toute exposition future est une
décision séparée et explicite.

## Installation sur le serveur domestique

Service **utilisateur** systemd, sans sudo ni root, nouveau dossier
`~/launcher-public-server/` uniquement (plus l'unité utilisateur
`~/.config/systemd/user/launcher-public-server.service`) :

```sh
sh install-on-hp.sh
curl -s http://127.0.0.1:8765/health
```

Si le dossier existe déjà, le script crée d'abord une sauvegarde
tar.gz vérifiée dans le dossier personnel ; les anciennes
sauvegardes ne sont jamais supprimées par le script.

## Configuration

Variables d'environnement : `LAUNCHER_BIND`, `LAUNCHER_PORT`,
`LAUNCHER_PAYLOAD_DIR`, `LAUNCHER_DATA_DIR`,
`LAUNCHER_BUG_RATE_LIMIT`, `LAUNCHER_BUG_RATE_WINDOW`,
`LAUNCHER_BUG_GLOBAL_LIMIT`.

## Tests

```sh
python3 -m unittest test_server -v
```

## Distribution publique isolée (plan, non exécuté)

`funnel/` contient les configurations préparées du serveur de
distribution isolé (utilisateurs dédiés, services systemd durcis
lecture seule / rapports séparés, commandes Funnel, publication en
liste blanche). Plan complet et autorisations requises :
`../docs/SERVEUR-DISTRIBUTION-ISOLE.md`. Rien n'est installé ni
exposé sans autorisation explicite séparée.
