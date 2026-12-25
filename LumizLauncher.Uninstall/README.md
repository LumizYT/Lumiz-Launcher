# LumizLauncher.Uninstall

Désinstallateur propre, léger et autonome de Lumiz Launcher (v0.8.0),
livré dans le zip à côté de `LumizLauncher.exe`.

- Petit projet console séparé, **sans WPF et sans dépendance NuGet** :
  la première version livrée était une copie complète de l'exécutable
  principal self-contained (163 Mo), ce qui rendait le zip trop gros à
  héberger. Celui-ci réutilise uniquement la logique pure existante
  (`UninstallPlan`, `AutostartCommand`, `SingleInstancePolicy`,
  compilées en lien depuis `LumizLauncher/Core/Services/`) et se publie
  en quelques Mo.
- Confirmation claire en français : **1** désinstaller en gardant mes
  données, **2** désinstaller en supprimant mes données, **3** annuler
  (Entrée sans rien taper = annuler, rien n'est supprimé).
- Arrêt propre de l'app et du tray via l'événement « quitter » de
  l'instance unique, jamais tué de force ; si une ancienne version
  tourne, invitation à la fermer via le tray puis à réessayer.
- Démarrage automatique retiré seulement s'il pointe sur notre
  exécutable ; raccourcis Bureau/menu Démarrer seulement s'ils portent
  notre nom et pointent réellement sur notre exécutable ; seuls les
  fichiers connus de l'app sont supprimés dans le dossier
  d'installation, le dossier lui-même seulement s'il devient vide ;
  dossiers personnels/système (Bureau, Documents, profil, Program
  Files…) refusés.
- « Supprimer mes données » supprime en plus le dossier
  `%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher`, ses sauvegardes
  datées de réinitialisation et les clés API IGDB/SteamGridDB en user
  secrets. Les jeux et projets de Liam ne sont jamais touchés.
- **Aucune écriture dans la clé registre Uninstall**, pas
  d'intégration « Programmes et fonctionnalités » pour l'instant
  (décision de Liam : seulement quand il validera l'app terminée à
  100 %). Le seul accès registre est le retrait de notre valeur de la
  clé Run HKCU. Aucun droit administrateur requis (`asInvoker`).
- Lancé depuis le dossier de l'app, il se recopie dans `%TEMP%` et se
  relance de là pour pouvoir supprimer son propre fichier d'origine,
  puis la copie temporaire s'efface elle-même.
- Le mode `LumizLauncher.exe --uninstall` et le bouton
  « Désinstaller Lumiz Launcher » des Paramètres restent disponibles.

Publication (autonome, fichier unique, trimmed, compressé) :

```powershell
dotnet publish LumizLauncher.Uninstall -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true
```
