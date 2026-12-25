# Serveur de distribution isolé — plan exact (non exécuté)

Idée transmise le 2026-12-24 : héberger les téléchargements publics
sur le serveur domestique, mais **isolés** du reste de la machine :
public = téléchargements seulement, aucun SSH, aucun mot de passe,
aucune commande, répertoire de fichiers autorisés en lecture seule,
service HTTP dédié, exposition HTTPS publique par Tailscale Funnel,
utilisateur système dédié sans shell ni sudo, fichiers publiables
seulement dans `/srv/lumiz-download/`, restrictions systemd,
jamais le dashboard, les configurations privées, les fichiers
personnels ni les secrets.

## État actuel (2026-12-24)

- **Rien de ce plan n'est exécuté.** Aucun utilisateur créé, aucun
  `/srv` créé, aucun service système installé, Funnel non activé,
  rien exposé publiquement.
- Seul existe, depuis le chantier précédent, un endpoint **privé**
  de test : service utilisateur sur `127.0.0.1:8765`, dossier
  `~/launcher-public-server/`, payload vide. Il n'est joignable que
  depuis la machine elle-même.
- Selon la charte, chaque étape ci-dessous qui crée un utilisateur,
  écrit hors du dossier personnel, installe un service ou modifie
  le réseau/la sécurité demande une **autorisation explicite
  séparée de Liam** (liste précise en fin de document). Le mot de
  passe sudo sera probablement à taper par Liam dans un terminal
  local : l'accès SSH actuel ne donne pas de sudo général.

## Architecture cible

```
Internet
   │  HTTPS 443 (téléchargements)        HTTPS 8443 (rapports)
   ▼                                        ▼
Tailscale Funnel (relais, certificat public, aucun port routeur)
   │  http://127.0.0.1:8765               http://127.0.0.1:8766
   ▼                                        ▼
lumiz-download.service                  lumiz-bugreport.service
utilisateur lumiz-download              utilisateur lumiz-bugreport
(nologin, sans sudo)                    (nologin, sans sudo)
mode download : GET statique seul       mode bugreport : POST seul
/srv/lumiz-download/public (RO)         /var/lib/lumiz-bugreport/data (RW borné)
```

Séparation stricte :

| | Téléchargements | Rapports de bug |
|---|---|---|
| Utilisateur | `lumiz-download` | `lumiz-bugreport` |
| Shell / mot de passe / SSH / sudo | aucun | aucun |
| Écriture | **aucune** (lecture seule) | seul son dossier d'état |
| Contenu | fichiers publiables listés | rapports JSON Lines |
| Routes | `GET/HEAD /launcher/<fichier autorisé>` | `POST /launcher/bug-reports` |
| Rate-limit | limites systemd (CPU/RAM) | applicatif par source + global, 429 + `Retry-After` |

Le même code serveur (`server/launcher_server.py`) sert les deux
modes (`LAUNCHER_MODE=download|bugreport`) : en mode download tout
POST est refusé, en mode bugreport aucun fichier statique n'est
servi. Tests : `server/test_server.py` (séparation des modes,
contrat v1, déduplication, rate-limit, traversée de chemin).

Fichiers préparés dans `server/funnel/` :

- `lumiz-download.service`, `lumiz-bugreport.service` — unités
  systemd durcies : `ProtectSystem=strict`, `ProtectHome=true`,
  `InaccessiblePaths=/home /root /etc/ssh`, `NoNewPrivileges`,
  aucune capacité, filtre d'appels système, réseau limité à la
  boucle locale (`IPAddressDeny=any` + `Allow=localhost`, bind
  restreint au seul port), limites CPU/RAM/tâches.
- `sysusers-lumiz-download.conf` — les deux utilisateurs système,
  shell `/usr/sbin/nologin`, homes hors dossiers personnels.
- `tmpfiles-lumiz-download.conf` — arborescence `/srv/...` (750,
  root:lumiz-download) et dossier d'état rapports (700).
- `funnel-commands.sh` — activation/désactivation Funnel 443/8443
  et statut (à ne lancer qu'après autorisation).
- `tailscale-acl-funnel.json` — extrait de politique à fusionner
  manuellement dans la console : attribut `funnel` pour le seul
  tag `tag:launcher-funnel`, attribué uniquement à la machine.
- `publish-files.sh` — publication administrateur en liste blanche
  (manifeste, signature, payload, installateur, désinstallateur),
  SHA-256 vérifié contre le manifeste, sauvegarde préalable
  vérifiée de l'ancien contenu, anciennes sauvegardes conservées.
- `installer.config.example.json` — URL Funnel placeholder pour
  l'installateur, sans nom privé réel.

Alternative conteneur (podman/docker rootless, volume lecture
seule, `--read-only`, `--cap-drop=ALL`, réseau loopback) : possible,
mais systemd + utilisateurs dédiés donne la même isolation sans
ajouter de moteur de conteneur à maintenir sur cette machine.
Recommandation : systemd.

## Étapes exactes, dans l'ordre, chacune sous autorisation

0. **Sauvegardes avant modification** : état actuel consigné
   (utilisateurs absents, `/srv/lumiz-download` absent, Funnel
   inactif, services existants) ; toute étape qui remplace un
   fichier commence par une sauvegarde vérifiée, jamais supprimée.
1. **Console Tailscale (Liam lui-même)** : MagicDNS activé,
   certificats HTTPS activés, tag `tag:launcher-funnel` créé et
   attribué à la seule machine serveur, politique fusionnée avec
   l'extrait préparé. Décision préalable : le nom public Funnel
   contient le nom de la machine et du tailnet, publiés aussi dans
   les journaux de transparence des certificats. Si ce nom est
   trop personnel, renommer le nœud en nom neutre **avant**
   activation (impact : nom MagicDNS privé change aussi).
2. **Utilisateurs système** : installer le fichier sysusers.d,
   `systemd-sysusers`, vérifier `id`, shell nologin, mot de passe
   verrouillé, absence des groupes sudo/admin.
3. **Arborescence** : installer le fichier tmpfiles.d,
   `systemd-tmpfiles --create`, vérifier propriétaires et modes.
4. **Code et unités** : copier `launcher_server.py` dans
   `/srv/lumiz-download/` (root, lecture seule pour les services),
   installer les deux unités dans `/etc/systemd/system/`,
   `daemon-reload`, `systemd-analyze verify` et
   `systemd-analyze security` sur les deux unités.
5. **Démarrage local seulement** : `enable --now` des deux
   services, tests boucle locale complets (voir ci-dessous),
   dashboard et autres services vérifiés inchangés. À ce stade,
   toujours **rien de public**.
6. **Publication d'un contenu de test** via `publish-files.sh`
   (manifeste de test signé ou non, petit payload), re-tests
   locaux, puis contenu réel seulement après validation.
7. **Activation Funnel** (le geste d'exposition publique) :
   `funnel-commands.sh enable-download`, puis test depuis un
   réseau extérieur (téléphone en données mobiles, Wi-Fi coupé) :
   manifeste, payload, hash vérifié par l'installateur.
   Puis `enable-bugreport` et test d'envoi d'un rapport de test,
   suppression du rapport de test ensuite.
8. **Configuration installateur** : URL Funnel réelle mise dans
   `installer.config.json` de la distribution (jamais dans le
   dépôt), clé publique de signature du manifeste ajoutée,
   installation complète testée sur Windows.
9. **Retrait de l'ancien endpoint de test** (service utilisateur
   `launcher-public-server`, dossier personnel) seulement après
   validation du nouveau, sous autorisation séparée, sauvegarde
   préalable.

## Tests prévus avant et après exposition

- Local : santé des deux services, manifeste/payload servis,
  Range, ETag, traversée de chemin 404, POST refusé en mode
  download, statique refusé en mode bugreport, rapport conforme
  accepté, doublon dédupliqué, schéma invalide 400, corps trop
  gros 413, rate-limit 429 avec `Retry-After`.
- Isolation : depuis le contexte des services, `/home`
  inaccessible ; l'utilisateur de téléchargement ne peut écrire
  nulle part dans `/srv` ; aucun shell (`nologin`), pas de sudo,
  pas de SSH possible avec ces comptes.
- Réseau : écoute `127.0.0.1` uniquement avant Funnel ; aucun port
  ouvert sur le réseau local ; routeur inchangé.
- Non-régression : dashboard, caméra, alertes, SSH et Tailscale
  privé vérifiés actifs après chaque étape ; aucun fichier
  interdit lu ni copié à aucun moment.
- Public : accès extérieur HTTPS, certificat valide, installation
  complète via l'installateur avec vérification SHA-256, rapport
  de bug de bout en bout, puis rollback testé (Funnel coupé =
  accès extérieur refusé).

## Risques, en clair

- **Nom public** : Funnel publie le nom de la machine et du
  tailnet (URL + certificat + transparence). Irréversible pour les
  journaux de certificats. Renommage neutre à décider avant.
- **Disponibilité** : connexion et électricité du domicile, relais
  Funnel ; un payload de plusieurs dizaines de Mo téléchargé par
  beaucoup de monde saturera l'upload domestique. GitHub Releases
  reste supérieur pour le payload ; Funnel convient à un début
  modeste ou au manifeste + rapports.
- **Abus** : téléchargements répétés (bande passante), spam de
  rapports (rate-limit + plafond global + quotas systemd, dossier
  d'état à surveiller et purger), tentatives d'exploitation du
  service HTTP (contenues par utilisateur dédié, lecture seule,
  `/home` inaccessible, aucun privilège).
- **Surface** : la machine qui héberge dashboard/caméra devient
  joignable publiquement sur deux routes précises. L'isolation
  borne les dégâts d'une compromission du service, mais le noyau
  et Tailscale restent des surfaces partagées.
- **Données** : les rapports de bug ne contiennent que le message
  saisi (contrat v1) ; adresse source hashée, jamais journalisée
  en clair ; prévoir durée de conservation et purge.
- **Confiance** : HTTPS Funnel + SHA-256 du payload + signature du
  manifeste (clé privée hors machine) : même un contenu remplacé
  dans `/srv` serait refusé par l'installateur sans la clé.

## Rollback

1. Couper l'exposition : `funnel-commands.sh disable`
   (effet immédiat, services locaux inchangés).
2. Arrêter et désactiver les deux services système.
3. Retirer les unités, les fichiers sysusers.d/tmpfiles.d
   (sauvegardes préalables conservées).
4. Supprimer les utilisateurs dédiés et l'arborescence `/srv` /
   dossier d'état, seulement sur autorisation explicite de
   suppression, après sauvegarde vérifiée du contenu publié et
   des rapports reçus.
5. Retirer l'attribut funnel / le tag dans la console Tailscale.
Chaque étape est indépendante : couper Funnel suffit à redevenir
privé en quelques secondes.

## Autorisation précise demandée à Liam

Rien n'est exécuté avant son accord explicite, point par point :

- [ ] **A.** Créer les utilisateurs système `lumiz-download` et
      `lumiz-bugreport` (nologin, sans mot de passe, sans sudo).
- [ ] **B.** Créer `/srv/lumiz-download/` et
      `/var/lib/lumiz-bugreport/` avec les modes préparés.
- [ ] **C.** Installer et activer les deux services système
      durcis, écoute boucle locale uniquement (rien de public).
- [ ] **D.** Console Tailscale par Liam : MagicDNS, certificats
      HTTPS, tag + attribut funnel pour la seule machine ;
      décision sur le nom public (renommage neutre ou non).
- [ ] **E.** Activer Tailscale Funnel HTTPS public 443
      (téléchargements) puis 8443 (rapports de bug).
- [ ] **F.** Publier les fichiers réels (manifeste signé, payload,
      installateur, désinstallateur) dans `/srv/.../public`.
- [ ] **G.** Après validation, retirer l'ancien endpoint de test
      en dossier personnel.
- [ ] **H.** Saisie du mot de passe sudo par Liam en terminal
      local aux étapes qui l'exigent.

Un accord partiel est possible : A+B+C donnent un serveur isolé
purement local, testable sans aucune exposition ; E est le seul
geste qui rend quoi que ce soit public.
