# Lumiz Launcher v0.9.9

Lumiz Launcher est un lanceur de jeux Windows personnalisable : détection
automatique de tes jeux PC, jaquettes IGDB / SteamGridDB, projets, notes
et outils dans une seule application. L'exécutable public s'appelle
`Launcher.exe` et son nom affiché peut être remplacé par le tien.

## Jaquettes manuelles, exclusion de soi, Minecraft unique

- **Ajouter une jaquette…** : nouveau bouton dans
  **Paramètres → Général → Bibliothèque et reconnaissance**, à côté
  de **Ajouter un jeu…**, pour les jeux sans jaquette. Choisis le
  jeu, puis la source de l'image : image sur ton ordinateur
  (PNG/JPG/WebP/GIF/BMP), URL https directe, ou recherche
  automatique IGDB puis SteamGridDB. L'image est vérifiée par
  signature, copiée dans le dossier local des jaquettes et
  appliquée immédiatement ; une image invalide n'écrase rien.
- **Launcher ne s'ajoute plus lui-même** : l'application, son
  installateur et son désinstallateur sont exclus de la détection
  avant toute requête IGDB, retirés de la bibliothèque s'ils y
  étaient entrés, et refusés en ajout manuel.
- **Minecraft en un seul exemplaire** : la version Microsoft Store
  et le Minecraft Launcher ne comptent plus double. Un scan
  fusionne les deux accès en un seul jeu « Minecraft », lancé par
  le Minecraft Launcher (lancement le plus fiable), jaquette et
  temps de jeu conservés. Minecraft Dungeons/Legends restent des
  jeux séparés.

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`**, puis lance-le.
`launcher-payload-0.9.9.zip` et `manifest.json` sont des assets
techniques téléchargés et vérifiés automatiquement par
l'installateur ; ne les télécharge pas à la main.
