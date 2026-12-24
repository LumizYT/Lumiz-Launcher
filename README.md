# Lumiz Launcher

**L'espace de travail du Laboratoire Lumiz.**

Lumiz Launcher est une application Windows de bureau développée en C# / WPF avec .NET 10. Elle rassemble les outils du Laboratoire Lumiz dans une interface modulaire, avec une priorité : **le confort avant tout**.

La version complète est développée sur la branche `lumiz/final-version`. La branche `main` reste inchangée pendant cette phase de construction.

## Jaquette what-the-golf? : nom cache sûr, échec silencieux (v0.8.5)

Retour réel de Liam le 23/12 à 23 h 36 sur la v0.8.4 : popup d'erreur « La syntaxe du nom de fichier, de répertoire ou de volume est incorrecte » sur `Covers\what-the-golf?.jpg.tmp`. Cause : le nom du fichier cache jaquette venait de la normalisation IGDB (minuscules seulement), le « ? » du titre « what the golf? » passait tel quel dans le chemin, interdit sous Windows, et l'erreur d'écriture SteamGridDB remontait jusqu'à la popup du scan. Animations/design inchangés, toujours aucune intégration « Programmes et fonctionnalités » :

- **Assainissement partagé des noms cache** (IGDB et SteamGridDB, seuls noms de fichiers dérivés d'un titre de jeu dans l'app ; les sauvegardes sont datées, aucun export ne porte un nom de jeu) : caractères interdits Windows `< > : " / \ | ? *` et contrôles remplacés, points/espaces de fin retirés, noms réservés CON/PRN/AUX/NUL/COM1-9/LPT1-9 neutralisés, longueur bornée, extension image validée. Quand l'assainissement modifie le titre, un suffixe hash du titre d'origine distingue les collisions (« Golf? » et « Golf! » ne partagent pas un fichier) ; un titre propre garde son nom historique (« genshin-impact.jpg »), aucun re-téléchargement forcé. Temporaire atomique unique dans le même dossier, nettoyé en cas d'échec.
- **Échec de jaquette jamais bloquant** : téléchargement ou écriture en échec = placeholder propre à l'écran et retry silencieux au prochain scan, plus aucune popup pour une jaquette. L'entrée « what the golf? » déjà en bibliothèque est réparée au premier scan v0.8.5 (jaquette récupérée sous nom sûr).
- Seul le test réel de Liam tranche : exe non lancé sous Windows côté développement.

## Ajout manuel et vraie détection élargie (v0.8.4)

Retour réel de Liam le 23/12 à 22 h 47 sur la v0.8.3 (« Sa marche dans l'ensemble ») : des jeux manquaient encore, dont Minecraft et Roblox, et les jeux hors vrais stores. Pas de nom codé en dur : causes racines corrigées et sources élargies, animations/design inchangés, toujours aucune intégration « Programmes et fonctionnalités » :

- **Bouton « Ajouter un jeu… » caché dans Paramètres > Général > Bibliothèque et reconnaissance** : sélecteur exe/raccourci (.lnk/.url résolus) ou dossier (exe réel résolu), nom prérempli modifiable, recherche IGDB de la jaquette/métadonnées, confirmation claire, doublon détecté sans écraser l'entrée existante. Un jeu manuel est marqué en base (schéma v5) et n'est jamais retiré par un scan, un nettoyage ou une réindexation ; seul « Retirer » dans le Gaming Hub peut l'enlever.
- **Cause Minecraft/Roblox** : « Minecraft Launcher » et « Roblox Player » ne correspondaient pas aux titres IGDB « Minecraft »/« Roblox » (similarité sous le seuil de doute, skip silencieux) ; le suffixe d'accès Launcher/Player est désormais retiré du nom cherché. Minecraft Bedrock (Microsoft Store) vit dans WindowsApps sans entrée Uninstall : les packages Store sont lus dans le registre AppModel (lecture seule) et lancés par shell:AppsFolder, les applications Microsoft intégrées (Photos…) restant écartées. Roblox s'installe dans %LocalAppData%\Roblox\Versions\version-xxx : les installations à versions sont inspectées, Roblox Studio (outil de création) écarté sans question.
- **Sources élargies** en plus de la v0.8.3 : bibliothèques Riot Games, EA Games/Origin Games, Ubisoft Game Launcher\games, Amazon Games\Library, itch.io (apps), GOG Galaxy\Games, raccourcis protocole (steam://, roblox-player:, minecraft:), et dossiers portables/hors store (Program Files, Program Files (x86), %LocalAppData%, %LocalAppData%\Programs, %AppData% : exe réel + structure de jeu data/assets/engine…, un niveau seulement, aucun scan récursif du disque).
- **Bibliothèque de boutique établie** (Steam/Epic/GOG/HoYoPlay/Xbox/Riot/EA/Ubisoft/Battle.net/Rockstar/Amazon/itch) : un jeu y est ajouté même si IGDB ne le connaît pas. Microsoft Store et dossiers portables restent tranchés par IGDB + signaux convergents ; Photos/Windhawk/outils toujours skip sans question.
- Cache IGDB re-versionné une fois (search:v084), limite 4 requêtes/seconde, compteurs par source, réponses durables, anti-purge et jaquettes placeholder intacts. Seul le test réel de Liam tranche : exe non lancé sous Windows côté développement.

## Faux positifs, jeux manquants et jaquettes (v0.8.3)

Correctif du retour réel de Liam le 23/12 à 21 h 50 sur la v0.8.2 (59 inspectées, 5 ajoutés, 53 ignorées, 1 doute) : Photos (application Windows) et Windhawk (outil de barre des tâches, pris pour le jeu Windhawk 2010) ajoutés comme jeux, miniatures Photos/Genshin Impact noires, jeux manquants dont Petit Planet. Animations/design inchangés, toujours aucune intégration « Programmes et fonctionnalités » :

- **Signaux convergents exigés** : le nom identique seul ne suffit plus quand l'éditeur est inconnu (cause exacte des faux positifs v0.8.2). Certain = nom identique + éditeur compatible, ou bibliothèque boutique/dossier de jeux, ou jeu IGDB existant sur PC au nom distinctif ; éditeur contradictoire = jamais certain ; homonyme IGDB sans version PC = skip sans question ; application système Windows (WindowsApps/SystemApps/System32, app Microsoft intégrée au nom générique) ou outil établi (windhawk.exe) = skip silencieux avant toute requête.
- **Découverte multi-sources** en plus du registre : bibliothèques Steam (libraryfolders.vdf + appmanifest_*.acf, exe réel dans steamapps\common), manifests Epic Games (*.item), registre GOG en lecture seule, dossiers de jeux connus sur disques fixes (HoYoPlay\games — la source qui trouve Petit Planet —, XboxGames, Epic Games, GOG Games, Games, Jeux), raccourcis menu Démarrer/Bureau résolus. Déduplication par exe réel, la source boutique gagne, compteurs inspectées par source affichés.
- **Jaquettes** : cause de la carte noire Genshin = seule la jaquette SteamGridDB locale était affichée, l'URL IGDB stockée n'était ni téléchargée ni liée. Désormais couverture IGDB (t_cover_big) téléchargée en cache local d'abord, repli SteamGridDB, un retry sur échec temporaire, réparation des jaquettes manquantes des jeux déjà en bibliothèque au scan, URL IGDB affichée en repli et placeholder dégradé violet-cyan + initiale si aucune jaquette : jamais de carte noire vide.
- **Nettoyage unique des faux positifs** au premier scan v0.8.3 : Photos/Windhawk entrés sur le seul nom sont retirés sans question et ignorés définitivement, seulement si les signaux non-jeu sont établis et que Liam n'y a jamais joué ; jeux joués/confirmés intouchables, et après ce nettoyage un ajout manuel n'est plus jamais retiré.
- Cache IGDB re-versionné une fois (le négatif v0.8.2 est invalidé pour les nouvelles sources/noms corrigés), limite 4 requêtes/seconde et réponses durables intactes. Seul le test réel de Liam tranche : exe non lancé sous Windows côté développement.

## Scan IGDB à la racine : skip si rien, doute réel seulement (v0.8.2)

Correctif du premier test IGDB réel de Liam le 23/12 au soir : 65 applications en « À vérifier » (7-Zip, Android Studio, 3uTools…), Steam ajouté comme un jeu, et un scan qui n'inspectait pas toutes les applications. Animations et design violet/cyan inchangés, toujours aucune intégration « Programmes et fonctionnalités » (app non validée par Liam) :

- **Chaque application installée est inspectée** : registre Uninstall en lecture seule, HKLM + HKCU, vues 64 et 32 bits explicites. L'exécutable réel est résolu même sans DisplayIcon exploitable (icône .ico/.dll, désinstallateur, chemin absent) via le dossier d'installation ; doublons entre vues dédupliqués ; seuls composants système et mises à jour enfants sont écartés.
- **Règle IGDB de Liam** : chaque nom (nettoyé de la version/architecture, ex. « 7-Zip 26.06 (x64) » → « 7-Zip ») est cherché dans IGDB. Correspondance certaine = ajout automatique ; IGDB ne trouve rien = **skip silencieux, aucune question** (les outils ne sont jamais exclus par une liste arbitraire qui pourrait masquer un jeu) ; doute réel seulement (nom approchant, ou nom identique mais éditeur différent) = « À vérifier », notifié une seule fois, réponse enregistrée définitivement et jamais reposée.
- **Lanceurs/plateformes exclus** avant toute requête IGDB (Steam, Epic Games Launcher, GOG Galaxy, EA app, Ubisoft Connect, Battle.net, Riot Client, Rockstar…) ; un lanceur entré en bibliothèque avant la v0.8.2 (Steam chez Liam) en est retiré au premier scan, sans question.
- **Reclassification unique des anciens « À vérifier »** au premier scan v0.8.2 (manuel ou arrière-plan) : skip si IGDB ne trouve rien, ajout si certain, seuls les doutes réels restent. Les réponses oui/non/ignorer déjà données sont intactes.
- **IGDB injoignable n'est pas une réponse** : aucune décision enregistrée, aucune question, le prochain scan retente. Limite IGDB respectée (4 requêtes/seconde, espacement 260 ms) et cache base des résultats positifs **et négatifs** : un outil déjà skippé n'est jamais re-interrogé.
- **Bouton « Lancer » réparé** (bug signalé par Liam le 23/12 au soir : Stumble Guys ouvrait la visionneuse d'images sur un .ico) : le lancement exécute toujours l'exe réel du jeu, jamais une icône/image ; les entrées existantes dont le chemin stocké pointe vers une icône (ancien DisplayIcon) sont réparées vers l'exe du dossier d'installation au premier scan et au clic « Lancer ».
- **Compteurs honnêtes affichés** en fin de scan : applications inspectées, jeux ajoutés, ignorées sans question, doutes réels, IGDB injoignable à retenter, lanceurs retirés. Progression « Analyse IGDB i/N » pendant le scan.
- Seul le test réel de Liam tranche : l'exe n'est pas lancé sous Windows côté développement.

## Notifications qui disparaissent pour de bon (v0.8.1)

Correctif des bugs signalés par Liam le 21/12 au soir après le test réel de la v0.8.0, sans toucher aux animations ni au design violet/cyan, et sans intégration « Programmes et fonctionnalités » (toujours en attente de sa validation de l'app terminée à 100 %, les jeux n'ayant pas pu être testés faute de clés IGDB) :

- **« Marquer comme lu » fait disparaître la carte immédiatement**, comme sur WhatsApp : écran, badge et base affichée sont mis à jour ensemble, et la carte ne revient pas au redémarrage. Les cartes déjà lues par une ancienne version ne sont plus réaffichées.
- **La réponse est enregistrée durablement** : lue ou supprimée, une notification à clé anti-doublon n'est jamais re-signalée et la même question n'est jamais reposée, effacement d'historique et redémarrage compris.
- **Message de bienvenue une seule fois** : il est persisté comme une vraie notification anti-doublon sur une base neuve ; lu ou effacé, il ne réapparaît plus au lancement suivant. Sur une base déjà utilisée par une version précédente, il n'est pas réaffiché à la mise à jour.
- **Effacement depuis les Paramètres** : il vide aussi la liste affichée et le badge, pas seulement la base.
- Audit ciblé : l'id exact de la ligne insérée est rendu à l'interface (deux publications rapprochées sans clé anti-doublon ne peuvent plus partager le même id et faire disparaître la mauvaise carte), et un ajout déjà lu ou en doublon anti-doublon est écarté à l'écran.
- Seul le test réel de Liam tranche : l'exe n'est pas lancé sous Windows côté développement.

## Instance unique et désinstallateur autonome (v0.8.0)

- **Instance unique** (bug signalé par Liam le 2026-12-20 : chaque lancement créait une nouvelle instance et une nouvelle icône tray) : la première instance tient un mutex nommé pendant toute sa vie et écoute deux événements nommés. Un second lancement ramène la fenêtre existante au premier plan (affichée si elle était dans le tray, restaurée si elle était réduite, état maximisé conservé, clignotement dans la barre des tâches si Windows refuse le premier plan) puis quitte, sans créer ni fenêtre, ni tray, ni scan. Un lancement `--background` en double (démarrage avec Windows alors que l'app tourne déjà) quitte en silence sans faire surgir la fenêtre. « Quitter » du tray libère le verrou ; la relance après réinitialisation le libère avant de relancer et porte un argument de passage de relais qui fait attendre la libération en cas de course. Le clic tray passe par le même chemin de retour au premier plan.
- **Désinstallateur propre autonome et léger** : `LumizLauncher.Uninstall.exe` livré dans le zip (double-clic), petit projet console séparé sans WPF (`LumizLauncher.Uninstall/`, .NET 8 self-contained single-file trimmed, quelques Mo) réutilisant le plan pur `UninstallPlan` — la première version livrée était une copie complète de l'exécutable principal (163 Mo) et rendait le zip trop gros à héberger. Confirmation console en français (1 garder mes données / 2 supprimer mes données / 3 annuler, Entrée seule = annuler), relance depuis une copie temporaire `%TEMP%` qui s'efface après coup, aucun droit administrateur requis. Ou `LumizLauncher.exe --uninstall`, ou bouton « Désinstaller Lumiz Launcher » dans Paramètres → Général. Confirmation claire en français avec trois choix (désinstaller en gardant mes données / désinstaller en supprimant mes données / annuler). L'app en cours est fermée proprement via l'événement d'instance unique (jamais tuée de force ; si une ancienne version tourne, Liam est invité à la fermer via le tray puis à réessayer), le démarrage automatique est retiré seulement s'il pointe sur notre exécutable, les raccourcis Bureau/menu Démarrer seulement s'ils portent notre nom et pointent réellement sur notre exécutable, et seuls les fichiers connus de l'app sont supprimés dans le dossier d'installation (le dossier lui-même seulement s'il devient vide : un zip extrait sur le Bureau n'emporte rien d'autre). La suppression passe par une copie temporaire de l'exécutable, qui se nettoie après coup. « Supprimer mes données » supprime en plus le dossier `%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher`, ses sauvegardes datées de réinitialisation et les clés API IGDB/SteamGridDB en user secrets. Les jeux et projets de Liam ne sont jamais touchés.
- **Pas d'intégration « Programmes et fonctionnalités » pour l'instant** : décision de Liam, l'intégration comme vraie app Windows se fera seulement quand il validera l'app terminée à 100 %. Aucune écriture dans la clé registre Uninstall (un test garde-fou le vérifie : cette clé n'est lue qu'en lecture seule par la découverte des applications installées).
- Animations et design bleu-noir violet/cyan inchangés. Seul le test réel de Liam tranche : l'exe n'est pas lancé sous Windows côté développement.

## Retour aux animations et intervalle enfin pris en compte (v0.7.4)

- **Correction de cap demandée par Liam** : la v0.7.3 avait supprimé les animations et forcé le rendu logiciel, il refuse. **Retour à l'état visuel v0.7.2** : animations de transition restaurées (fondu entrant + glissement des pages, modules et panneau contextuel), ombres et halos restaurés, halo violet de la fenêtre principale restauré, **plus de rendu logiciel forcé**. Seul le correctif anti-fantôme du ComboBox, neutre visuellement, est conservé (texte de sélection dessiné une seule fois, zone éditable masquée en `Collapsed`, coche des cases en visibilité).
- **Le vrai bug, l'intervalle** : sélectionner un autre intervalle restait sur « toutes les 30 minutes », paramètre non pris en compte, malgré la persistance v0.7.2. Le menu déroulant est remplacé par une **rangée de boutons d'options à clic direct** (15 min / 30 min / 1 h / 2 h) : le clic écrit en base, relit la valeur réellement persistée, et l'affichage (bouton actif + texte « Intervalle actuel : … ») suit cette valeur relue. Aucun popup, aucun réalignement ne peut écraser le choix. Logique pure et testée dans `WatchIntervalSelector`.
- Seul le retest réel de Liam tranche : l'exe n'est pas lancé sous Windows côté développement.

## Clignotement des menus, second correctif (v0.7.3)

- Le clignotement des menus déroulants persistait en réel sur la v0.7.2 (vidéo de Liam le 19/12 : menu de l'intervalle qui clignote, « Toutes les 15 minutes » en fantôme sous le champ, traces pendant les transitions Général/Notifications). Correctif différent de la v0.7.2 : **plus aucune animation de transition** (fondu entrant et glissement supprimés, remplacement instantané des pages et modules, panneau contextuel instantané), **popup ComboBox non transparent** (`AllowsTransparency=False`, fenêtre classique, coins carrés, plus de fenêtre superposée), **rendu logiciel WPF forcé** au démarrage (la RTX 3060 de Liam est en erreur 43 sous Windows, le rendu matériel n'y est pas fiable ; l'interface légère et sans animation s'y prête), halos de focus et ombres des conteneurs parents retirés, fonds semi-transparents du design system rendus opaques, texte de sélection du ComboBox dessiné une seule fois (zone éditable masquée en `Collapsed`, présentateur masqué en mode éditable), coche des cases à cocher en visibilité plutôt qu'en opacité.
- Seul le retest réel de Liam tranche : l'exe n'est pas lancé sous Windows côté développement.

## Réinitialisation et correctifs d'affichage (v0.7.2)

- **Bouton « Réinitialiser l'app »** (Paramètres → Général → Données locales, demandé par Liam) : confirmation claire d'abord (défaut sur Non), puis l'ancien dossier de données est **renommé en sauvegarde datée** à côté de l'actuel, jamais supprimé, un dossier vide est recréé et l'app redémarre comme si elle venait d'être installée (jeux, projets, notes et réglages à zéro, premier enregistrement des jeux à refaire). Les clés IGDB et SteamGridDB en user secrets, hors du dossier, restent intactes. Verrous gérés dans l'ordre : surveillance arrêtée et attendue, pools SQLite vidés avant chaque tentative de renommage (retenté quelques fois), tray fermé avant la relance (pas d'icône fantôme ni de double instance). En cas d'échec, les données actuelles sont intactes et l'arrière-plan repart.
- **Menus déroulants et cases à cocher qui clignotaient** : le popup ComboBox n'a plus ni animation de fondu ni ombre portée sur fenêtre transparente, son fond et ses éléments sont 100 % opaques (plus de cartes visibles en transparence par-dessus le contenu). Les transitions de pages (Paramètres Général/Notifications et modules) remplacent le contenu immédiatement, seule la nouvelle page entre en fondu, et les horloges d'animation sont retirées à la fin : plus de traces de l'autre page ni de calque animé sous les contrôles.
- **Intervalle de vérification** : choisir 15 minutes restait affiché 30. Le choix est maintenant persisté dès le changement et à la fermeture du menu, puis relu en base pour que l'affichage suive toujours la valeur réellement enregistrée.

## Derniers correctifs (v0.7.1)

- **Paramètres appliqués immédiatement** : changer l'intervalle de vérification réveille tout de suite la surveillance, qui recalcule l'échéance depuis la dernière vérification (raccourcir peut déclencher une vérification immédiate, allonger la repousse) ; réactiver la surveillance lance une vérification immédiate, la désactiver gare la boucle sans vérification ; notifications Windows relues à chaque alerte ; démarrage avec Windows appliqué dans le registre dès le basculement. Plus aucun réglage n'attend la fin du cycle en cours ni un redémarrage.
- **Paramètres fusionnés** : les zones Général et Gaming Hub, quasi identiques, ne font plus qu'une seule zone Général (démarrage, surveillance, bibliothèque, version, données) ; Notifications reste distincte et le réglage Notifications Windows n'existe plus qu'à un seul endroit. Aucun réglage perdu.
- **Textes collés** : les en-têtes titre + compteur/valeur (File Manager « EMPLACEMENTS RAPIDES » + nombre d'emplacements, Hardware Monitor, Network Monitor, Backup Manager) ne se collent plus : le dernier élément du DockPanel ne remplit plus l'espace restant et garde une marge.

## Retours de test réel (v0.7.0)

- **Project Manager** : le pourcentage suit immédiatement les étapes cochées. État automatique (en cours par défaut, terminé quand toutes les étapes sont cochées, retour en cours si on décoche), plus de choix manuel ; bouton pause/reprendre (⏸/▶) à côté de « Supprimer le projet », pause persistée en base. Un projet en pause ne passe pas terminé tout seul : à la reprise, l'état automatique est recalculé.
- **Navigation** : le surlignage violet suit le module actif (il restait figé sur Gaming Hub).
- **Notes** : titre renommable dans l'éditeur (étiquette « Titre de la note »), persisté en base, liste mise à jour en direct, notes existantes conservées.
- **Game Tracker supprimé** (module, navigation, vues, services, modèles). Choix documenté : la table `tracker_entries` et ses données restent en place dans `lumiz.db`, sans usage, pour ne casser aucune base existante ; la migration du JSON historique et l'inclusion du dossier historique dans les sauvegardes restent assurées.
- **Paramètres** : vrais réglages persistés en base avec effet réel — démarrage avec Windows, surveillance des nouveaux jeux, intervalle de vérification (15/30/60/120 min, relu à chaque cycle, effet sans redémarrage), notifications Windows désactivables (la notification reste dans l'app), effacement de l'historique des notifications. Les catégories décoratives ont été retirées.
- **Textes entiers** : plus aucun texte tronqué par `TextTrimming` dans les modules, retour à la ligne partout (listes, cartes, chemins), styles de texte du design system en `Wrap`, fenêtre de confirmation à hauteur automatique avec défilement si besoin.

## Correctifs (v0.6.1)

Trois bugs signalés après le test réel de la v0.6.0 : texte invisible dans les champs de saisie (le `PART_ContentHost` des templates TextBox ne recevait pas le `Foreground`, texte noir sur fond sombre), défilement molette/pavé tactile bloqué dans certains écrans (défilement au pixel dans listes et grilles, style ScrollViewer implicite, transmission du défilement au parent quand le contrôle interne est en butée, zone de module défilable), et sauvegardes supprimées restant affichées dans le Backup Manager (liste relue depuis le disque, surveillance du dossier, rafraîchissement à chaque affichage).

## Interface (v0.6.0)

Nouvelle identité visuelle : fond bleu-noir froid, accent violet électrique vers cyan, boutons plats très arrondis, cartes épurées, nouveau logo (L blanc sur tuile dégradée violet-cyan). L'ancienne identité jaune/dorée est abandonnée ; des tests garde-fous empêchent son retour dans les XAML. Aucun changement fonctionnel : base SQLite, modèle incrémental, décisions, arrière-plan, notifications et démarrage automatique inchangés.

## Données et modèle incrémental (v0.5.0)

Toutes les données vivent dans une base SQLite unique : `%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher\lumiz.db` (jeux, décisions, projets et étapes, notes, suivi des jeux, réglages, notifications), schéma versionné (v4). Au premier lancement, les anciens fichiers JSON (`library.json`, `projects.json`, `notes.json`, `games.json`) sont migrés automatiquement, une seule fois, avec vérification des compteurs ; les JSON sont conservés en `.bak` et jamais supprimés.

Comme Lumiz Search, la base est la source de vérité et tout est incrémental :

- Une fois un jeu enregistré (reconnaissance certaine ou réponse « oui »), il est gardé en base et n'est **jamais réindexé** à chaque lancement. Le bouton **« Rechercher les nouveautés »** n'analyse que les applications jamais vues ; seul le bouton explicite **« Réindexer complètement »** (avec confirmation) relance une reconnaissance complète, en respectant les réponses « non » et « ignorer » déjà données.
- Les réponses **oui / non / ignorer / reporter** sont enregistrées durablement (table `game_decisions` : `confirmed`, `rejected`, `ignored`, `deferred`, avec date et nom) et la même question n'est **jamais reposée**, ni au scan, ni en arrière-plan, ni après redémarrage. Les applications reportées restent répondables dans la section **« À vérifier »** du Gaming Hub, sans jamais être re-notifiées.
- La surveillance d'arrière-plan ne traite que les nouveautés et les disparitions : un jeu connu dont l'exécutable a disparu est marqué non installé (`is_installed=0`), sans suppression ni question, et redevient installé s'il réapparaît.
- Une notification déjà signalée n'est jamais re-signalée, même après effacement de l'historique et redémarrage (clés anti-doublon durables, table `notification_dedupe_keys`).
- Projets, notes et réglages sont restaurés au lancement depuis la base et sauvegardés immédiatement à chaque modification, en upserts ciblés : aucun rechargement destructeur (pas de suppression globale + réinsertion).

## Environnement

- Windows 10/11 64 bits
- .NET 10 SDK
- Visual Studio récent ou Visual Studio Code avec l'extension C#
- WPF

## Démarrer en développement

Depuis la racine du dépôt :

```powershell
dotnet restore .\LumizLauncher\LumizLauncher.csproj
dotnet build .\LumizLauncher\LumizLauncher.csproj
dotnet run --project .\LumizLauncher\LumizLauncher.csproj
```

## Modules disponibles

### Gaming Hub
- Bibliothèque locale de jeux.
- Découverte des applications installées à partir du registre Windows.
- Reconnaissance des jeux via IGDB (authentification Twitch), jaquettes via SteamGridDB.
- Détection locale : registre Windows et chemins Steam/Epic/GOG.
- Ajout automatique des correspondances à très haute confiance, confirmation pour les cas incertains.
- Métadonnées et jaquettes mises en cache dans la base SQLite et en local.
- Clés API dans les user secrets uniquement : `Igdb:ClientId`, `Igdb:ClientSecret`, `SteamGridDb:ApiKey`.

### Arrière-plan (v0.4.0, incrémental depuis v0.5.0)
- Après le premier enregistrement des jeux, l'app reste dans la zone de notification et démarre avec Windows (clé Run HKCU, argument `--background`, réglable dans Paramètres → Général).
- Vérification des nouveaux jeux à l'intervalle choisi dans les Paramètres (15/30/60/120 min, 30 par défaut) et au retour de veille, sans polling agressif, uniquement en incrémental (nouveautés + disparitions, aucune réindexation des jeux connus).
- Jeu certain : ajouté automatiquement. Doute : notification Windows + notification persistée dans l'app, sans ajout, répondable dans « À vérifier » et jamais re-signalée.
- Aucune surveillance avant le premier scan réussi.

### Project Manager
- Création et suppression de projets.
- Étapes personnalisées, cochables et réordonnables.
- Progression automatique.
- Notes et informations importantes.
- État automatique : en cours par défaut, terminé quand toutes les étapes sont cochées ; pause/reprendre par bouton ⏸/▶, persistée.
- Sauvegarde locale avec récupération depuis une copie de secours.

### Notes
- Notes multiples, titre renommable dans l'éditeur et persisté en base.
- Sauvegarde automatique après une courte pause de saisie.
- Historique local et copie de secours.

### File Manager
- Accès rapide au Bureau, Documents, Téléchargements, Images, Musique, Vidéos, profil utilisateur et dossiers système.
- Ouverture dans l'Explorateur Windows et copie du chemin.

### Hardware Monitor
- Détection du processeur et de la carte graphique.
- Utilisation de la mémoire vive.
- Occupation et espace libre du disque système.
- Actualisation périodique. Les températures matérielles ne sont pas encore exposées par cette première version.

### Network Monitor
- Détection des interfaces réseau.
- État, type, vitesse de liaison et adresse IPv4.
- Débits entrants et sortants actualisés chaque seconde.

### Backup Manager
- Création d'archives ZIP des données locales des modules.
- Vérification de l'archive après création.
- Export vers l'emplacement choisi.
- La restauration guidée n'est pas encore implémentée.

### Toolbox
- Accès direct aux outils Windows : Gestionnaire des tâches, Gestionnaire de périphériques, Services, Observateur d'événements, Gestion des disques, Informations système, diagnostic DirectX, Moniteur de ressources, Panneau de configuration, Paramètres, Invite de commandes et PowerShell.

### System Cleaner
- Analyse du dossier temporaire de l'utilisateur.
- Nettoyage limité aux fichiers directement présents dans ce dossier et âgés d'au moins 7 jours.
- Aucun parcours des sous-dossiers.
- Confirmation avant suppression ; les fichiers verrouillés ou inaccessibles sont ignorés.

### Espace de travail
- Navigation latérale.
- Centre de notifications.
- Actions rapides Windows.
- Réduction dans la zone de notification.
- Paramètres réels persistés en base : démarrage avec Windows, surveillance, intervalle de vérification, notifications Windows.

## Données locales

Les données utilisateur sont stockées dans :

`%LOCALAPPDATA%\Laboratoire Lumiz\Lumiz Launcher\`

- Base unique : `lumiz.db` (jeux, projets, notes, réglages, notifications, cache IGDB/SteamGridDB ; l'ancienne table `tracker_entries` est conservée sans usage depuis la suppression du Game Tracker en v0.7.0)
- Jaquettes téléchargées : `GamingHub\Covers\`
- Les anciens JSON sont conservés en `.bak` après migration, jamais supprimés.

Les sauvegardes exportées sont des archives ZIP. Les clés API doivent rester dans les .NET User Secrets et ne doivent jamais être ajoutées au dépôt.

## Structure

```text
LumizLauncher/
├── Core/                 # Contrats et services communs
├── Infrastructure/       # Intégrations Windows
├── Modules/
│   ├── BackupManager/
│   ├── FileManager/
│   ├── GamingHub/
│   ├── HardwareMonitor/
│   ├── NetworkMonitor/
│   ├── Notes/
│   ├── ProjectManager/
│   ├── SystemCleaner/
│   └── Toolbox/
├── UI/
└── Assets/
```

## Principes de développement

- Fonctionnement local en priorité.
- Modules séparés et extensibles.
- Les données utilisateur ne doivent pas être supprimées lors d'une mise à jour.
- Les actions destructrices demandent une confirmation.
- Les secrets ne sont jamais versionnés.
- Les fichiers générés (`bin/`, `obj/`) restent hors du dépôt.

## Validation

Une compilation Windows avec le SDK .NET 10 est automatisée via GitHub Actions pour la branche de développement.
