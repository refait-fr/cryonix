# Nouveautés de Cryonix

Chaque version commence par `## numéro : titre`. Le titre et le texte servent au nom et à la description
de la version sur GitHub, et le titre s'affiche dans Cryonix quand la mise à jour est proposée.

## 2.8.4 : Chargement plus rapide et images ×2 plus propres

- Le décor charge plus vite quand tu roules vite : plus de lectures en même temps, et dans l'ordre demandé par le jeu.
- Générateur ×2 léger : l'ombre sous la voiture ne bave plus sur la route et les câbles restent entiers.
- Menus et carte jusqu'à 60 FPS quand Cryonix limite les FPS du jeu.
- Nouveau bouton Mesurer le moteur (Réglages > Moteur), avec VIrage 0.7.3. Il se télécharge seulement si tu l'utilises.
- GTX 16 seulement : couleurs proches de la console, voitures sans saleté exagérée et calculs de ray tracing inutiles retirés.
- Nouveau moteur : au premier lancement, une partie des shaders peut être refaite. L'ancien moteur est gardé pour revenir en arrière.

Merci à Vodka, AURA, larp-more-better, Coroq et VIrage, dont ces changements reprennent des idées ou du code (GPL-3.0).

## 2.8.0 : Choix de la sauvegarde et nouvelle interface

- Nouvelle page Sauvegardes : choisis la partie que le jeu utilise parmi celle de Vodka, les copies de Cryonix ou un dossier à toi.
- La sauvegarde de Vodka est trouvée toute seule. L'originale n'est jamais modifiée.
- Celle que tu remplaces n'est pas effacée : elle reste dans la liste pour revenir en arrière.
- Interface refaite, plus simple, dans l'esprit de celle de Vodka : menu en haut, fond uni, une seule barre pour jouer.
- Le moteur ne change pas : les shaders ne sont pas refaits.

## 2.7.1 : Moteur 0.9.0, routes nettes et profil RTX revu

- Nouveau moteur basé sur Vodka 0.9.0, à côté du 0.8.1. Retour possible dans Réglages > Moteur.
- Routes et sols plus nets de loin grâce au filtrage 16x. Il se coupe dans Réglages > Image.
- Les détails automatiques réagissent plus vite quand les FPS chutent d'un coup.
- Profil RTX : décor, foule et circulation complets en Équilibré, avec un détail automatique réglé pour rester vers 30 FPS avant le ×2.
- À l'essai, coupé d'abord : un générateur d'images ×2 plus léger, repris de larp-more-better. F4 en jeu pour comparer.
- Au premier lancement, une partie des shaders est refaite. C'est long, une seule fois.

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
