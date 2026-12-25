# Lumiz Launcher v1.0.0

**Développeur : Laboratoire Lumiz**

Lumiz Launcher — lanceur de jeux Windows personnalisable : détection
automatique, jaquettes IGDB/SteamGridDB, projets, notes et outils.
L'exécutable public s'appelle `Launcher.exe`, nom affiché personnalisable.

## Nouveautés v1.0

Cette version intègre de nouvelles fonctions :

- Correction de bugs et amélioration de la stabilité.
- Le bouton « Retirer » a été déplacé dans les paramètres, avec la
  liste des jeux : le jeu est supprimé quand on appuie sur « Retirer »
  dans les paramètres. Le temps de jeu a été supprimé totalement des
  jaquettes.
- Lorsque les jeux sont indexés, la manette n'apparaît plus, mais les
  boutons restent en haut discrètement.
- Nom du développeur mis à jour, de « Launcher » à
  « Laboratoire Lumiz ».
- Ajout d'un dégradé aux jaquettes.
- Fonctionnalité « Épingler un jeu ».
- Nouveau bouton pour réindexer les jaquettes.

- Correction bibliothèque vide : le bouton « Indexer les
  jaquettes » n'apparaît plus sans jeu (visible dès le premier jeu)
  et les boutons ne dépassent plus de la scène.
- Installateur allégé : ressources linguistiques limitées au français, environ 5,3 Mo de moins, toujours autonome et sans trimming WinForms.
- Icône fiabilisée : icône embarquée explicitement dans
  l'exécutable, la fenêtre, la barre des tâches et la zone de
  notification, sans dépendre du cache d'icônes Windows.

Guide dans le `README.md` et dans la description des anciennes
versions.

- Plaquettes de jeux : titre stylé en bas de la jaquette sur dégradé
  lisible, plateforme en accent cyan, bouton **Lancer** gardé et
  bouton **Épingler / Épinglé** pour garder un jeu en haut de la
  bibliothèque (persistant après redémarrage, badge sur la jaquette).
  Temps de jeu supprimé : plus affiché, plus suivi.
- Bouton « Retirer » retiré des plaquettes de jeux : retrait dans
  Paramètres → Général → **Retirer un jeu…**, liste des jeux, clic,
  confirmation, réponse durable (jamais ré-ajouté par la surveillance).
- Grande manette Gaming Hub uniquement bibliothèque vide ; dès un jeu,
  elle disparaît et les boutons passent tout en haut.
- Nouveau bouton **Indexer les jaquettes** : cherche uniquement les
  jaquettes manquantes des plaquettes (IGDB puis SteamGridDB),
  progression visible, une par une.
- Stabilité et sobriété : indexation d'arrière-plan quasi nulle après
  le premier scan visible, cycles plafonnés (25 reconnaissances et
  5 jaquettes maximum), simple minuteur entre cycles.
- Développeur affiché partout : **Laboratoire Lumiz** (Paramètres,
  métadonnées des exécutables, entrée Applications installées Windows).

## Installation (Windows)

Télécharge uniquement `Install Launcher.exe`, lance-le, choisis le
dossier. Il télécharge, vérifie (SHA-256) et décompresse
automatiquement le payload depuis GitHub Releases : ne télécharge pas
`launcher-payload-1.0.0.zip` ni `manifest.json` à la main, ce sont des
assets techniques de l'installateur. `Uninstaller.exe` est inclus dans
le dossier installé, lancé depuis Paramètres Windows → Applications
installées, données préservées par défaut.

SmartScreen « éditeur inconnu » : Informations complémentaires →
Exécuter quand même. Antivirus : laisse l'analyse finir, puis ouvrir
quand même si tu fais confiance à cette source.
