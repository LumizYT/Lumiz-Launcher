# Install Launcher — installation Windows classique (v0.9.4)

Installateur Windows pour la version publique de Launcher.
L'utilisateur télécharge **un seul fichier, `Install Launcher.exe`**,
mis en avant dans le README et les notes de release. L'installateur
ne contient pas l'application : il télécharge un manifeste HTTPS,
puis le payload zip, vérifie son SHA-256 (et la signature du
manifeste si une clé publique est configurée), extrait dans le
dossier choisi, crée les raccourcis, installe `Uninstaller.exe` et
écrit l'entrée « Applications installées » de Windows.

Les seuls autres assets de release sont
`launcher-payload-<version>.zip` et `manifest.json` : assets
**techniques** téléchargés et vérifiés automatiquement, pas à
télécharger à la main. Il n'y a **aucun asset `Uninstaller.exe`
séparé** : le désinstallateur est inclus dans le payload, installé
dans le dossier de l'application, et les Paramètres Windows le
lancent pour désinstaller. L'installateur ne télécharge que le
manifeste puis le payload.

Aucune marque du laboratoire dans cette version publique : noms,
icônes, textes et métadonnées sont débrandés. L'installateur est en
0.9.4 ; l'application incluse dans le payload reste en 0.9.2
(payload repackagé en v0.9.4 uniquement pour y mettre le
désinstallateur recompilé sans trimming, voir ci-dessous ;
`Launcher.exe` et les bibliothèques sont inchangés). Dialogues propres bleu-noir violet-cyan partout,
aucune boîte de dialogue système Windows (`Core/LauncherDialog.cs`,
partagé avec le désinstallateur), animations de l'application
intactes.

## Contenu

- `InstallLauncher/` — l'installateur (WinForms minimal, violet-cyan,
  aucune dépendance NuGet). Icône propre : carré dégradé violet-cyan,
  flèche descendante.
- `UninstallLauncher/` — le désinstallateur public, inclus dans le
  payload sous le nom exact **`Uninstaller.exe`** (jamais en asset
  séparé) et installé à côté de l'application. Icône volontairement
  très différente : disque sombre, croix orange.
- `InstallLauncher/Core/WindowsIntegration.cs` — logique pure
  testable hors Windows : portée (utilisateur/machine), entrée
  registre Uninstall, plan de raccourcis, arguments d'élévation,
  choix des données, noms historique/actuel du désinstallateur.
- `packaging/package_payload.py` — transforme le dossier de build
  public de l'application en payload zip + manifeste (+ signature
  optionnelle). Refuse tout fichier portant la marque du laboratoire.
- `packaging/make_icons.py` — régénère les deux icônes.
- `tests/Installer.Tests/` — tests isolés de la logique pure
  (destination, portée, registre, raccourcis, données, manifeste,
  hash, signature, zip slip, anciennes traces), exécutables sous
  Linux.

## Comportement (installation classique)

- **Destination au choix** via « Parcourir… » ; le chemin final et la
  portée sont toujours affichés. Défaut :
  `%LocalAppData%\Programs\Launcher`.
- **Portée utilisateur** (défaut et tout dossier hors zones machine) :
  aucun droit administrateur, raccourcis de l'utilisateur courant,
  entrée registre `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Launcher`.
- **Portée machine** (`Program Files`, `Program Files (x86)`,
  `ProgramData`) : installation pour tous les utilisateurs,
  confirmation administrateur (UAC) demandée **avant tout
  téléchargement** par relance élevée de l'installateur avec les
  choix déjà faits ; refus = rien téléchargé ni installé. Raccourcis
  communs, entrée registre sous `HKLM` (vue 64 bits).
- Refusés : Téléchargements, Documents, Bureau, racine de disque,
  profil lui-même, dossier Windows, chemins réseau, dossier système
  lui-même sans sous-dossier. Temporaires dans `%TEMP%`.
- **Dossier installé** : `Launcher.exe`, `Uninstaller.exe`,
  bibliothèques/ressources du payload, `install-record.json` (trace :
  version, portée, fichiers, raccourcis).
- **Raccourcis** : menu Démarrer **toujours créé**, Bureau en option.
- **Entrée « Applications installées »** : `DisplayName`,
  `DisplayVersion`, `Publisher`, `InstallLocation`, `DisplayIcon`,
  `UninstallString` = `"<dossier>\Uninstaller.exe"`,
  `QuietUninstallString` (mode `--silencieux`, données gardées),
  `EstimatedSize`, `InstallDate`, `NoModify`/`NoRepair`. Une ancienne
  entrée de l'autre ruche pointant sur le même dossier est retirée
  (changement de portée), jamais celle d'un autre dossier.
- Progression réelle du téléchargement et de l'extraction,
  annulation possible ; une installation fraîche interrompue retire
  fichiers, raccourcis et entrée registre créés.
- **Mise à jour** : réinstaller par-dessus une installation existante
  (trace `install-record.json`) est accepté, données conservées ;
  un dossier non vide étranger est refusé. Les anciennes
  installations v0.9.0/v0.9.1 (`Uninstall Launcher.exe`, sans entrée
  registre) sont reconnues : l'ancien désinstallateur et les fichiers
  obsolètes de l'ancienne trace sont nettoyés, la nouvelle entrée
  registre est créée.
- **Fenêtre immédiate au double-clic (v0.9.4)** : aucun réseau,
  aucun manifeste lu avant le clic « Installer » ; les valeurs par
  défaut sont protégées (erreur affichée en statut, jamais
  bloquante). Toute exception inattendue est interceptée
  (`Application.ThreadException`, `AppDomain.UnhandledException`),
  affichée dans le dialogue propre violet-cyan et journalisée dans
  `%LocalAppData%\Launcher\installer-error.log` sans information
  personnelle (profil et nom d'utilisateur masqués). Plus jamais de
  fermeture silencieuse sans fenêtre ni message.
- HTTPS obligatoire pour le manifeste et le payload (boucle locale
  tolérée pour les tests). SHA-256 vérifié avant extraction.
  Contenu du zip contrôlé avant écriture (`Launcher.exe` et
  désinstallateur présents, aucun chemin hors destination). Sans
  désinstallateur garanti, l'installation est refusée plutôt que de
  laisser une application indésinstallable proprement.

## Désinstallation

Windows lance `Uninstaller.exe` depuis Paramètres → Applications →
Applications installées ; double-clic dans le dossier, bouton
Paramètres de l'app et `Launcher.exe --uninstall` y mènent aussi.

- Dialogue propre : dossier affiché, **« Garder mes données » coché
  par défaut**. Les données personnelles (réglages, bibliothèque,
  clés) sont préservées ; elles ne sont supprimées que si la case est
  décochée explicitement (dossier de données, sauvegardes de
  réinitialisation, clés API user secrets).
- Retire : fichiers déclarés par la trace, `Uninstaller.exe` et
  l'historique `Uninstall Launcher.exe` s'il traîne, raccourcis
  pointant réellement sur `Launcher.exe`, entrée registre de cette
  installation (HKCU et/ou HKLM si elle désigne ce dossier), valeur
  de démarrage automatique si elle pointe sur nous. Dossier supprimé
  seulement s'il devient vide ; jeux et fichiers personnels jamais
  touchés.
- Portée machine : copie temporaire élevée via UAC ; refus = rien
  supprimé. Application ouverte : fermeture propre demandée, jamais
  tuée de force.

## Configuration de l'URL du manifeste

Par ordre de priorité :

1. argument `--manifest-url https://…`
2. variable d'environnement `LAUNCHER_MANIFEST_URL`
3. fichier `installer.config.json` à côté de l'installateur :
   `{ "manifestUrl": "https://…", "manifestPublicKeyPem": "-----BEGIN PUBLIC KEY-----…" }`
4. URL par défaut embarquée —
   `https://github.com/LumizYT/Lumiz-Launcher/releases/latest/download/manifest.json`
   (manifeste de la dernière release publique).

L'URL utilisée est visible et modifiable dans l'interface.

## Publication (build)

```powershell
dotnet publish InstallLauncher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:EnableCompressionInSingleFile=true
dotnet publish UninstallLauncher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:EnableCompressionInSingleFile=true
```

**`PublishTrimmed=false` est volontaire et définitif** pour les
deux programmes WinForms : WinForms ne supporte pas le trimming, et
la v0.9.3 trimmed (avec `_SuppressWinFormsTrimError`) pouvait se
fermer silencieusement au double-clic, sans fenêtre ni message.
Ne jamais réactiver le trimming ici, même pour réduire la taille :
l'installateur autonome non trimmé pèse ~69 Mo, c'est le prix
d'une ouverture fiable. Des tests de régression verrouillent ce
réglage dans les deux `.csproj`.

Le désinstallateur publié (`Uninstaller.exe`) est ensuite passé à
`packaging/package_payload.py --uninstaller-exe` pour être inclus
**dans le payload uniquement** : aucun asset séparé, aucune URL ni
hash de désinstallateur dans le manifeste. Le packaging refuse un
payload sans désinstallateur.

## Tests

```sh
dotnet run --project tests/Installer.Tests -c Release
python3 -m unittest discover -s packaging -p 'test_*.py' -v
```

Ces tests isolés ne prouvent pas le fonctionnement réel sous
Windows : interface, UAC, raccourcis COM, registre, extraction et
désinstallation restent à valider sur une machine Windows.
