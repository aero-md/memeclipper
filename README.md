# MemeClipper

**Colle un lien, garde le bon moment, fais-en un mème.**

<p align="center">
  <img src="docs/img/meme.gif" alt="GIF légendé. En haut : « Il me manque une vis. » Un vendeur sort un tiroir entier de sous le comptoir. En bas : « J'ai mieux. »" width="480">
</p>

Ce GIF sort tel quel de MemeClipper : un lien YouTube, quatre secondes choisies, deux légendes, export.

YouTube, X/Twitter, Instagram, TikTok et rediffusions Twitch publiques. Appli Windows native, sans navigateur caché dedans.

## Installation

1. Télécharge `MemeClipper-win-x64.zip` depuis la [dernière release](https://github.com/aero-md/memeclipper/releases/latest) et dézippe-le.
2. Lance `MemeClipper.exe`, en le laissant dans son dossier.
3. Au premier lancement, l'appli propose de télécharger yt-dlp, ffmpeg et deno s'ils manquent (environ 275 Mo).

Windows 10 ou 11, 64 bits.

<details>
<summary>« Cette vidéo n'est pas disponible », alors qu'elle marche ailleurs ?</summary>
<br>

Clique sur **Mettre à jour yt-dlp** sous l'erreur : l'appli le met à jour, puis réessaie. Elle le fait aussi toute seule au démarrage quand il a plus de 30 jours.

</details>

<details>
<summary>« Windows a protégé votre ordinateur » ?</summary>
<br>

L'exe n'est pas signé. Clique sur **Informations complémentaires**, puis **Exécuter quand même**.

</details>

<details>
<summary>Une story Instagram ou une vidéo qui demande un compte ?</summary>
<br>

Dans les réglages, choisis le navigateur où tu es déjà connecté, ou un fichier `cookies.txt`. Firefox est le plus fiable.

</details>

<details>
<summary>Une vidéo bloquée dans ton pays ?</summary>
<br>

Essaie avec un VPN qui couvre tout le PC, pas seulement le navigateur.

</details>

## Garde les bons moments

Un passage ou plusieurs, assemblés dans un seul fichier. **Lire le résultat** enchaîne les passages avant l'export. Aucun passage ? Toute la vidéo est exportée, après confirmation.

<p align="center">
  <img src="docs/img/editeur.png" alt="L'éditeur : la vidéo, les réglages à droite, et trois passages jaunes sur la frise" width="100%">
</p>

**Une rediff de plusieurs heures ?** Elle est lue en streaming. Seuls les passages gardés sont téléchargés en bonne qualité.

## Ralentis, accélère, fige

Chaque passage a sa vitesse, de 0,1× à 8×, sans changer la hauteur des voix. Et la touche **F** fige l'image affichée, de 0,1 à 5 secondes.

Pendant un freeze, deux choix pour le son :

- **Coupé** : silence, puis tout reprend ensemble.
- **Continu** : le son file sans attendre, et l'image reste en retard jusqu'à la fin du passage.

Ça marche aussi en GIF, sans le son.

## Au bon format

16:9, 9:16, 1:1 ou 4:5.

<table>
<tr>
<td align="center" width="33%"><img src="docs/img/format-recadre.png" alt="Cadre vertical 9:16 posé sur la vidéo, le reste assombri"><br><b>Recadré en 9:16</b><br>Déplace le cadre sur la vidéo.</td>
<td align="center" width="33%"><img src="docs/img/format-carre.png" alt="Cadre carré posé sur la vidéo, le reste assombri"><br><b>Recadré en 1:1</b><br>Pareil, en carré.</td>
<td align="center" width="33%"><img src="docs/img/format-etire.png" alt="Toute la vidéo écrasée dans un format vertical"><br><b>Étiré</b><br>Toute l'image, déformée. C'est moche, donc c'est drôle.</td>
</tr>
</table>

## Ajoute ta légende

Une bande noire ou blanche, en haut, en bas ou les deux. Règle sa hauteur : la taille du texte s'ajuste toute seule.

<p align="center">
  <img src="docs/img/legende.png" alt="Deux bandes blanches légendées autour de la vidéo, avec leurs réglages à droite" width="100%">
</p>

## MP4 ou GIF

**En MP4**, choisis la qualité, et le son de 0 à 300 %.

**En GIF**, règle la compression, les images par seconde et la largeur : le rendu et le poids se mettent à jour en direct. Tu hésites entre les deux encodeurs, gifski et ffmpeg ? Mets-les côte à côte.

<p align="center">
  <img src="docs/img/gif-comparaison.png" alt="Le même GIF rendu par gifski (1,0 Mo) et par ffmpeg (1,3 Mo), côte à côte" width="100%">
</p>

## Avant de publier

> [!IMPORTANT]
> Il est interdit d'utiliser le contenu de quelqu'un d'autre sans son accord. Tu es responsable de ce que tu télécharges et publies, et du respect des conditions de chaque plateforme.

## Sous le capot

C# / .NET 10, Avalonia et libmpv, avec yt-dlp, ffmpeg et gifski pour le gros du travail.

<details>
<summary>Compiler depuis les sources</summary>
<br>

.NET 10, PowerShell 7 et 7-Zip requis. Lance les deux scripts `fetch` avant le premier build.

```powershell
.\tools\fetch-libmpv.ps1; .\tools\fetch-gifski.ps1           # une fois
dotnet run --project src/MemeClipper.App
dotnet test tests/MemeClipper.Core.Tests --filter "Category!=Network"
.\tools\publish.ps1                                           # produit le zip
```

[`CONTRACT.md`](CONTRACT.md) décrit la frontière entre le moteur (`MemeClipper.Core`) et l'interface (`MemeClipper.App`). `MemeClipper.App --fake video.mp4` lance l'interface sans réseau.

</details>

Licence [GPL-3.0](LICENSE). Composants tiers : [`THIRD-PARTY.txt`](THIRD-PARTY.txt).

<sub>Extraits montrés en exemple, propriété de leurs auteurs et non couverts par la licence GPL : <a href="https://www.youtube.com/watch?v=JWvAXD3Aj1U">Les vendeurs Ikea</a>, Palmashow, et <a href="https://www.youtube.com/watch?v=uysbzFmZto4">The Aether II - Alpha Release</a>, The Aether Team.</sub>