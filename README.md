# Cryonix

Lanceur Windows pour [Vodka](https://github.com/skuza-oss/vodka) : trois profils, détails automatiques,
éclairage adapté aux GeForce GTX 16 (repris d'AURA), profil RTX (DLSS, vrai ray tracing).

Aucun fichier du jeu n'est fourni ici. Il faut sa propre copie du jeu.

## Mises à jour
Cryonix lit `manifest.txt` et `manifest.sig` de la dernière version publiée ici. Le manifeste est signé
(RSA 3072, SHA-256) et contient l'empreinte de chaque fichier. Un fichier qui ne correspond pas est refusé.

## Contenu
- `src/` : le code de Cryonix (C#, .NET Framework 4.6.2), compilé avec `src/mk.sh` (Mono `mcs`).
- Le code source complet des moteurs (Vodka 0.8.1 et 0.7.5, modifiés en décembre 2026) est joint à la version
  qui les publie, dans les fichiers `code-source-moteur-*.zip`. Voir la version 2.6.0.

## Crédits
- Vodka, skuza et contributeurs : https://github.com/skuza-oss/vodka
- AURA 1.0.3 et 1.1.6, nogueiraaaabb : https://github.com/nogueiraaaabb/aura
- larp-more-better v0.8.1 (générateur d'images MVFG) : https://github.com/larp-more-better/larp-more-better
- Coroq 1.5.1 (ordre des lectures du jeu) : https://git.gtahub.st/InternalEXE/coroq
- VIrage 0.7.3, Enzo Fournet et ses contributeurs (mesure du moteur, téléchargée à part) : https://github.com/VIrage-bench/VIrage
- VIctory-GTX1060-ES, Lanza17 (mémoire du monde en conduisant) : https://github.com/Lanza17/VIctory-GTX1060-ES
- PengVIn, VIctory (Marvisak), larp, Larp-Fall (Fall3D2) : voir le README du code source du moteur.
- Polices : Sofia Sans (The Sofia Sans Project Authors), licence [SIL OFL 1.1](https://scripts.sil.org/OFL).

## Licence
GPL-3.0-or-later, voir `LICENSE`.
