# MemeClip

Appli Windows native pour garder les meilleurs moments d'une vidéo YouTube, X/Twitter, Instagram, TikTok ou d'une rediffusion Twitch publique, et en faire un clip.

- Un ou plusieurs passages, assemblés dans un seul MP4
- Original, 16:9, 9:16, 1:1 ou 4:5, recadré ou étiré
- Légende en haut et/ou en bas, sur bande noire ou blanche, au texte ajusté tout seul
- Export MP4 ou GIF (gifski ou ffmpeg), avec rendu en direct et comparaison des deux
- Sans passage choisi, toute la vidéo est exportée
- Qualité au choix, son de 0 à 300 %
- Vidéos de plusieurs heures (YouTube et Twitch) lues en streaming : seuls les passages gardés sont téléchargés en bonne qualité

Il est interdit d'utiliser le contenu de quelqu'un d'autre sans son accord.

## Installer

Dézipper `MemeClip-win-x64.zip` et lancer `MemeClip.exe`. Au premier lancement, l'appli propose de télécharger yt-dlp, ffmpeg et deno (environ 275 Mo) s'ils manquent.

Les stories Instagram demandent un compte : choisir son navigateur ou un `cookies.txt` dans les réglages.

## Développer

.NET 10 et 7-Zip requis.

```powershell
.\tools\fetch-libmpv.ps1; .\tools\fetch-gifski.ps1           # une fois
dotnet run --project src/MemeClip.App
dotnet test tests/MemeClip.Core.Tests --filter "Category!=Network"
.\tools\publish.ps1                                           # produit le zip
```

`CONTRACT.md` décrit la frontière entre le moteur (`MemeClip.Core`) et l'interface (`MemeClip.App`). `MemeClip.App --fake video.mp4` lance l'interface sans réseau.