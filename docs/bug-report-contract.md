# Contrat endpoint — rapports de bug (saveur publique)

Version du contrat : **1** · App : Launcher (saveur publique) ≥ 0.9.0
Client : `LumizLauncher/Core/Services/BugReportService.cs`
Formulaire : Paramètres → « Signalez un bug » (saveur publique uniquement ;
le bouton et le code n'existent pas dans la saveur Liam).

Le serveur public est déployé via Tailscale Funnel 8443. Depuis
la v0.9.6, l'endpoint réel `https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports` est intégré par défaut : un build
public ordinaire envoie immédiatement, sans configuration locale.
En cas d'échec réseau ou serveur, le rapport reste en file locale
et est réessayé au prochain démarrage.

## Configuration de l'endpoint (client)

Par ordre de priorité :

1. Fichier `bug-report.json` dans le dossier de données public
   (`%LocalAppData%\Launcher\bug-report.json`) :
   ```json
   { "endpoint": "https://rapports.example.fr/launcher/bug-reports" }
   ```
2. Valeur embarquée au build :
   `dotnet build -p:LauncherFlavor=Public -p:LauncherBugReportEndpoint=https://rapports.example.fr/launcher/bug-reports`
3. Endpoint public réel intégré par défaut :
   `https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports`.
   Un ancien placeholder `.invalid` embarqué ou configuré est
   ignoré au profit de cet endpoint.

Règles client : **HTTPS obligatoire**, aucun identifiant dans l'URL,
aucune adresse IP privée/loopback/link-local, aucun hôte `.local`.
Seule exception : `http://localhost:…` pour le développement du
serveur. Aucune adresse privée ni aucun secret n'est codé en dur
dans le client ; seule l'URL publique Funnel ci-dessus est intégrée.

## Requête

```http
POST /launcher/bug-reports HTTP/1.1
Host: rapports.example.fr
Content-Type: application/json; charset=utf-8
Accept: application/json
Idempotency-Key: 3f6b2c1e-0000-4000-8000-000000000000
```

```json
{
  "schemaVersion": 1,
  "reportId": "3f6b2c1e-0000-4000-8000-000000000000",
  "appVersion": "0.9.0",
  "flavor": "public",
  "message": "Texte saisi par l'utilisateur, tel quel (trim, 4000 caractères max).",
  "submittedAtUtc": "2026-12-24T09:00:00Z"
}
```

| Champ | Type | Règle |
|---|---|---|
| `schemaVersion` | entier | `1` pour ce contrat. Le serveur rejette les versions inconnues (400). |
| `reportId` | UUID | Aléatoire par rapport, aussi envoyé en `Idempotency-Key`. Même `reportId` = même rapport (retry client) : le serveur déduplique. |
| `appVersion` | chaîne | Version de l'app, ex. `0.9.0`. |
| `flavor` | chaîne | Toujours `public` (la saveur Liam n'envoie rien). |
| `message` | chaîne | Texte utilisateur seulement, non vide, ≤ 4000 caractères. |
| `submittedAtUtc` | chaîne ISO 8601 UTC | Horodatage de création du rapport côté client. |

**Rien d'autre n'est envoyé** : pas de nom d'utilisateur, pas de nom
de machine, pas de chemin de fichier, pas de journal, pas de liste
de jeux, pas d'identifiant d'installation, pas de clé API. Le
serveur ne doit pas exiger de champ supplémentaire pour accepter un
rapport v1 ; tout champ inconnu doit être ignoré (compatibilité
ascendante).

## Réponses attendues

| Code | Sens côté client |
|---|---|
| `201 Created` (ou tout 2xx) | Rapport accepté : le client retire le rapport de sa file locale. Corps libre, ex. `{ "reportId": "…" }`. |
| `400 Bad Request` | Payload invalide. Le client conserve le rapport en file et réessaiera au démarrage suivant (un futur client corrigé pourra le renvoyer). Le serveur ne doit pas renvoyer 400 pour un payload conforme au tableau ci-dessus. |
| `413 Payload Too Large` | Message trop gros. Même comportement client que 400. |
| `429 Too Many Requests` | Rate-limit serveur. Le client conserve le rapport et réessaiera plus tard ; `Retry-After` est honoré au mieux (réessai au prochain démarrage / prochain envoi, jamais en boucle). |
| `5xx` / timeout / hors ligne | Le client conserve le rapport en file locale et réessaie au prochain démarrage avec connexion. |

## Rate-limit

- **Client** (déjà implémenté) : 1 envoi par minute et 5 envois par
  jour maximum, persistés localement ; les rapports en trop restent
  en file et partent ensuite, dans l'ordre.
- **Serveur** (à implémenter, autre chantier) : limiter par IP et
  globalement, répondre `429` avec `Retry-After`, borner la taille
  du corps (ex. 16 Kio), valider le schéma strictement, ne jamais
  journaliser le `message` dans des logs partagés sans nécessité.

## File locale client

`%LocalAppData%\Launcher\BugReports\<reportId>.json` (payload exact
ci-dessus, rien d'autre), plus `rate-limit.json` (horodatages des
envois réussis). Un fichier n'est supprimé qu'après une réponse 2xx.
La réinitialisation de l'app renomme tout le dossier de données en
sauvegarde datée : les rapports non envoyés y sont conservés avec le
reste, jamais envoyés depuis la sauvegarde.

## Vue admin (v0.9.1, saveur Liam seulement)

La saveur Liam ne signale pas : Paramètres → « Bugs signalés —
vue admin » lit les rapports en lecture seule. La saveur
publique ne contient ni le code admin ni aucun accès admin.

- Serveur : mode séparé `LAUNCHER_MODE=admin`, absent des modes
  publics `download`/`bugreport` (qui répondent 404 sur les
  chemins admin). À lancer en boucle locale ou interface
  Tailscale seulement, jamais exposé publiquement.
- `GET /launcher/admin/bug-reports?limit=100` avec
  `Authorization: Bearer <token>` : rapports récents d'abord
  (`reportId`, `appVersion`, `message`, horodatages, `status`),
  jamais le hash source ni aucune info perso.
- `PATCH /launcher/admin/bug-reports/<reportId>` avec
  `{"status":"read"|"resolved"}` : statut séparé, aucune
  suppression définitive possible.
- Token serveur : variable d'environnement
  `LAUNCHER_ADMIN_TOKEN` (32 caractères minimum), jamais dans
  le code/GitHub. Token client : user secrets `BugAdmin:Token`,
  endpoint user secrets `BugAdmin:Endpoint` ou fichier local
  `bug-admin.json` (endpoint seulement). Le client refuse tout
  endpoint admin hors boucle locale/Tailscale.
- Non configuré ou serveur injoignable : la vue admin affiche
  un état honnête « non connectée », aucun rapport inventé.
