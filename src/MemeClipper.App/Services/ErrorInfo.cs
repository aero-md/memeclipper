using System.Text.RegularExpressions;
using MemeClipper.Core;

namespace MemeClipper.App.Services;

/// <summary>Une erreur prête à afficher.</summary>
/// <param name="OffersLogin">Le panneau de connexion peut aider.</param>
public sealed partial record ErrorInfo(string Message, string? Details, bool OffersLogin = false, bool OffersInstall = false)
{
    /// <summary>Les adresses de flux sont signées et contiennent l'IP : aucune adresse ne sort dans les détails.</summary>
    public string? Details { get; } = Details is null ? null : Addresses().Replace(Details, "(adresse masquée)");

    [GeneratedRegex(@"\b(?:https?|tls|tcp)://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();

    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);

    public static ErrorInfo From(Exception e) => e is ClipException clip
        ? new(Sentence(clip.Code), clip.Details, clip.Code is ClipError.LoginRequired or ClipError.CookiesUnreadable,
            clip.Code is ClipError.ToolsMissing)
        : new(Sentence(ClipError.Internal), $"{e.GetType().Name} : {e.Message}");

    private static string Sentence(ClipError code) => code switch
    {
        ClipError.UnsupportedUrl => "Ce lien ne vient pas de YouTube, X / Twitter, Instagram, TikTok ou Twitch.",
        ClipError.NoVideo => "Il n'y a pas de vidéo derrière ce lien.",
        ClipError.LoginRequired => "Il faut être connecté pour voir cette vidéo.",
        ClipError.CookiesUnreadable => "Impossible de lire la connexion de ton navigateur. Ferme-le et réessaie, ou choisis Firefox.",
        ClipError.Unavailable => "Cette vidéo n'est pas disponible : supprimée, privée, ou bloquée dans ton pays.",
        ClipError.LiveNotSupported => "C'est un direct. Reviens quand la rediffusion sera en ligne.",
        ClipError.RateLimited => "La plateforme trouve qu'il y a trop de demandes. Réessaie dans quelques minutes.",
        ClipError.Network => "La connexion a échoué. Vérifie ton accès à Internet, puis réessaie.",
        ClipError.ToolsMissing => "Il manque des outils pour lire les vidéos.",
        ClipError.DiskFull => "Il n'y a plus assez de place sur le disque.",
        ClipError.OutputNotWritable => "Impossible d'écrire ce fichier. Choisis un autre dossier, ou ferme l'appli qui l'utilise.",
        _ => "Quelque chose s'est mal passé. Mettre à jour yt-dlp dans les réglages règle souvent le problème.",
    };
}
