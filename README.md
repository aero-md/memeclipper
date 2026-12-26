# MemeClipper

Appli Windows native pour garder les meilleurs moments d'une vidéo YouTube, X/Twitter, Instagram, TikTok ou d'une rediffusion Twitch publique, et en faire un clip.

![L'éditeur de MemeClipper](docs/editeur.png)

<sub>Image : *Big Buck Bunny*, © Blender Foundation, CC BY 3.0.</sub>

- Un ou plusieurs passages, assemblés dans un seul MP4
- Original, 16:9, 9:16, 1:1 ou 4:5, recadré ou étiré
- Légende en haut et/ou en bas, sur bande noire ou blanche, au texte ajusté tout seul
- Export MP4 ou GIF (gifski ou ffmpeg), avec rendu en direct et comparaison des deux
- Sans passage choisi, toute la vidéo est exportée
- Qualité au choix, son de 0 à 300 %
- Vidéos de plusieurs heures (YouTube et Twitch) lues en streaming : seuls les passages gardés sont téléchargés en bonne qualité

Il est interdit d'utiliser le contenu de quelqu'un d'autre sans son accord. Tu es responsable de ce que tu télécharges et publies, et du respect des conditions de chaque plateforme.

## Installer

Télécharger `MemeClipper-win-x64.zip` depuis la [dernière release](https://github.com/aero-md/memeclipper/releases/latest), le dézipper et lancer `MemeClipper.exe`. Au premier lancement, l'appli propose de télécharger yt-dlp, ffmpeg et deno (environ 275 Mo) s'ils manquent.

L'exe n'est pas signé : Windows peut afficher « Windows a protégé votre ordinateur ». Cliquer sur « Informations complémentaires », puis « Exécuter quand même ».

Windows 10 ou 11, 64 bits.

Les stories Instagram demandent un compte : choisir son navigateur ou un `cookies.txt` dans les réglages.

## Développer

.NET 10, PowerShell 7 et 7-Zip requis. Lancer les deux scripts `fetch` avant le premier build.

```powershell
.\tools\fetch-libmpv.ps1; .\tools\fetch-gifski.ps1           # une fois
dotnet run --project src/MemeClipper.App
dotnet test tests/MemeClipper.Core.Tests --filter "Category!=Network"
.\tools\publish.ps1                                           # produit le zip
```

`CONTRACT.md` décrit la frontière entre le moteur (`MemeClipper.Core`) et l'interface (`MemeClipper.App`). `MemeClipper.App --fake video.mp4` lance l'interface sans réseau.

## Licence

[GPL-3.0](LICENSE). Les composants tiers et leurs licences sont listés dans [THIRD-PARTY.txt](THIRD-PARTY.txt).
