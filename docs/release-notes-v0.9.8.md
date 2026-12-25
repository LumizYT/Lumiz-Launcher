# Launcher v0.9.8

## Configuration IGDB / SteamGridDB intégrée

- **Paramètres → Général → Clés API (IGDB / SteamGridDB)** : saisie
  directe du Client ID, du Client Secret Twitch et de la clé
  SteamGridDB, champs masqués, dans les deux versions de l'app.
  Plus aucune commande `dotnet user-secrets` à taper, plus de
  confusion d'identifiant de coffre entre versions.
- Guillemets et espaces collés par erreur nettoyés automatiquement ;
  format contrôlé avant tout appel réseau.
- Clés stockées **chiffrées pour ton compte Windows (DPAPI)**,
  propres à chaque version, jamais dans le code, GitHub, un chat
  ou un journal. Les anciennes clés *user secrets* des deux
  versions restent lues en repli si un champ est vide.
- **Tester IGDB** et **Tester SteamGridDB** : cause exacte par
  étape (jeton Twitch refusé ≠ API IGDB refusée ≠ HTTP 400
  paramètres ; SteamGridDB absente/invalide/réseau/429/5xx),
  code HTTP et message serveur assaini, aucun secret affiché.
- Enregistrement appliqué **sans redémarrage** ; caches négatifs
  invalidés après enregistrement/test réussi : le prochain scan
  retente les candidats conservés et les jaquettes manquantes.
  Une jaquette en échec reste un placeholder, jamais bloquant.

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`**, puis lance-le.
`launcher-payload-0.9.8.zip` et `manifest.json` sont des assets
techniques téléchargés et vérifiés automatiquement par
l'installateur ; ne les télécharge pas à la main.
