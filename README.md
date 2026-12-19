# Lumiz Launcher

**L'espace de travail du Laboratoire Lumiz.**

Lumiz Launcher est une application Windows de bureau développée en C# / WPF avec .NET 10. Elle rassemble les outils du Laboratoire Lumiz dans une interface modulaire, avec une priorité : **le confort avant tout**.

La version complète est développée sur la branche `lumiz/final-version`. La branche `main` reste inchangée pendant cette phase de construction.

## Données (v0.4.0)

Toutes les données vivent dans une base SQLite unique : `%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher\lumiz.db` (jeux, décisions, projets et étapes, notes, suivi des jeux, réglages, notifications). Au premier lancement, les anciens fichiers JSON (`library.json`, `projects.json`, `notes.json`, `games.json`) sont migrés automatiquement, une seule fois, avec vérification des compteurs ; les JSON sont conservés en `.bak` et jamais supprimés.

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

### Arrière-plan (v0.4.0)
- Après le premier enregistrement des jeux, l'app reste dans la zone de notification et démarre avec Windows (clé Run HKCU, argument `--background`, réglable dans Paramètres → Général).
- Vérification des nouveaux jeux toutes les 30 minutes et au retour de veille, sans polling agressif.
- Jeu certain : ajouté automatiquement. Doute : notification Windows + notification persistée dans l'app, sans ajout.
- Aucune surveillance avant le premier scan réussi.

### Project Manager
- Création et suppression de projets.
- Étapes personnalisées, cochables et réordonnables.
- Progression automatique.
- Notes et informations importantes.
- États : en cours, terminé et en pause.
- Sauvegarde locale avec récupération depuis une copie de secours.

### Notes
- Notes multiples avec titre et contenu.
- Sauvegarde automatique après une courte pause de saisie.
- Historique local et copie de secours.

### File Manager
- Accès rapide au Bureau, Documents, Téléchargements, Images, Musique, Vidéos, profil utilisateur et dossiers système.
- Ouverture dans l'Explorateur Windows et copie du chemin.

### Game Tracker
- Suivi des jeux à découvrir, en cours et terminés.
- Notes par jeu.
- Sauvegarde locale.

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
- Paramètres avec informations sur l'application, les modules et les données locales.

## Données locales

Les données utilisateur sont stockées dans :

`%LOCALAPPDATA%\Laboratoire Lumiz\Lumiz Launcher\`

- Base unique : `lumiz.db` (jeux, projets, notes, tracker, réglages, notifications, cache IGDB/SteamGridDB)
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
│   ├── GameTracker/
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
