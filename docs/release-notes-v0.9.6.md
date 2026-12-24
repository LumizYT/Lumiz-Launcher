# Launcher v0.9.6

## Correctif rapports de bug

- L'endpoint public réel de rapports est intégré par défaut :
  `https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports`.
- Correction de la régression v0.9.5 : le payload contenait encore
  l'ancien placeholder `example.invalid`, donc « Signalez un bug »
  gardait le rapport en file locale sans tenter l'envoi, même avec
  le serveur Funnel en ligne.
- Envoi immédiat depuis le formulaire ; les rapports déjà en file
  locale sont réessayés automatiquement au prochain démarrage.
- Message honnête : « Pas de connexion » seulement en cas d'échec
  réseau ; une réponse d'erreur du serveur est annoncée comme telle.
- Le packaging refuse désormais tout payload public sans endpoint
  réel ou contenant encore le placeholder.

## Correctif désinstallateur

- Instance unique : un second lancement pendant une désinstallation
  sort immédiatement, sans créer de processus supplémentaire.
- Les dialogues de succès/échec sont visibles dans la barre des
  tâches, au premier plan, et se ferment automatiquement (5 s en cas
  de succès, 20 s en cas d'échec) : plus de processus Uninstaller
  restant ouvert en arrière-plan.
- Attentes bornées partout : relais vers la copie temporaire,
  arrêt propre de l'application, attente du mode silencieux.
- La copie temporaire programme son auto-suppression en cas de
  succès, d'échec ou d'annulation, sans bloquer la fermeture.

## Téléchargement

Télécharge uniquement **`Install Launcher.exe`**, puis lance-le.
`launcher-payload-0.9.6.zip` et `manifest.json` sont des assets
techniques téléchargés et vérifiés automatiquement par
l'installateur ; ne les télécharge pas à la main.
