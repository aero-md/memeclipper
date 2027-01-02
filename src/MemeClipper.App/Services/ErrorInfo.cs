using System.Text.RegularExpressions;
using MemeClipper.Core;

namespace MemeClipper.App.Services;

/// <summary>Une erreur prête à afficher.</summary>
/// <param name="OffersLogin">Le panneau de connexion peut aider.</param>
/// <param name="OffersUpdate">Un yt-dlp dépassé peut en être la cause.</param>
public sealed partial record ErrorInfo(
    string Message, string? Details, bool OffersLogin = false, bool OffersInstall = false, bool OffersUpdate = false)
{
    /// <summary>Les adresses de flux sont signées et contiennent l'IP : aucune adresse ne sort dans les détails.</summary>
    public string? Details { get; } = Details is null ? null : Addresses().Replace(Details, "(adresse masquée)");

    [GeneratedRegex(@"\b(?:https?|tls|tcp)://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();

    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);

    public static ErrorInfo From(Exception e)
    {
        if (e is not ClipException clip) return new(Sentence(ClipError.Internal), $"{e.GetType().Name} : {e.Message}", OffersUpdate: true);
        // La vidéo a été trouvée, mais son téléchargement refusé : la connexion n'y est pour rien.
        var refused = clip.Code is ClipError.Network && clip.Details?.Contains("HTTP Error 403", StringComparison.OrdinalIgnoreCase) == true;
        return new(refused ? "La plateforme a refusé le téléchargement. Mettre à jour yt-dlp règle souvent le problème." : Sentence(clip.Code),
            clip.Details, clip.Code is ClipError.LoginRequired or ClipError.CookiesUnreadable, clip.Code is ClipError.ToolsMissing,
            refused || clip.Code is ClipError.Unavailable or ClipError.NoVideo or ClipError.Internal);
    }

    /// <summary>Même échec avec un yt-dlp à jour : reproposer la mise à jour tournerait en rond.</summary>
    public ErrorInfo AfterUpdate() => !OffersUpdate ? this : this with
    {
        OffersUpdate = false,
        Message = "yt-dlp est à jour, mais ça ne passe toujours pas. La vidéo est peut-être supprimée ou privée.",
    };

    private static string Sentence(ClipError code) => code switch
    {
        ClipError.UnsupportedUrl => "Ce lien ne vient pas de YouTube, X / Twitter, Instagram, TikTok ou Twitch.",
        ClipError.NoVideo => "Il n'y a pas de vidéo derrière ce lien.",
        ClipError.LoginRequired => "Il faut être connecté pour voir cette vidéo.",
        ClipError.CookiesUnreadable => "Impossible de lire la connexion de ton navigateur. Ferme-le et réessaie, ou choisis Firefox.",
        ClipError.Unavailable => "Cette vidéo n'est pas disponible : supprimée ou privée. Si elle marche dans ton navigateur, mets à jour yt-dlp.",
        ClipError.Blocked => "Cette vidéo est bloquée dans ton pays. Essaie avec un VPN.",
        ClipError.LiveNotSupported => "C'est un direct. Reviens quand la rediffusion sera en ligne.",
        ClipError.RateLimited => "La plateforme trouve qu'il y a trop de demandes. Réessaie dans quelques minutes.",
        ClipError.Network => "La connexion a échoué. Vérifie ton accès à Internet, puis réessaie.",
        ClipError.ToolsMissing => "Il manque des outils pour lire les vidéos.",
        ClipError.DiskFull => "Il n'y a plus assez de place sur le disque.",
        ClipError.OutputNotWritable => "Impossible d'écrire ce fichier. Choisis un autre dossier, ou ferme l'appli qui l'utilise.",
        _ => "Quelque chose s'est mal passé. Mettre à jour yt-dlp règle souvent le problème.",
    };
}
