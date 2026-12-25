# Distribution publique de Launcher — options et blocage actuel

## Le blocage, en une phrase

Le serveur domestique est **privé** (accessible uniquement via le
réseau privé Tailscale, aucun port public ouvert) : il ne peut pas
servir de distribution publique. Un installateur téléchargé par le
public ne pourra jamais joindre le manifeste ni le payload hébergés
uniquement là-bas. L'endpoint installé sur le serveur domestique
(`server/`) sert donc aux tests privés et, plus tard, à recevoir les
rapports de bug si une exposition publique est décidée — pas à la
distribution publique telle quelle.

L'installateur est prévu pour ça : l'URL du manifeste est
**configurable** (voir `installer/README.md`), donc le choix
d'hébergement public se fera sans changer son principe.

## Options d'hébergement public

### 1. GitHub Releases (recommandé pour démarrer)

- Un dépôt public (ou le dépôt actuel rendu public, décision à
  prendre) publie une release par version avec, en assets :
  `Install Launcher.exe` (seul fichier mis en avant pour
  l'utilisateur), puis les assets techniques téléchargés
  automatiquement par l'installateur : `manifest.json`,
  `manifest.json.sig` (si signature activée) et
  `launcher-payload-<version>.zip`. Aucun asset désinstallateur
  séparé : `Uninstaller.exe` est inclus dans le payload et installé
  dans le dossier de l'application.
- URL stable du manifeste, toujours la dernière release :
  `https://github.com/<compte>/<depot>/releases/latest/download/manifest.json`
  C'est cette URL qu'on embarque dans l'installateur.
- Le `payloadUrl` du manifeste pointe vers l'asset versionné de la
  release (`.../releases/download/v<version>/launcher-payload-<version>.zip`).
- Avantages : gratuit, HTTPS, CDN, pas de serveur à exposer, le
  serveur domestique reste privé.
- Limites : taille d'asset limitée (2 Go, largement suffisant),
  pas d'endpoint dynamique (les rapports de bug iront ailleurs :
  issues GitHub, ou endpoint séparé).

### 2. Stockage objet + CDN (Cloudflare R2, S3, etc.)

- Bucket public en lecture, domaine personnalisé HTTPS.
- URLs stables du type `https://dl.example.org/launcher/manifest.json`.
- Avantages : contrôle total des URL, statistiques, coût faible.
- Limites : compte à créer, facturation possible au-delà du gratuit,
  configuration DNS/HTTPS à faire une fois.

### 3. Hébergement web classique (Pages, hébergeur mutualisé, VPS)

- Fichiers statiques servis en HTTPS depuis un domaine.
- Avantages : simple, domaine propre.
- Limites : transfert et disponibilité selon l'offre.

### 4. Serveur domestique isolé + Tailscale Funnel — plan prêt, non exécuté

- Idée du 2026-12-24 : téléchargements publics seulement, service
  HTTP dédié en lecture seule, utilisateur système sans shell ni
  sudo, fichiers publiables uniquement dans `/srv/lumiz-download/`,
  exposition HTTPS par Tailscale Funnel (aucun port routeur),
  rapports de bug sur un service et un utilisateur séparés.
- Plan exact, configurations systemd/Funnel préparées, tests,
  risques, rollback et autorisation point par point :
  `docs/SERVEUR-DISTRIBUTION-ISOLE.md` et `server/funnel/`.
- **Rien n'est exposé ni créé** : utilisateurs, `/srv`, services
  système et Funnel demandent chacun une autorisation explicite
  séparée. Le nom public Funnel (machine + tailnet, certificat)
  est le point de décision principal avant activation.

## Confiance et signatures

Trois couches, de la plus simple à la plus forte :

1. **HTTPS + SHA-256** (déjà en place) : l'installateur refuse tout
   payload dont le hash ne correspond pas au manifeste, et refuse
   tout manifeste/payload en HTTP public.
2. **Signature du manifeste** (déjà en place, à activer) : paire de
   clés ECDSA P-256 générée hors dépôt
   (`installer/packaging/package_payload.py --generate-signing-key`),
   clé privée gardée hors ligne, clé publique embarquée dans la
   configuration de l'installateur. Un manifeste modifié ou non
   signé est alors refusé même si l'hébergement est compromis.
3. **Signature de code Windows** (à décider) : sans elle, Windows
   SmartScreen affichera « éditeur inconnu » au premier lancement de
   l'installateur. Un certificat de signature de code (payant, ou
   programme open source type SignPath pour les projets publics)
   supprime progressivement cet avertissement. À prévoir avant une
   vraie diffusion publique.

## Rapports de bug

- L'endpoint `POST /launcher/bug-reports` (rate-limité, corps borné,
  stockage local) est prêt côté serveur.
- Pour le public, il lui faut un hébergement public (option 2/3, ou
  une petite fonction serverless) : un endpoint dynamique ne peut
  pas vivre dans GitHub Releases.
- Alternative simple au début : lien « Signaler un bug » vers les
  issues GitHub du dépôt public, zéro serveur à exposer.
- Données personnelles : ne collecter que le nécessaire, le dire
  dans l'interface, et prévoir la suppression des rapports anciens.

## Checklist de première publication publique

1. Choisir l'hébergement (option 1 recommandée) et le nom public
   définitif.
2. Générer la paire de clés de signature hors dépôt, sauvegarder la
   clé privée en lieu sûr.
3. Packager le payload public (`package_payload.py`) avec signature.
4. Configurer l'installateur avec l'URL publique du manifeste et la
   clé publique, le publier, noter sa taille et son SHA-256.
5. Tester l'installation complète sur une machine Windows propre
   (téléchargement, hash, raccourcis, désinstallation).
6. Décider de la signature de code Windows et du canal de rapports
   de bug.
7. Publier, puis vérifier depuis un réseau extérieur que le
   manifeste et le payload répondent en HTTPS.
