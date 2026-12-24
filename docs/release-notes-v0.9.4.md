# Launcher v0.9.4

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`** ci-dessous, puis
double-clique dessus : la fenêtre doit s'ouvrir **immédiatement**,
avant tout téléchargement. C'est une installation Windows
classique : tu choisis le dossier (par défaut
`%LocalAppData%\Programs\Launcher`, pour ton compte, sans droit
administrateur ; ou `C:\Program Files\Launcher` pour tous les
utilisateurs, avec confirmation administrateur avant tout
téléchargement), le raccourci du menu Démarrer est toujours créé,
celui du Bureau est une option, et Launcher apparaît dans
**Paramètres Windows → Applications → Applications installées**.

L'installateur n'est pas signé : SmartScreen peut afficher
« éditeur inconnu » → **Informations complémentaires → Exécuter
quand même**, seulement si le fichier vient bien de cette release.
Un antivirus peut aussi analyser le fichier quelques secondes au
premier lancement.

SHA-256 de `Install Launcher.exe` :
`460787bb06e0905f7db7d1d68885d2a5cfb3b4e91a91d60a60abfaa13f8a5639`

## Correctif v0.9.4 — l'installateur s'ouvre au double-clic

- **Cause corrigée** : la v0.9.3 était publiée avec le *trimming*
  .NET activé, que WinForms ne supporte pas — l'installateur
  pouvait se fermer silencieusement au double-clic, sans fenêtre
  ni message. Installateur **et** désinstallateur sont maintenant
  publiés sans trimming (fichier unique autonome compressé
  conservé). Ils sont plus lourds (~69 Mo), mais ils s'ouvrent.
- **Plus jamais de silence** : toute erreur inattendue affiche un
  message dans le dialogue violet-cyan et est journalisée dans
  `%LocalAppData%\Launcher\installer-error.log` (sans information
  personnelle), à joindre à un rapport de bug si besoin.
- **Fenêtre immédiate** : aucun réseau, aucun manifeste lu avant
  le clic « Installer » ; même hors ligne ou release absente, la
  fenêtre s'ouvre et l'erreur n'apparaît qu'après le clic.
- L'application reste en **0.9.2** : le payload est repackagé
  uniquement pour y inclure le désinstallateur recompilé sans
  trimming (`Launcher.exe` et bibliothèques inchangés).
- README : la section « Personnaliser le nom affiché » donne
  maintenant les chemins exacts et les commandes PowerShell
  complètes (`cd "$env:LocalAppData\Programs\Launcher"`, variante
  `cd "C:\Program Files\Launcher"`).

## Assets techniques (ne pas télécharger à la main)

`launcher-payload-0.9.2.zip` et `manifest.json` sont utilisés
automatiquement par `Install Launcher.exe`, qui les télécharge en
HTTPS et vérifie l'empreinte SHA-256 du payload avant installation.
`Uninstaller.exe` n'est pas un asset séparé : il est inclus dans le
payload, installé dans le dossier de Launcher, et les Paramètres
Windows le lancent pour désinstaller. Le code source de
l'installateur et du désinstallateur est public dans ce dépôt
(`installer/`).
