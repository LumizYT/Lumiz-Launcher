# Lumiz Launcher

**Lumiz Launcher — ton lanceur de jeux Windows et ton espace personnel :
jeux, projets, notes et outils, au même endroit.**

Lumiz Launcher est une application Windows de bureau (C# / WPF, .NET) qui
détecte automatiquement tes jeux PC installés (Steam, Epic Games, GOG,
Microsoft Store, Xbox, Riot, EA, Ubisoft, HoYoPlay, Amazon Games, itch.io,
jeux portables…), les reconnaît avec IGDB, récupère leurs jaquettes via
IGDB et SteamGridDB, puis les lance depuis une seule bibliothèque de jeux.
Elle regroupe aussi projets, notes et outils du quotidien, dans une
interface bleu-noir, violet électrique vers cyan, pensée pour le confort :
tout est automatique, rien à configurer pour démarrer, et l'application
reste légère en arrière-plan.

L'exécutable public téléchargé s'appelle `Launcher.exe` et son **nom
affiché est personnalisable** : par défaut « Launcher », tu peux le
remplacer par ton propre nom (voir
[Personnaliser le nom affiché](#personnaliser-le-nom-affiché)).

- **Version : 1.1.0** (installateur et application)
- **Plateforme : Windows 10/11, 64 bits**
- **Développeur : Laboratoire Lumiz**
- **Dépôt officiel :** [github.com/LumizYT/Lumiz-Launcher](https://github.com/LumizYT/Lumiz-Launcher)

> **Téléchargement officiel — v1.1.0**
>
> Télécharge uniquement **[Install Launcher.exe](https://github.com/LumizYT/Lumiz-Launcher/releases/download/v1.1.0/Install%20Launcher.exe)**
> depuis la [release v1.1.0](https://github.com/LumizYT/Lumiz-Launcher/releases/tag/v1.1.0),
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
> SHA-256 de `Install Launcher.exe` v1.1.0 : voir `SHA256SUMS.txt`
> de la release v1.1.0.

---

## Sommaire

- [Ce que fait Lumiz Launcher](#ce-que-fait-lumiz-launcher)
- [Installation avec Install Launcher](#installation-avec-install-launcher)
- [Premier lancement](#premier-lancement)
- [Configurer l'application](#configurer-lapplication)
- [Personnaliser le nom affiché](#personnaliser-le-nom-affiché)
- [Signalez un bug](#signalez-un-bug)
- [Réinitialiser l'application](#réinitialiser-lapplication)
- [Désinstallation](#désinstallation)
- [Confidentialité](#confidentialité)
- [Données locales](#données-locales)
- [Dépannage](#dépannage)
- [Pour les développeurs](#pour-les-développeurs)

---

## Ce que fait Lumiz Launcher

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
- **Plaquettes épurées (v1.0)** : titre stylé en bas de la jaquette,
  sur dégradé lisible, avec plateforme en accent ; bouton **Lancer**
  gardé et bouton **Épingler** pour garder un jeu en haut de la
  bibliothèque (épinglage persistant, badge « Épinglé »). Plus de
  temps de jeu affiché ni suivi. Plus de bouton « Retirer » sur les
  jeux ; le retrait se fait dans **Paramètres → Général → Retirer un
  jeu…** (liste des jeux, clic, confirmation, réponse durable).
- **Écran Gaming Hub (v1.0)** : la grande manette ne s'affiche que
  bibliothèque vide ; dès un jeu présent, les boutons (nouveautés,
  réindexer, **Indexer les jaquettes** pour les plaquettes sans image)
  passent tout en haut.
- **Arrière-plan quasi nul (v1.0)** : après le premier scan visible,
  vérifications espacées et plafonnées (25 reconnaissances et
  5 jaquettes par cycle maximum, séquentielles) ; entre cycles, un
  simple minuteur.
- **Bouton « Lancer »** qui ouvre toujours le vrai exécutable du jeu,
  jamais une icône ou une image.
- **Ajout manuel** possible depuis Paramètres → Général, pour un jeu que
  la détection aurait manqué : un jeu ajouté à la main n'est jamais retiré
  par un scan.
- **Jaquette manuelle** : bouton **Ajouter une jaquette…** à côté de
  « Ajouter un jeu… » pour les jeux sans jaquette — image sur ton
  ordinateur, URL https, ou recherche automatique IGDB / SteamGridDB.
- **Pas de doublons ni d'auto-détection (v1.1)** : Launcher ne
  s'ajoute jamais lui-même comme jeu. Pour tous les jeux et toutes
  les sources (Steam, Epic, GOG, registre, raccourcis, dossiers,
  Microsoft Store…), un registre caché note les titres vus pendant
  l'indexation : la deuxième copie du même titre est fusionnée dans
  une seule plaquette, avec le lancement le plus fiable, la
  jaquette, l'épinglage et le statut manuel conservés. Les
  homonymes (année/éditeur différents) et les éditions distinctes
  (Deluxe, Remastered, démo…) restent des jeux séparés. Les
  doublons déjà présents sont fusionnés à l'ouverture, au scan et
  en arrière-plan. Correction v1.1.0 (retour réel du 25/12) : le
  dossier parent d'une boutique (Steam, HoYoPlay, Epic Games…) ne
  fusionne plus des jeux distincts entre eux, une copie ne peut
  plus faire disparaître les deux plaquettes, et un jeu confirmé
  disparu par une fusion fautive est restauré exactement une fois
  depuis le registre — jamais après un retrait explicite.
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
message de bienvenue (une seule fois) et prépare la première détection de
tes jeux, avec progression visible jusqu'à la fin. Pour que la
reconnaissance automatique puisse identifier les jeux, configure d'abord
tes clés IGDB comme expliqué dans
[Configurer l'application](#configurer-lapplication), puis relance un
scan depuis le Gaming Hub. Les jeux reconnus avec certitude sont ajoutés,
les outils sont ignorés en silence, et seuls les doutes réels te sont
posés — une fois, jamais deux.

Les jaquettes et métadonnées viennent d'IGDB (et de SteamGridDB en
repli). Tes clés API restent sur ta machine : saisies dans
**Paramètres → Général → Clés API**, chiffrées pour ton compte
Windows (DPAPI), jamais dans un dépôt ni un chat.

---

## Configurer l'application

Launcher fonctionne sans compte Launcher. La configuration utile se fait
en trois endroits : les clés IGDB pour reconnaître automatiquement les
jeux, la clé SteamGridDB optionnelle pour davantage de jaquettes, et les
**Paramètres** de l'application pour le comportement au quotidien.

### 1. Configurer IGDB (reconnaissance automatique des jeux)

IGDB sert à identifier les applications détectées, décider lesquelles
sont des jeux, récupérer leurs métadonnées et leurs jaquettes. Sans ces
clés, Launcher s'ouvre normalement et l'ajout manuel reste possible, mais
la reconnaissance automatique ne peut pas trancher.

1. Connecte-toi à Twitch, puis ouvre la
   [console développeur Twitch](https://dev.twitch.tv/console/apps).
   Twitch peut demander l'authentification à deux facteurs avant de
   permettre la création d'une application.
2. Clique sur **Register Your Application** / **Enregistrer votre
   application**.
3. Donne-lui un nom de ton choix, par exemple `Launcher personnel`.
4. Dans **OAuth Redirect URLs**, saisis `https://localhost`.
   Cette adresse n'est pas utilisée par Launcher pour te connecter : elle
   est simplement demandée par le formulaire Twitch.
5. Choisis une catégorie, par exemple **Game Integration**, puis
   **Client Type : Confidential**.
6. Enregistre l'application, ouvre **Manage**, note le **Client ID**,
   puis clique sur **New Secret** pour générer le **Client Secret**.

Enregistre ensuite ces deux valeurs **dans l'application** (v0.9.8,
plus aucune commande à taper) :

1. Ouvre **Paramètres → Général → Clés API (IGDB / SteamGridDB)**.
2. Colle le **Client ID** et le **Client Secret** dans les champs
   masqués (guillemets et espaces collés par erreur sont nettoyés).
3. Clique **Enregistrer les clés**, puis **Tester IGDB** : le test
   dit exactement si le jeton Twitch et l'API IGDB acceptent tes
   clés, ou quelle étape refuse et pourquoi (HTTP, message assaini,
   aucun secret affiché).
4. Lance un scan depuis le **Gaming Hub** : les candidats conservés
   sont retentés, sans redémarrage de l'application.

> **Ne colle jamais ton Client Secret dans un chat, une capture
> d'écran, un rapport de bug ou le code source.** Il est stocké
> chiffré pour ton compte Windows (DPAPI), dans le dossier de
> données de cette version de l'app. Si tu génères un nouveau secret
> dans Twitch, l'ancien cesse de fonctionner : ressaisis le nouveau
> dans Paramètres et reteste.

Une correspondance IGDB certaine est ajoutée automatiquement, un
outil sans correspondance est ignoré en silence et seul un doute
réel te pose une question. Ta réponse est ensuite mémorisée.
Les anciennes clés *user secrets* .NET restent lues en repli si un
champ est vide : rien à refaire si elles fonctionnaient déjà.

### 2. Configurer SteamGridDB (optionnel, jaquettes supplémentaires)

SteamGridDB est un repli pour les jaquettes : IGDB est essayé d'abord.
Sans clé SteamGridDB, Launcher fonctionne toujours et affiche un
placeholder propre lorsqu'aucune jaquette IGDB n'est disponible.

1. Crée un compte sur [SteamGridDB](https://www.steamgriddb.com/).
2. Ouvre les préférences de ton compte, section **API**, et génère une
   clé API.
3. Colle-la dans **Paramètres → Général → Clés API**, champ
   **SteamGridDB — clé API**, clique **Enregistrer les clés** puis
   **Tester SteamGridDB** (cause exacte si la clé est refusée,
   limite 429, réseau ou erreur serveur).

Comme le Client Secret IGDB, cette clé ne doit jamais être publiée
ni collée dans un chat. Elle est chiffrée pour ton compte Windows.
Relance ensuite un scan : les jaquettes manquantes seront retentées
(placeholder propre en attendant, jamais bloquant).

### 3. Régler Launcher dans les Paramètres

Ouvre **Paramètres → Général**. Chaque réglage est enregistré et appliqué
immédiatement, sans redémarrage de l'application :

- **Démarrer avec Windows** : après le premier enregistrement des jeux,
  Launcher démarre réduit dans la zone de notification. Décoche-le si tu
  préfères l'ouvrir toi-même.
- **Surveiller les nouveaux jeux en arrière-plan** : vérifie
  périodiquement et au retour de veille si de nouveaux jeux sont
  installés. Un jeu certain est ajouté automatiquement ; un doute crée
  une notification sans ajout automatique.
- **Intervalle de vérification** : choisis **15 min**, **30 min**,
  **1 h** ou **2 h**. Le nouvel intervalle est relu et appliqué tout de
  suite.
- **Notifications** : dans la catégorie Notifications, règle les alertes
  internes et Windows selon ce que tu veux voir.
- **Bibliothèque et reconnaissance** : les jeux déjà enregistrés et tes
  réponses sont conservés sans réindexation complète à chaque scan.

### 4. Ajouter un jeu manuellement

Si un jeu portable ou hors magasin n'apparaît pas après un scan :

1. Ouvre **Paramètres → Général → Bibliothèque et reconnaissance**.
2. Clique sur **Ajouter un jeu…** pour choisir son `.exe`, son raccourci
   `.lnk`/`.url` ou son lanceur `.bat`/`.cmd`, ou sur
   **Ajouter depuis un dossier…** pour choisir son dossier.
3. Vérifie ou corrige le nom proposé, puis confirme l'ajout.

Launcher cherche une jaquette IGDB, refuse les doublons sans écraser
l'entrée existante et marque le jeu comme manuel : aucun scan ultérieur
ne le retirera. L'ajout manuel complète la détection automatique, il ne
la remplace pas.

### 5. Ajouter une jaquette manuellement

Si un jeu reste sans jaquette après les scans :

1. Ouvre **Paramètres → Général → Bibliothèque et reconnaissance**.
2. Clique sur **Ajouter une jaquette…**, à côté de **Ajouter un jeu…**.
3. Choisis le jeu sans jaquette dans la liste.
4. Choisis la source de l'image :
   - **Image sur cet ordinateur…** : un fichier PNG, JPG, WebP, GIF ou
     BMP déjà sur ton PC ;
   - **Depuis une URL (https)…** : l'adresse https directe de l'image ;
   - **Rechercher automatiquement (IGDB / SteamGridDB)** : Launcher
     retente la recherche de jaquette pour ce jeu précis.

L'image est vérifiée (vraie image, taille raisonnable), copiée dans le
dossier local des jaquettes et appliquée immédiatement. Si l'image est
invalide ou introuvable, rien n'est écrasé : réessaie avec une autre.

### 6. Vérifier que tout est configuré

Après avoir enregistré les clés et rouvert Launcher :

1. Lance un scan depuis le **Gaming Hub** et laisse la progression aller
   jusqu'au bout.
2. Vérifie les compteurs affichés : applications inspectées, jeux
   ajoutés, ignorées et doutes réels.
3. Ouvre un jeu ajouté et clique sur **Lancer** : le vrai exécutable du
   jeu doit démarrer, jamais son icône ou sa jaquette.
4. Si une jaquette manque, relance un scan plus tard, ou ajoute-la à la
   main via **Ajouter une jaquette…** (image locale, URL https ou
   recherche IGDB / SteamGridDB).

---

## Personnaliser le nom affiché

La version publique peut porter **ton** nom. Ouvre **PowerShell**
(menu Démarrer → tape « PowerShell » → Entrée), puis va **dans le
dossier d'installation** de Launcher. Par défaut (installation pour
ton compte), ce dossier est :

```text
%LocalAppData%\Programs\Launcher
```

Copie-colle cette commandes dans PowerShell :

```powershell
cd "$env:LocalAppData\Programs\Launcher"
.\Launcher.exe --set-display-name "Mon Nom"
.\Launcher.exe --get-display-name
```

Pour annuler :

```powershell
cd "$env:LocalAppData\Programs\Launcher"
.\Launcher.exe --reset-display-name
```

Si tu as installé Launcher pour **tous les utilisateurs** (dossier
`C:\Program Files\Launcher`), remplace la première commande par :

```powershell
cd "C:\Program Files\Launcher"
```

puis lance les mêmes commandes `.\Launcher.exe …` ci-dessus. Si tu
as choisi un autre dossier à l'installation, fais `cd` vers ce
dossier-là à la place.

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

Envois limités côté application (1 par minute, 5 par jour). Le rapport
part en HTTPS vers le serveur de rapports intégré à la version publique.
Hors ligne ou si ce serveur est injoignable, il reste en file locale sur
ta machine et un nouvel essai a lieu au prochain démarrage avec
connexion.
Contrat technique complet : [`docs/bug-report-contract.md`](https://github.com/LumizYT/Lumiz-Launcher/blob/lumiz/final-version/docs/bug-report-contract.md).

---

## Réinitialiser l'application

**Paramètres → Réinitialiser l'app** repart de zéro sans rien détruire :
après confirmation, l'application redémarre et l'ancien dossier de
données est **renommé en sauvegarde datée** à côté du nouveau (jamais
supprimé, jamais écrasé). Tes clés API chiffrées (DPAPI) restent
intactes, pas besoin de les ressaisir. Si tu changes d'avis, l'ancienne sauvegarde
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
- **Clés API personnelles** chiffrées DPAPI pour ton compte Windows, dans le dossier de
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
├── api-credentials.dpapi.json  clés API chiffrées (DPAPI, ton compte)
├── GamingHub\Covers\      jaquettes téléchargées
└── BugReports\            rapports en file locale (si hors ligne)
```

Les sauvegardes de réinitialisation sont des dossiers datés à côté de
`%LocalAppData%\Launcher\`. Les exports du Backup Manager sont des
archives ZIP. Une mise à jour ne supprime jamais tes données.

---

## Dépannage

- **Double-clic sur `Install Launcher.exe` : aucune fenêtre** :
  la fenêtre doit s'ouvrir immédiatement, avant tout téléchargement.
  Si Windows affiche SmartScreen, choisis **Informations
  complémentaires → Exécuter quand même** (fichier du lien officiel,
  SHA-256 conforme). Si un antivirus analyse le fichier, attends
  quelques secondes puis réessaie. En cas d'erreur, l'installateur
  affiche un message et écrit le détail dans
  `%LocalAppData%\Launcher\installer-error.log` : joins ce fichier à
  ton rapport de bug.
- **L'installateur ne télécharge rien / erreur de manifeste** : vérifie
  ta connexion, puis que l'URL du manifeste affichée commence par
  `https://` et pointe vers la dernière release GitHub. Ne télécharge pas
  le payload ou le manifeste à la main pour contourner l'erreur :
  l'installateur doit vérifier le manifeste et le SHA-256 avant
  d'extraire quoi que ce soit.
- **Les jeux ne sont pas reconnus automatiquement** : ouvre
  **Paramètres → Général → Clés API**, vérifie l'état affiché, clique
  **Tester IGDB** et lis la cause exacte (jeton Twitch refusé, API
  IGDB refusée, réseau, limite…). Corrige la saisie si besoin,
  enregistre, reteste, puis relance un scan : aucun redémarrage
  nécessaire, les candidats conservés sont retentés. Ne régénère pas
  le Client Secret Twitch sans raison : cela invalide l'ancien.
- **SmartScreen « éditeur inconnu »** : attendu pour un binaire récent
  sans longue réputation. Ne continue que si le fichier vient du lien
  officiel et que son SHA-256 correspond à l'empreinte publiée.
- **Un jeu n'apparaît pas** : lance un nouveau scan depuis le Gaming Hub ;
  s'il manque encore, ajoute-le à la main via Paramètres → Général
  (exe, raccourci ou dossier). Un ajout manuel n'est jamais retiré par
  les scans.
- **Une jaquette est absente** : un placeholder propre s'affiche et la
  récupération est retentée au scan suivant ; ce n'est jamais bloquant.
  Tu peux aussi l'ajouter toi-même : Paramètres → Général →
  **Ajouter une jaquette…** (image locale, URL https ou recherche
  automatique IGDB / SteamGridDB).
- **Minecraft apparaît en double** (Microsoft Store + Minecraft
  Launcher) : depuis la v0.9.9, un scan fusionne les deux accès en un
  seul jeu « Minecraft », lancé par le Minecraft Launcher, jaquette et
  épinglage conservé. Launcher ne s'ajoute pas non plus lui-même.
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
uniquement, endpoint Funnel réel intégré par défaut :
`https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports` ; remplacement explicite possible) :

```powershell
dotnet build -p:LauncherFlavor=Public -p:LauncherBugReportEndpoint=https://rapports.example.fr/launcher/bug-reports
```

### Installateur, payload, serveur

- Installateur et désinstallateur publics : WinForms minimal, aucune
  dépendance NuGet, publication win-x64 autonome en fichier unique.
  Détails : [`installer/README.md`](https://github.com/LumizYT/Lumiz-Launcher/blob/lumiz/final-version/installer/README.md).
- Packaging du payload public (zip + manifeste SHA-256, signature ECDSA
  optionnelle, refus de tout fichier portant une marque privée) :
  `installer/packaging/package_payload.py`.
- Contrat des rapports de bug :
  [`docs/bug-report-contract.md`](https://github.com/LumizYT/Lumiz-Launcher/blob/lumiz/final-version/docs/bug-report-contract.md).
- État et options de distribution publique :
  [`docs/DISTRIBUTION-PUBLIQUE.md`](https://github.com/LumizYT/Lumiz-Launcher/blob/lumiz/final-version/docs/DISTRIBUTION-PUBLIQUE.md) ;
  plan de serveur de distribution isolé (préparé, **non exécuté**,
  autorisation explicite requise) :
  [`docs/SERVEUR-DISTRIBUTION-ISOLE.md`](https://github.com/LumizYT/Lumiz-Launcher/blob/lumiz/final-version/docs/SERVEUR-DISTRIBUTION-ISOLE.md).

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
