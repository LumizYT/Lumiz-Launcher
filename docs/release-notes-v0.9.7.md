# Launcher v0.9.7

## Correctif démarrage

- Correction du bug « l'application ne se lance pas » : la v0.9.6
  avait été publiée sans embarquer les DLL natives
  (`e_sqlite3.dll`, `D3DCompiler_47_cor3.dll`…) dans l'exécutable
  single-file. Elles sont de nouveau embarquées
  (`IncludeNativeLibrariesForSelfExtract=true`, verrouillé dans le
  projet, sans trimming).
- Le packaging refuse désormais tout payload dont les DLL natives
  ne sont ni embarquées dans l'exe ni présentes à côté.
- Un échec de démarrage n'est plus silencieux : l'erreur est
  affichée en dialogue propre et journalisée dans
  `startup-error.log`, dans le dossier de données.

## Diagnostic IGDB

- « IGDB injoignable » affiche désormais sa cause exacte : clés
  absentes, authentification Twitch/IGDB refusée, pas de connexion,
  limite de requêtes (429) ou erreur serveur, avec l'aide
  correspondante (commandes user-secrets exactes si besoin).
- Le scan s'arrête d'appeler IGDB dès le premier échec au lieu de
  retenter pour chaque application ; les candidats sont conservés
  sans décision et retentés au prochain scan.

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`**, puis lance-le.
`launcher-payload-0.9.7.zip` et `manifest.json` sont des assets
techniques téléchargés et vérifiés automatiquement par
l'installateur ; ne les télécharge pas à la main.
