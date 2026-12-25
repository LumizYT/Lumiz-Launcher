# Lumiz Launcher v1.1.0

**Développeur : Laboratoire Lumiz**

Lumiz Launcher — lanceur de jeux Windows personnalisable : détection
automatique, jaquettes IGDB/SteamGridDB, projets, notes et outils.
L'exécutable public s'appelle `Launcher.exe`, nom affiché personnalisable.

## Nouveautés v1.1 — fini les jeux en double

- **Déduplication générale, tous les jeux, toutes les sources** :
  Steam, Epic Games, GOG, Microsoft Store, Xbox, HoYoPlay, Riot, EA,
  Ubisoft, Amazon Games, itch.io, registre Windows, raccourcis,
  dossiers portables et ajout manuel. Le même jeu découvert deux
  fois — par exemple Stumble Guys, Aniimo ou Meccha Chameleon en
  plaquette complète et incomplète — ne compte plus qu'une seule
  fois, avec l'accès au lancement le plus fiable.
- **Registre caché des titres vus pendant l'indexation** : chaque
  jeu/titre rencontré est noté dans son coin, sans changer
  l'indexation ; la deuxième copie du même titre est enlevée et ne
  revient pas aux scans suivants, même par une autre source avec
  un autre exécutable.
- **Fusion complète** : jaquette, épinglage, statut manuel,
  identifiants boutique et IGDB, métadonnées conservés dans la
  plaquette gardée. Les doublons déjà présents dans la
  bibliothèque sont fusionnés à l'ouverture du Gaming Hub, au scan
  et en arrière-plan.
- **Homonymes et éditions préservés** : même titre mais année ou
  éditeur franchement différents, ou édition distincte (Deluxe,
  Remastered, Definitive, démo, bêta, VR…) = jeux séparés, jamais
  fusionnés sur le seul titre.
- **Identités séparées** : l'identifiant IGDB et l'identifiant
  boutique (appid Steam, AppName Epic…) ne s'écrasent plus l'un
  l'autre selon la source de découverte.
- Un jeu retiré dans les paramètres ne revient pas tout seul sous
  une autre copie du même titre ; un ajout manuel explicite reste
  possible et réactive le jeu.
- **Correction du 25/12 au soir, même numéro v1.1.0** : la première
  déduplication pouvait fusionner des jeux distincts via le dossier
  parent de leur boutique (Steam, HoYoPlay, Epic Games…) et faire
  disparaître les deux plaquettes — Aniimo, Meccha Chameleon, Petit
  Planet et Among Us chez Liam. Désormais : racine d'installation
  exacte uniquement, aucun chaînage transitif entre jeux distincts,
  suppression de la copie exacte sans jamais tuer la plaquette
  gardée, et restauration exactement une fois des jeux confirmés
  disparus depuis le registre caché (au chargement ou au scan,
  comptés honnêtement). Un retrait explicite dans les paramètres
  reste définitif et n'est jamais ressuscité.

Guide dans le `README.md` et dans la description des anciennes
versions.

## Installation (Windows)

Télécharge uniquement `Install Launcher.exe`, lance-le, choisis le
dossier. Il télécharge, vérifie (SHA-256) et décompresse
automatiquement le payload depuis GitHub Releases : ne télécharge pas
`launcher-payload-1.1.0.zip` ni `manifest.json` à la main, ce sont des
assets techniques de l'installateur. `Uninstaller.exe` est inclus dans
le dossier installé, lancé depuis Paramètres Windows → Applications
installées, données préservées par défaut.

SmartScreen « éditeur inconnu » : Informations complémentaires →
Exécuter quand même. Antivirus : laisse l'analyse finir, puis ouvrir
quand même si tu fais confiance à cette source.
