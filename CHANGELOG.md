# Nouveautés de Cryonix

Chaque version commence par `## numéro : titre`. Le titre et le texte servent au nom et à la description
de la version sur GitHub, et le titre s'affiche dans Cryonix quand la mise à jour est proposée.

## 2.6.2 : Publication automatique et lancement corrigé

- Le Cryonix du dossier principal ne remplace plus celui du dossier `app`. Avant, il pouvait annuler une mise à jour.
- Les versions de Cryonix sont maintenant compilées, testées et préparées par GitHub, puis publiées après validation.
- Le moteur ne change pas : les shaders ne sont pas refaits.

## 2.6.1 : Premier test des mises à jour automatiques

- Publication en un double-clic avec GitHub CLI.

## 2.6.0 : Mises à jour automatiques et profil RTX

- Cryonix cherche une nouvelle version au démarrage. Rien ne s'installe sans un clic, et chaque fichier est vérifié.
- Retour possible à la version d'avant dans Réglages > Moteur.
- Profil RTX : DLSS, vrai ray tracing, images ×2 par FSR sur RTX 20/30.
