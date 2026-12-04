# RageForge — architecture cible

RageForge devient un outil unique pour les trois jeux RAGE : **GTA V (PC, RPF7)**, **RDR2 (PC, RPF8)** et **GTA VI (Xbox Series, RPF9/TTPF)**. Ce document fixe la structure visée, le nouveau moteur de rendu D3D12 et l'ordre de migration. Il sert de référence à toute contribution.

## 1. Principes

- **Un cœur RAGE commun, des adaptateurs de jeu fins.** Tout ce que les trois jeux partagent (archives, ressources paginées, textures, drawables, matériaux, squelettes, clips, placements, PSO/meta) passe par des interfaces communes. Un jeu n'apporte que ce qui lui est propre : chiffrement et compression, versions de structures, formats spécifiques (TTPF/BCPack, états de carte, etc.).
- **Les données ne dépendent jamais du rendu.** Les lecteurs produisent des objets neutres (maillages, matériaux décrits, textures décodées ou blocs natifs). Le rendu, l'export et l'interface les consomment.
- **Un moteur de rendu moderne, modulaire.** D3D12 (Vortice), passes séparées en modules, compute, ray tracing optionnel. Plus de fichier de rendu monolithique.
- **Migration sans rupture.** Le viewport OpenGL ES actuel reste en service jusqu'à ce que le moteur D3D12 l'égale ; les deux implémentent la même interface de viewport.
- **Faits de format, pas de code tiers.** On réimplémente à partir de faits vérifiés (hashes, offsets, formules). Aucun asset ni donnée de jeu dans le dépôt ; les clés et dictionnaires sont lus depuis l'installation de l'utilisateur.

## 2. Projets

```
RageForge.Core            utilitaires partagés (hash, imagerie, audio, vidéo, maths)
RageForge.Rage            cœur RAGE commun : interfaces et modèles neutres
  Archives/               IArchive, IArchiveEntry, ArchiveIndex (recherche, noms)
  Resources/              IResource (pages sys/gfx, pointeurs), versions
  Textures/               ITextureSource, TextureInfo, décodage CPU, blocs natifs BCn
  Models/                 Mesh, Material (shader + paramètres + textures par rôle), Drawable, Skeleton
  Animation/              Clip, Track, Poser
  World/                  Placement, Archetype, LodLink, Light, Collision
  Meta/                   PSO, resource-meta, RBF : lecteurs génériques
  Names/                  dictionnaire de noms (joaat, Hash64)
RageForge.Gta5            adaptateur GTA V (RPF7, clés, formats .y*)
RageForge.Rdr2            adaptateur RDR2 (RPF8, clés, Oodle, RSC8)
RageForge.Gta6            adaptateur GTA VI (RPF9/TOC, TTPF/BCPack, peds, véhicules, monde)
RageForge.Export          GLB/OBJ/DDS/PNG/WAV/JSON communs aux trois jeux
RageForge.Render          contrat de rendu indépendant de l'API (scène, vues, passes, matériaux GPU)
RageForge.Render.D3D12    moteur D3D12 (Vortice) : device, swapchain, passes, shaders HLSL
RageForge.Render.Gles     viewport OpenGL ES actuel, conservé pendant la migration
RageForge.Gui             Avalonia : explorateur, peds, monde, garage, vues
RageForge.Cli             exe `rageforge`
tests/                    tests synthétiques (octets construits dans le test)
```

Règle de dépendance : `Core ← Rage ← {Gta5, Rdr2, Gta6} ← Export`, `Rage ← Render ← Render.D3D12 / Render.Gles`, `Gui` et `Cli` en haut. Un adaptateur de jeu ne référence jamais un autre adaptateur ni le rendu.

## 3. Cœur RAGE (RageForge.Rage)

- **Archives** : `IArchive` (entrées, lecture, sous-archives), implémenté par RPF7, RPF8 et RPF9. `ArchiveIndex` unifie l'index carving + TOC de GTA VI et les tables de noms RPF7/RPF8. Les noms viennent du dictionnaire (`Names/`) quand l'archive n'en a pas (RDR2, GTA VI).
- **Ressources** : `IResource` expose pages système et graphiques, résolution de pointeurs (RSC7 paginé, RSC8 contigu, RSC9) et version.
- **Matériaux** : un `Material` neutre = nom/hash d'effet, modèle d'ombrage classifié (opaque, cutout, verre, eau, peau, cheveux, peinture, terrain...), paramètres numériques par hash, textures par rôle (albédo, normale, spéculaire/MR, détail, masques). Chaque jeu remplit cette structure depuis ses tables de shaders.
- **Maillages** : sommets décodés en flux nommés (position, normale, tangente, UV0..n, couleurs, os, poids, régions), indépendamment de l'entrelacement du jeu.
- **Monde** : placements, archétypes, liens LOD, lumières, collisions et données annexes, en types communs.

## 4. Moteur D3D12 (RageForge.Render.D3D12)

- **Hébergement** : contrôle Avalonia `NativeControlHost` avec une swapchain DXGI sur HWND ; même contrat que le viewport GLES (`Meshes`, `Scene`, caméra, réglages).
- **Base** : device D3D12, file graphique + compute, allocateurs par image (triple buffering), heap de descripteurs bindless, upload ring, résidence et streaming des textures en blocs BCn natifs.
- **Pipeline** (passes modulaires) :
  1. pré-passe de profondeur ;
  2. G-buffer (albédo, normale, matériau, vitesse) avec MSAA ou visibilité ;
  3. ombres : cascades stables (gel et rafraîchissement décalé), PCSS ; DXR en option (ombres, AO, reflets) ;
  4. éclairage différé PBR + modèles retail (clearcoat, anisotropie, sheen, translucidité, iridescence, rétroréflexion, œil, peau avec détail et translucidité) ;
  5. cheveux : mèches ouvertes à l'écran, masque d'échantillons, accumulation temporelle, flou de résolution, éclairage par les tables du jeu ;
  6. ciel physique (LUT transmittance, multi-diffusion, sky-view), IBL (cubemap préfiltrée), brouillard de hauteur, eau animée réfractée ;
  7. post : TAA, exposition (histogramme compute), bloom par mips, ACES, sRGB.
- **Shaders** : HLSL compilés par DXC, un fichier par passe, constantes et layouts générés côté C#.
- **Outils** : vues de debug (albédo, normales, UV, trous de texture, fil de fer, overdraw), statistiques par passe, capture PIX.

## 5. Ordre de migration

1. Créer `RageForge.Rage` avec les interfaces ; brancher GTA V et GTA VI via des adaptateurs qui enveloppent le code existant (aucune régression, aucun déplacement massif au départ).
2. Créer `RageForge.Render` (contrat) et `RageForge.Render.D3D12` ; premier jalon : afficher un modèle et un ped GTA VI avec PBR, ombres, ciel, à parité avec la vue modèle actuelle ; puis la vue monde.
3. Ajouter `RageForge.Rdr2` directement sur `RageForge.Rage` : archives RPF8, puis textures, modèles et matériaux, puis le monde.
4. Basculer l'interface sur le moteur D3D12 quand la parité est atteinte ; retirer `RageForge.Render.Gles`.
5. Déplacer progressivement le code commun des adaptateurs vers `RageForge.Rage` et `RageForge.Export`.
