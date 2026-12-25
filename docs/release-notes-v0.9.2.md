# Launcher v0.9.2

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`** ci-dessous, puis
lance-le. C'est une installation Windows classique : tu choisis le
dossier (par défaut `%LocalAppData%\Programs\Launcher`, pour ton
compte, sans droit administrateur), le raccourci du menu Démarrer est
toujours créé, celui du Bureau est une option, et Launcher apparaît
dans **Paramètres Windows → Applications → Applications installées**.

Si tu choisis `Program Files`, l'installation se fait pour tous les
utilisateurs : Windows demandera une confirmation administrateur
avant tout téléchargement.

L'installateur n'est pas signé : SmartScreen peut afficher
« éditeur inconnu » → **Informations complémentaires → Exécuter quand
même**, seulement si le fichier vient bien de cette release.

SHA-256 de `Install Launcher.exe` :
`44199fc686de2f25274edabd548ab03f41a61b17356766309c8e44851ceefc55`

## Nouveautés v0.9.2 — vraie installation Windows

- Entrée dans Paramètres → Applications installées (compte courant
  ou tous les utilisateurs selon le dossier choisi).
- `Uninstaller.exe` installé à côté de `Launcher.exe` dans le dossier
  choisi ; Windows le lance pour désinstaller.
- Désinstallation complète : fichiers, raccourcis, entrée
  « Applications installées » et démarrage automatique retirés ;
  **tes données sont gardées par défaut**, supprimées seulement si tu
  le choisis explicitement.
- Mise à jour depuis v0.9.0/v0.9.1 reconnue et nettoyée
  (ancien `Uninstall Launcher.exe` retiré), données conservées.

## Assets techniques (ne pas télécharger à la main)

`launcher-payload-0.9.2.zip`, `manifest.json` et `Uninstaller.exe`
sont utilisés automatiquement par `Install Launcher.exe`, qui les
télécharge en HTTPS et vérifie leur empreinte SHA-256 avant
installation. Le code source de l'installateur et du désinstallateur
est public dans ce dépôt (`installer/`).
