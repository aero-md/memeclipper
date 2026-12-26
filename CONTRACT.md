# MemeClip : contrat entre moteur et interface

Appli de bureau Windows x64, native (aucun moteur web), partageable : clipper des moments de vidéos YouTube, X/Twitter, Instagram, TikTok et Twitch (rediffusions publiques) pour en faire des mèmes.

Le code fait foi : `src/MemeClip.Core/Contracts/`. Seul le chef d'équipe modifie ce dossier et ce fichier.

## Zones

| Zone | Qui |
|---|---|
| `src/MemeClip.Core/` (hors `Contracts/`), `tests/` | moteur |
| `src/MemeClip.App/` | interface |
| racine, `Contracts/`, `tools/`, `native/` | chef |

`MemeClip.Core` ne dépend ni d'Avalonia ni de libmpv. L'interface ne lance jamais yt-dlp ni ffmpeg elle-même.

## Points d'entrée

- `MemeClip.Core.ClipEngine : IClipEngine`, constructeur `ClipEngine(IToolchain toolchain)`
- `MemeClip.Core.Toolchain : IToolchain`, constructeur sans paramètre

L'interface travaille sur ses propres `FakeClipEngine` / `FakeToolchain` (option `--fake`) tant que le moteur n'est pas livré. Le chef fait le branchement.

## Règles

- Méthodes appelables depuis le thread UI sans le bloquer. `IProgress` peut arriver de n'importe quel thread, 10 fois par seconde au plus.
- Annulation : `OperationCanceledException`, processus enfants tués, fichiers partiels supprimés.
- Autres échecs : `ClipException` et rien d'autre. Le moteur donne un code, l'interface écrit la phrase.
- Temps : toujours ceux de la vidéo source. L'aperçu a la même origine et la même durée que l'export.
- Longues vidéos (plus de 20 min) : l'aperçu est un flux distant (`PreviewMedia.Remote`), rien n'est téléchargé d'avance. C'est le moteur qui choisit. Si le flux est illisible, l'interface rappelle `PreparePreviewAsync` avec `allowRemote: false` ; s'il a expiré, elle rappelle normalement. Montage et position sont gardés.
- Cadre : toujours `FrameMath`, des deux côtés. Dimensions affichées.
- Dimensions de sortie : paires, sans suréchantillonnage. En Stretch, la hauteur de la source est gardée et la largeur suit le format ; le petit côté est ensuite plafonné par la qualité.
- Son : gain linéaire 0 à 3, 0 = pas de piste audio. `volume` de mpv suit une courbe cubique, il n'est donc pas égal au gain x 100 : l'aperçu doit sonner comme l'export.
- Export : MP4 H.264 yuv420p + AAC, faststart, ou GIF en boucle.
- Sans passage (`Segments` vide) : toute la vidéo. L'interface prévient avant de lancer.
- Bandes de légende : elles s'ajoutent à l'image, qui garde sa taille. L'interface dessine le texte une seule fois, pour l'aperçu comme pour le PNG donné au moteur. Aucun texte n'est rendu par ffmpeg.
- GIF : `gifski.exe` est livré à côté de l'appli (`native/`, hors dépôt), pas installé par `Toolchain`. gifski est l'encodeur par défaut, ffmpeg (palette) le second. gifski est un processus séparé (AGPL) : ne pas le lier en bibliothèque.
- Cache et outils : `%LOCALAPPDATA%\MemeClip\` (`cache\`, `tools\`). Réglages de l'interface : `settings.json` au même endroit.
- Cookies : jamais copiés, journalisés ni envoyés ailleurs qu'à yt-dlp.

## Style de code

C# 14, nullable activé, zéro avertissement. Commentaires en français, rares, sur le pourquoi. Pas de paquet NuGet ajouté sans accord du chef.