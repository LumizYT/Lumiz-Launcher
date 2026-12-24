# Install Launcher — installateur public en ligne (v0.9.0)

Installateur Windows super léger pour la version publique de
Launcher. Il **ne contient pas l'application** : il télécharge un
manifeste HTTPS, puis le payload zip, vérifie son SHA-256 (et la
signature du manifeste si une clé publique est configurée), extrait
dans le dossier choisi, crée les raccourcis et installe le
désinstallateur.

Aucune marque du laboratoire dans cette version publique : noms,
icônes, textes et métadonnées sont débrandés. Version alignée sur
l'application : installateur, désinstallateur public et
application sont en 0.9.0. Dialogues propres bleu-noir
violet-cyan partout, aucune boîte de dialogue système Windows
(`Core/LauncherDialog.cs`, partagé avec le désinstallateur).

## Contenu

- `InstallLauncher/` — l'installateur (WinForms minimal, violet-cyan,
  aucune dépendance NuGet). Icône propre : carré dégradé violet-cyan,
  flèche descendante.
- `UninstallLauncher/` — le désinstallateur public
  « Uninstall Launcher.exe », installé à côté de l'application.
  Icône volontairement très différente : disque sombre, croix orange.
  Il ne supprime que ce que la trace d'installation déclare, garde
  les données par défaut, aucune écriture dans la clé registre
  Uninstall pour l'instant.
- `packaging/package_payload.py` — transforme le dossier de build
  public de l'application en payload zip + manifeste (+ signature
  optionnelle). Refuse tout fichier portant la marque du laboratoire.
- `packaging/make_icons.py` — régénère les deux icônes.
- `tests/Installer.Tests/` — tests isolés de la logique pure
  (destination, manifeste, hash, signature, zip slip), exécutables
  sous Linux.

## Comportement

- Destination par défaut : `%LocalAppData%\Programs\Launcher`
  (dossiers utilisateur, aucun droit administrateur).
- Destination au choix via « Parcourir… » ; le chemin final est
  toujours affiché. Refusés : Téléchargements, Documents, Bureau,
  racine de disque, profil, Program Files, dossier Windows, chemins
  réseau. Les fichiers temporaires de téléchargement vont dans
  `%TEMP%`, jamais dans Téléchargements ni Documents.
- Raccourcis Bureau et menu Démarrer, décochables.
- Progression réelle du téléchargement et de l'extraction,
  annulation possible ; une installation interrompue ne laisse pas
  de fichiers à moitié installés (nouvelle installation).
- Mise à jour : réinstaller par-dessus une installation existante
  (reconnue par sa trace `install-record.json`) est accepté ; un
  dossier non vide étranger est refusé pour ne rien écraser.
- HTTPS obligatoire pour le manifeste et le payload (boucle locale
  tolérée pour les tests). SHA-256 vérifié avant extraction.
  Contenu du zip contrôlé avant écriture (exécutable présent,
  aucun chemin d'extraction hors destination).

## Configuration de l'URL du manifeste

Par ordre de priorité :

1. argument `--manifest-url https://…`
2. variable d'environnement `LAUNCHER_MANIFEST_URL`
3. fichier `installer.config.json` à côté de l'installateur :
   `{ "manifestUrl": "https://…", "manifestPublicKeyPem": "-----BEGIN PUBLIC KEY-----…" }`
4. URL par défaut embarquée — **placeholder**
   `https://example.invalid/launcher/manifest.json`, à remplacer par
   l'URL publique réelle au moment de la publication (voir
   `../docs/DISTRIBUTION-PUBLIQUE.md`).

L'URL utilisée est visible et modifiable dans l'interface.

## Publication (build)

```powershell
dotnet publish InstallLauncher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true
dotnet publish UninstallLauncher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true
```

Le désinstallateur publié est ensuite passé à
`packaging/package_payload.py --uninstaller-exe` pour être inclus
dans le payload.

## Tests

```sh
dotnet run --project tests/Installer.Tests -c Release
python3 -m unittest discover -s packaging -p 'test_*.py' -v
```

Ces tests isolés ne prouvent pas le fonctionnement réel sous
Windows : interface, raccourcis COM, extraction et désinstallation
restent à valider sur une machine Windows.
