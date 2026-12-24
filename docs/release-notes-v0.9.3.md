# Launcher v0.9.3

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
`591c24ba36d8ebbfd67c626aefef16109f8c47fb79d4fcc87dbb0116ffde0ea0`

## Nouveautés v0.9.3 — installateur simplifié

- **Plus d'asset `Uninstaller.exe` séparé** : le désinstallateur est
  inclus dans le payload, installé dans le dossier de Launcher à
  côté de `Launcher.exe`, et les Paramètres Windows le lancent pour
  désinstaller. Il ne se télécharge jamais à part.
- L'installateur ne télécharge que le manifeste puis le payload
  (application 0.9.2, payload inchangé), vérifie le SHA-256, puis
  installe tout : application, bibliothèques, ressources et
  `Uninstaller.exe`.
- Désinstallation complète depuis les Paramètres : fichiers,
  raccourcis, entrée « Applications installées » et démarrage
  automatique retirés ; **tes données sont gardées par défaut**,
  supprimées seulement si tu le choisis explicitement.

## Assets techniques (ne pas télécharger à la main)

`launcher-payload-0.9.2.zip` et `manifest.json` sont utilisés
automatiquement par `Install Launcher.exe`, qui les télécharge en
HTTPS et vérifie l'empreinte SHA-256 du payload avant installation.
Le code source de l'installateur et du désinstallateur est public
dans ce dépôt (`installer/`).
