# Launcher

**Ton espace personnel Windows : jeux, projets, notes et outils, au même endroit.**

Launcher est une application Windows de bureau (C# / WPF, .NET) à l'interface
bleu-noir, violet électrique vers cyan, pensée pour le confort : tout est
automatique, rien à configurer pour démarrer, et l'application reste légère
en arrière-plan.

- **Version : 0.9.3** (installateur ; application 0.9.2)
- **Plateforme : Windows 10/11, 64 bits**
- **Dépôt :** [github.com/LumizYT/Lumiz-Launcher](https://github.com/LumizYT/Lumiz-Launcher)
  *(le nom du dépôt est historique ; l'application publique s'appelle
  simplement « Launcher »)*

> **Téléchargement officiel — v0.9.3**
>
> Télécharge uniquement **[Install Launcher.exe](https://github.com/LumizYT/Lumiz-Launcher/releases/download/v0.9.3/Install%20Launcher.exe)**
> depuis la [release v0.9.3](https://github.com/LumizYT/Lumiz-Launcher/releases/tag/v0.9.3),
> puis lance-le : c'est une installation Windows classique. Il
> télécharge l'application depuis GitHub Releases, vérifie son
> empreinte SHA-256 et l'installe dans le dossier que tu choisis
> (par défaut `%LocalAppData%\Programs\Launcher`, pour ton compte,
> sans droit administrateur). Les autres fichiers de la release
> (payload et manifeste) sont des assets techniques utilisés
> automatiquement par l'installateur : **ne les télécharge pas à la
> main**. `Uninstaller.exe` n'est pas un asset séparé : il est inclus
> dans le payload, installé dans le dossier de Launcher, et les
> Paramètres Windows le lancent pour désinstaller. L'installateur n'est pas signé : Windows
> SmartScreen peut afficher « éditeur inconnu » — choisis
> « Informations complémentaires » puis « Exécuter quand même » si tu
> fais confiance à cette source.
> SHA-256 de `Install Launcher.exe` v0.9.3 :
> `591c24ba36d8ebbfd67c626aefef16109f8c47fb79d4fcc87dbb0116ffde0ea0`.

---

## Sommaire

- [Ce que fait Launcher](#ce-que-fait-launcher)
- [Installation avec Install Launcher](#installation-avec-install-launcher)
- [Premier lancement](#premier-lancement)
- [Personnaliser le nom affiché](#personnaliser-le-nom-affiché)
- [Signalez un bug](#signalez-un-bug)
- [Réinitialiser l'application](#réinitialiser-lapplication)
- [Désinstallation](#désinstallation)
- [Confidentialité](#confidentialité)
- [Données locales](#données-locales)
- [Dépannage](#dépannage)
- [Pour les développeurs](#pour-les-développeurs)

---

## Ce que fait Launcher

### Gaming Hub — ta bibliothèque de jeux, détectée toute seule

- **Détection automatique** des jeux installés : registre Windows,
  bibliothèques Steam, Epic Games, GOG, HoYoPlay, Xbox, Riot, EA, Ubisoft,
  Amazon Games, itch.io, Microsoft Store, installations à versions
  (type Roblox), raccourcis et dossiers portables.
- **Reconnaissance intelligente** via IGDB : correspondance certaine =
  ajout automatique ; rien trouvé = ignoré en silence, sans question ;
  doute réel seulement = une question, une seule fois, et ta réponse est
  mémorisée pour toujours.
- **Jaquettes** téléchargées et mises en cache (IGDB, puis SteamGridDB en
  repli) ; un échec de jaquette n'est jamais bloquant, jamais de fenêtre
  d'erreur pour une image.
- **Bouton « Lancer »** qui ouvre toujours le vrai exécutable du jeu,
  jamais une icône ou une image.
- **Ajout manuel** possible depuis Paramètres → Général, pour un jeu que
  la détection aurait manqué : un jeu ajouté à la main n'est jamais retiré
  par un scan.
- Compteurs honnêtes affichés en fin de scan : applications inspectées,
  jeux ajoutés, ignorées, doutes réels.

### Modules de l'espace de travail

- **Project Manager** — projets avec étapes cochables, progression et
  état automatique.
- **Notes** — notes locales, titre renommable.
- **File Manager** — emplacements rapides de tes dossiers.
- **Hardware Monitor** — état de la machine (processeur, mémoire…).
- **Network Monitor** — interfaces réseau.
- **Backup Manager** — sauvegardes de tes données Launcher en archives ZIP.
- **Toolbox** — raccourcis d'outils.
- **System Cleaner** — nettoyage des fichiers temporaires, avec
  confirmation avant toute suppression.

### Confort au quotidien

- **Instance unique** : relancer Launcher ramène la fenêtre existante au
  premier plan, sans créer de doublon ni d'icône en double dans la zone
  de notification.
- **Zone de notification** : fermeture vers le tray, réouverture en un clic.
- **Notifications internes** qui disparaissent pour de bon une fois lues,
  et ne reviennent jamais.
- **Dialogues propres** bleu-noir violet-cyan pour toutes les
  confirmations et erreurs — aucune boîte système Windows, choix sûr
  focalisé par défaut, Échap annule. Seuls les sélecteurs de
  fichiers/dossiers restent ceux de Windows.
- **Arrière-plan discret** : surveillance des nouveaux jeux à intervalle
  réglable (15 min / 30 min / 1 h / 2 h), appliqué immédiatement, sans
  réindexation complète à chaque fois.
- **Réglages réels et immédiats** : démarrage avec Windows, surveillance,
  notifications Windows — chaque réglage est relu après écriture et
  appliqué tout de suite.

---

## Installation avec Install Launcher

L'installation publique se fait avec **Install Launcher**, le seul
fichier à télécharger : un petit installateur en ligne qui télécharge
l'application de façon vérifiée et l'installe comme une application
Windows classique.

### Étapes

1. Télécharge **`Install Launcher.exe`** depuis le lien officiel en
   haut de cette page.
2. Double-clique dessus. Windows SmartScreen peut afficher
   « éditeur inconnu » pour un installateur récent : clique sur
   **Informations complémentaires → Exécuter quand même** seulement si le
   fichier vient bien du lien officiel et que son empreinte SHA-256
   correspond à celle publiée.
3. Choisis le **dossier d'installation**. Par défaut :
   `%LocalAppData%\Programs\Launcher`
   (dans ton profil utilisateur, **aucun droit administrateur requis**,
   installation pour ton compte uniquement). Tu peux choisir un autre
   dossier avec **Parcourir…** ; le chemin final et la portée sont
   toujours affichés avant l'installation.
   - Si tu choisis **`Program Files`**, l'installation se fait pour
     **tous les utilisateurs** : Windows demandera une confirmation
     administrateur **avant** tout téléchargement. Si tu la refuses,
     rien n'est téléchargé ni installé.
4. Le **raccourci du menu Démarrer est toujours créé** ; coche ou
   décoche celui du **Bureau**.
5. Clique sur **Installer**. La progression réelle du téléchargement et
   de l'extraction est affichée, et tu peux annuler : une installation
   interrompue ne laisse pas de fichiers à moitié installés.
6. À la fin, clique sur **Lancer Launcher**, ou utilise le raccourci du
   menu Démarrer.

### Ce qui est installé

Dans le dossier choisi : `Launcher.exe`, **`Uninstaller.exe`** (le
désinstallateur, à côté de l'application), les bibliothèques et
ressources nécessaires, et la trace d'installation
`install-record.json`. Launcher apparaît aussi dans **Paramètres
Windows → Applications → Applications installées**, comme n'importe
quelle application classique : c'est de là que Windows lance
`Uninstaller.exe` pour désinstaller.

Réinstaller par-dessus une installation existante (reconnue par sa
trace) est accepté : c'est le chemin de mise à jour, tes données sont
conservées. Les anciennes installations (v0.9.0/v0.9.1, avec
`Uninstall Launcher.exe`) sont reconnues et nettoyées à la mise à jour.

### Ce que l'installateur refuse, par sécurité

Pour ne jamais écraser tes fichiers personnels, ces destinations sont
refusées : **Téléchargements, Documents, Bureau**, racine d'un disque,
ton profil utilisateur lui-même, le dossier Windows et les chemins
réseau. Un dossier non vide étranger est aussi refusé. Les fichiers
temporaires de téléchargement vont dans `%TEMP%`, jamais dans
Téléchargements ni Documents.

### Vérifications effectuées avant extraction

- **HTTPS obligatoire** pour le manifeste et le fichier téléchargé
  (aucun téléchargement public en HTTP).
- **SHA-256 vérifié** : si l'empreinte du fichier reçu ne correspond pas
  au manifeste, l'installation s'arrête avant toute extraction.
- **Signature du manifeste** (ECDSA) vérifiée si une clé publique est
  configurée : un manifeste modifié ou non signé est refusé.
- **Contenu contrôlé** : `Launcher.exe` et `Uninstaller.exe` doivent
  être présents et aucun fichier ne peut s'extraire hors du dossier
  choisi.

### Configuration avancée de la source

L'URL du manifeste est visible et modifiable dans l'installateur.
Par ordre de priorité : argument `--manifest-url https://…`, variable
d'environnement `LAUNCHER_MANIFEST_URL`, fichier `installer.config.json`
à côté de l'installateur, puis l'URL par défaut embarquée
(manifeste de la dernière release GitHub). Exemple de `installer.config.json` :

```json
{ "manifestUrl": "https://example.invalid/launcher/manifest.json" }
```

---

## Premier lancement

Au premier lancement, Launcher crée son dossier de données, affiche un
message de bienvenue (une seule fois) et lance la première détection de
tes jeux, avec progression visible jusqu'à la fin. Rien à sélectionner,
rien à configurer : les jeux reconnus avec certitude sont ajoutés, les
outils sont ignorés en silence, et seuls les doutes réels te sont posés —
une fois, jamais deux.

Les jaquettes et métadonnées viennent d'IGDB (et de SteamGridDB en
repli). Si tu configures tes propres clés API, elles restent sur ta
machine, dans les *user secrets* .NET, hors du dossier de données et
jamais dans un dépôt.

---

## Personnaliser le nom affiché

La version publique peut porter **ton** nom. Depuis un terminal
(PowerShell ou Invite de commandes), dans le dossier d'installation :

```powershell
.\Launcher.exe --set-display-name "Mon Nom"
.\Launcher.exe --get-display-name
.\Launcher.exe --reset-display-name
```

- `--set-display-name "Mon Nom"` enregistre le nom (1 à 40 caractères,
  sans caractère de chemin ni de contrôle).
- `--get-display-name` affiche le nom actuel.
- `--reset-display-name` revient au nom par défaut, « Launcher ».

Le nouveau nom est visible au prochain démarrage : titre de la fenêtre,
marque dans l'interface, et le champ de recherche devient
**« Rechercher dans Mon Nom »**. Le nom est stocké uniquement dans ton
dossier de données local.

---

## Signalez un bug

Dans **Paramètres**, le bouton **« Signalez un bug »** ouvre un
formulaire simple : décris le problème avec tes mots, puis envoie.

**Ce qui est envoyé, et seulement ça :**

- le texte que tu as saisi (4000 caractères maximum) ;
- la version de l'application (par exemple `0.9.0`) ;
- un identifiant aléatoire du rapport (pour éviter les doublons en cas
  de réessai) et son horodatage.

**Ce qui n'est jamais envoyé :** aucun nom d'utilisateur, aucun nom de
machine, aucun chemin de fichier, aucun journal, aucune liste de jeux,
aucun identifiant d'installation, aucune clé API. N'écris donc pas
d'information personnelle dans le texte si tu ne veux pas la partager.

Envois limités côté application (1 par minute, 5 par jour). Hors ligne,
le rapport reste en file locale sur ta machine et part au prochain
démarrage avec connexion. Tant que le serveur de rapports public n'est
pas ouvert, l'endpoint est un placeholder (`example.invalid`) : les
rapports restent en file locale et **aucun serveur n'est contacté**.
Contrat technique complet : [`docs/bug-report-contract.md`](docs/bug-report-contract.md).

---

## Réinitialiser l'application

**Paramètres → Réinitialiser l'app** repart de zéro sans rien détruire :
après confirmation, l'application redémarre et l'ancien dossier de
données est **renommé en sauvegarde datée** à côté du nouveau (jamais
supprimé, jamais écrasé). Tes clés API en *user secrets*, hors du
dossier, restent intactes. Si tu changes d'avis, l'ancienne sauvegarde
est toujours là.

---

## Désinstallation

Comme une application Windows classique, au choix :

1. **Paramètres Windows → Applications → Applications installées →
   Launcher → Désinstaller** (chemin normal).
2. **Double-clique `Uninstaller.exe`** dans le dossier d'installation
   (icône disque sombre à croix orange, volontairement très différente
   de celle de l'application et de l'installateur).
3. Depuis l'application : **Paramètres → Général → Désinstaller**, ou
   depuis un terminal : `.\Launcher.exe --uninstall`.

Le désinstallateur affiche le dossier concerné et te laisse le choix :

- **Garder mes données** (par défaut) : réglages, bibliothèque et clés
  restent sur ta machine pour une future réinstallation.
- **Supprimer aussi les données** (case décochée, choix explicite
  uniquement) : le dossier de données, ses sauvegardes datées de
  réinitialisation et les clés API sont retirés.

Il ferme proprement l'application si elle tourne (jamais tuée de
force), retire les fichiers de l'application, les raccourcis, l'entrée
« Applications installées » et le démarrage automatique seulement
s'ils pointent réellement sur Launcher. **Tes jeux et tes fichiers
personnels ne sont jamais touchés.** Aucun droit administrateur n'est
requis pour une installation de ton compte ; pour une installation
dans `Program Files` (tous les utilisateurs), Windows demandera une
confirmation administrateur.

---

## Confidentialité

- **Local d'abord** : bibliothèque, projets, notes, réglages et
  notifications vivent dans une base SQLite sur ta machine. Pas de
  compte, pas de télémétrie, pas de suivi.
- **Réseau limité et explicite** : téléchargement de l'application par
  l'installateur (HTTPS, vérifié par SHA-256), jaquettes/métadonnées
  IGDB et SteamGridDB, et rapports de bug que **tu** envoies
  (texte + version seulement, voir ci-dessus).
- **Clés API personnelles** en *user secrets* .NET, hors du dossier de
  données, jamais versionnées, jamais envoyées.
- **Aucune adresse privée** n'est codée en dur dans l'application ni
  dans l'installateur ; les endpoints publics sont configurables et en
  HTTPS uniquement.

---

## Données locales

Dossier de données de la version publique :

```text
%LocalAppData%\Launcher\
├── launcher.db            base unique (jeux, projets, notes, réglages,
│                          notifications, cache de métadonnées)
├── GamingHub\Covers\      jaquettes téléchargées
└── BugReports\            rapports en file locale (si hors ligne)
```

Les sauvegardes de réinitialisation sont des dossiers datés à côté de
`%LocalAppData%\Launcher\`. Les exports du Backup Manager sont des
archives ZIP. Une mise à jour ne supprime jamais tes données.

---

## Dépannage

- **L'installateur ne télécharge rien / erreur de manifeste** : si l'URL
  affichée contient `example.invalid`, c'est le placeholder — la
  distribution publique n'est pas encore ouverte (voir en haut de page).
  Sinon, vérifie ta connexion et que l'URL commence par `https://`.
- **SmartScreen « éditeur inconnu »** : attendu pour un binaire récent
  sans longue réputation. Ne continue que si le fichier vient du lien
  officiel et que son SHA-256 correspond à l'empreinte publiée.
- **Un jeu n'apparaît pas** : lance un nouveau scan depuis le Gaming Hub ;
  s'il manque encore, ajoute-le à la main via Paramètres → Général
  (exe, raccourci ou dossier). Un ajout manuel n'est jamais retiré par
  les scans.
- **Une jaquette est absente** : un placeholder propre s'affiche et la
  récupération est retentée au scan suivant ; ce n'est jamais bloquant.
- **Launcher semble déjà ouvert** : c'est l'instance unique — la fenêtre
  existante revient au premier plan, y compris depuis la zone de
  notification.
- **Repartir de zéro sans perdre l'ancien** : Paramètres →
  Réinitialiser l'app (sauvegarde datée conservée).

---

## Pour les développeurs

### Structure du dépôt

```text
LumizLauncher/            application WPF (modules, services, UI)
installer/
  InstallLauncher/        installateur public en ligne (WinForms)
  UninstallLauncher/      désinstallateur public autonome
  packaging/              payload zip + manifeste (+ signature)
  tests/                 tests isolés de l'installateur
server/                   endpoint de distribution/rapports (privé)
docs/                     contrats et plans de distribution
tests/                    tests isolés du cœur de l'application
```

### Deux saveurs, choisies à la compilation

L'application se compile en deux saveurs **à la compilation** (pas un
masquage à l'exécution) :

```powershell
# Saveur publique : « Launcher », bouton « Signalez un bug »,
# nom d'affichage personnalisable, données %LocalAppData%\Launcher
dotnet build LumizLauncher/LumizLauncher.csproj -c Release -p:LauncherFlavor=Public

# Saveur privée (défaut) : identité propre, aucun bouton de rapport
# de bug dans le binaire, données séparées
dotnet build LumizLauncher/LumizLauncher.csproj -c Release
```

Le nom d'exécutable, le produit, l'instance unique, le démarrage Windows,
l'identifiant *user secrets* et les chemins de données suivent la
saveur : les deux peuvent coexister sur la même machine sans se marcher
dessus.

Endpoint de rapports de bug de la saveur publique (HTTPS public
uniquement, placeholder par défaut) :

```powershell
dotnet build -p:LauncherFlavor=Public -p:LauncherBugReportEndpoint=https://rapports.example.fr/launcher/bug-reports
```

### Installateur, payload, serveur

- Installateur et désinstallateur publics : WinForms minimal, aucune
  dépendance NuGet, publication win-x64 autonome en fichier unique.
  Détails : [`installer/README.md`](installer/README.md).
- Packaging du payload public (zip + manifeste SHA-256, signature ECDSA
  optionnelle, refus de tout fichier portant une marque privée) :
  `installer/packaging/package_payload.py`.
- Contrat des rapports de bug :
  [`docs/bug-report-contract.md`](docs/bug-report-contract.md).
- État et options de distribution publique :
  [`docs/DISTRIBUTION-PUBLIQUE.md`](docs/DISTRIBUTION-PUBLIQUE.md) ;
  plan de serveur de distribution isolé (préparé, **non exécuté**,
  autorisation explicite requise) :
  [`docs/SERVEUR-DISTRIBUTION-ISOLE.md`](docs/SERVEUR-DISTRIBUTION-ISOLE.md).

### Tests

```sh
dotnet test tests/LumizLauncher.Tests -c Release
dotnet run --project installer/tests/Installer.Tests -c Release
python3 -m unittest discover -s installer/packaging -p 'test_*.py' -v
python3 -m unittest discover -s server -p 'test_*.py' -v
```

Ces tests isolés valident la logique (détection, reconnaissance,
réinitialisation, dialogues, saveurs, manifeste, hash, serveur), mais ne
remplacent pas le test réel sous Windows : première installation,
premier lancement, raccourcis et désinstallation se valident sur une
machine Windows.

### Principes

- Fonctionnement local en priorité ; aucune donnée utilisateur supprimée
  lors d'une mise à jour.
- Les actions destructrices demandent une confirmation, choix sûr par
  défaut.
- Les secrets ne sont jamais versionnés ; les fichiers générés
  (`bin/`, `obj/`) restent hors du dépôt.
- Animations et identité visuelle bleu-noir violet-cyan conservées à
  chaque correctif.
