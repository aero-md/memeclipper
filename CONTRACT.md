# MemeClipper : contrat entre moteur et interface

Appli de bureau Windows x64, native (aucun moteur web), partageable : clipper des moments de vidéos YouTube, X/Twitter, Instagram, TikTok et Twitch (rediffusions publiques) pour en faire des mèmes.

Le code fait foi : `src/MemeClipper.Core/Contracts/`. Tout changement de ce dossier touche les deux côtés.

## Zones

| Zone | Rôle |
|---|---|
| `src/MemeClipper.Core/` | moteur, API publique dans `Contracts/` |
| `src/MemeClipper.App/` | interface |
| `tests/` | tests du moteur |
| `tools/` | binaires natifs et publication |

`MemeClipper.Core` ne dépend ni d'Avalonia ni de libmpv. L'interface ne lance jamais yt-dlp ni ffmpeg elle-même.

## Points d'entrée

- `MemeClipper.Core.ClipEngine : IClipEngine`, constructeur `ClipEngine(IToolchain toolchain)`
- `MemeClipper.Core.Toolchain : IToolchain`, constructeur sans paramètre

`FakeClipEngine` et `FakeToolchain` (option `--fake`) remplacent le moteur pour travailler l'interface sans réseau. Le branchement se fait dans `Services/AppServices.cs`.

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
- Vitesse et freezes : portés par chaque passage. `At` est en temps de la source, `Hold` en temps du montage. `OutputDuration` est la durée exportée, `Duration` celle prise dans la source. Un freeze hors du passage est ignoré.
- `FreezeSound.Continue` : le son prend de l'avance sur l'image et déborde après la fin du passage. Le moteur télécharge ce supplément, et met du silence si la vidéo est finie. Le passage suivant repart synchronisé.
- Sans passage (`Segments` vide) : toute la vidéo. L'interface prévient avant de lancer.
- Bandes de légende : elles s'ajoutent à l'image, qui garde sa taille. L'interface dessine le texte une seule fois, pour l'aperçu comme pour le PNG donné au moteur. Aucun texte n'est rendu par ffmpeg.
- GIF : `gifski.exe` est livré à côté de l'appli (`native/`, hors dépôt), pas installé par `Toolchain`. gifski est l'encodeur par défaut, ffmpeg (palette) le second. gifski est un processus séparé (AGPL) : ne pas le lier en bibliothèque.
- Cache et outils : `%LOCALAPPDATA%\MemeClipper\` (`cache\`, `tools\`). Réglages de l'interface : `settings.json` au même endroit.
- yt-dlp : mis à jour en silence au démarrage s'il a plus de 30 jours, d'où qu'il vienne (la copie de l'appli passe avant le PATH). Les erreurs qu'un yt-dlp dépassé peut causer proposent la mise à jour, qui relance ensuite l'action. Si l'échec revient, elle n'est plus proposée.
- Cookies : jamais conservés, journalisés ni envoyés ailleurs qu'à yt-dlp. Un `cookies.txt` passe par une copie temporaire, supprimée à la fin, car yt-dlp réécrit le fichier qu'il reçoit.

## Style de code

C# 14, nullable activé, zéro avertissement. Commentaires en français, rares, sur le pourquoi. Le moins de paquets NuGet possible.