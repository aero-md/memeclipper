using System.Text.RegularExpressions;

namespace MemeClipper.Core;

/// <summary>Traduit la sortie des outils et les exceptions .NET vers les codes du contrat.</summary>
internal static partial class Failures
{
    private const int DiskFullHResult = unchecked((int)0x80070070);
    private const int HandleDiskFullHResult = unchecked((int)0x80070027);

    public const string MediaRefused = "unable to download video data: HTTP Error 403";

    // L'ordre compte : le premier motif trouvé l'emporte.
    private static readonly (ClipError Code, string[] Patterns)[] Rules =
    [
        (ClipError.DiskFull, ["No space left on device", "not enough space on the disk", "Errno 28", "WinError 112"]),
        (ClipError.CookiesUnreadable,
        [
            "Netscape format cookies", "cookies database", "cookie database", "Failed to decrypt", "unsupported browser",
            "cookies from browser", "unsupported keyring", "Failed to load cookies", "invalid Netscape", "local state",
        ]),
        (ClipError.LiveNotSupported,
        [
            "live event will begin", "Premieres in", "Premiere will begin", "is live", "live event has ended",
            "live stream recording is not available", "This live event",
        ]),
        (ClipError.RateLimited, ["HTTP Error 429", "Too Many Requests", "rate-limited", "Rate limit exceeded", "try again later"]),
        (ClipError.LoginRequired,
        [
            "Sign in to confirm", "need to log in", "login required", "requires authentication", "Private video",
            "members-only", "Join this channel", "not authorized to view", "protected tweet", "protected post", "empty media response",
            "subscriber-only", "Log in for access", "Log into an account", "account is private", "private account", "registered users", "only available for registered", "Use --cookies",
        ]),
        (ClipError.NoVideo,
        [
            "No video could be found", "There is no video in this post", "No video formats found", "no video in this",
            "Requested format is not available", "does not contain any video",
        ]),
        // L'extraction a réussi, donc la vidéo existe : c'est l'adresse du média qui a été refusée.
        (ClipError.Network, [MediaRefused]),
        // La plateforme refuse ce pays, ou un ayant droit a réclamé la vidéo.
        (ClipError.Blocked,
        [
            "your country", "your region", "your location", "geo restriction", "geo-restrict", "claimed content", "on copyright grounds",
        ]),
        (ClipError.Unavailable,
        [
            "IP address is blocked", "Video not available",
            "Video unavailable", "This video is unavailable", "has been removed", "is not available", "isn't available", "no longer available",
            "HTTP Error 404", "HTTP Error 410", "HTTP Error 403", "Suspended", "suspended", "No status found",
            "account has been terminated", "has been deleted", "does not exist", "DRM protected",
        ]),
        (ClipError.Network,
        [
            "getaddrinfo failed", "Failed to resolve", "timed out", "Connection reset", "Connection refused", "Connection aborted",
            "Remote end closed", "Temporary failure", "Unable to connect to proxy", "CERTIFICATE_VERIFY", "SSL:", "HTTP Error 5",
            "WinError 100", "IncompleteRead", "Network is unreachable", "Unable to download", "Failed to establish",
        ]),
        (ClipError.UnsupportedUrl, ["Unsupported URL", "is not a valid URL", "No suitable extractor"]),
    ];

    public static ClipException FromDownloader(string stderr, bool hasCookies)
    {
        var errors = string.Join('\n', stderr.Split('\n').Where(l => l.Contains("ERROR", StringComparison.Ordinal)));
        var text = errors.Length > 0 ? errors : stderr;
        var code = ClipError.Internal;
        foreach (var (candidate, patterns) in Rules)
        {
            if (!patterns.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase))) continue;
            code = candidate;
            break;
        }
        // Déjà connecté : redemander une connexion tournerait en rond.
        if (code == ClipError.LoginRequired && hasCookies && !text.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("need to log in", StringComparison.OrdinalIgnoreCase))
            code = ClipError.Unavailable;
        return new(code, Redact(stderr));
    }

    /// <summary>Adresse refusée ou fragment perdu : la vidéo existe, un nouvel essai passe presque toujours.</summary>
    public static bool IsWorthRetrying(ClipException e) => e.Code != ClipError.DiskFull && e.Details is { } details
        && (details.Contains(MediaRefused, StringComparison.OrdinalIgnoreCase) || FragmentPattern().IsMatch(details));

    public static ClipException FromEncoder(string stderr)
    {
        var full = Rules[0].Patterns.Any(p => stderr.Contains(p, StringComparison.OrdinalIgnoreCase));
        return new(full ? ClipError.DiskFull : ClipError.Internal, Redact(stderr));
    }

    public static bool IsDiskFull(Exception e) => e.HResult is DiskFullHResult or HandleDiskFullHResult;

    /// <summary>Toute sortie publique du moteur passe ici : ClipException ou OperationCanceledException, rien d'autre.</summary>
    public static async Task<T> GuardAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        try
        {
            // Hors du thread UI, y compris le lancement des processus et les accès disque.
            return await Task.Run(work, ct).ConfigureAwait(false);
        }
        catch (ClipException) { throw; }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e) when (IsDiskFull(e)) { throw new ClipException(ClipError.DiskFull, e.Message, e); }
        catch (Exception e) when (e is HttpRequestException or HttpIOException or TimeoutException or OperationCanceledException)
        {
            throw new ClipException(ClipError.Network, e.Message, e);
        }
        catch (System.ComponentModel.Win32Exception e) { throw new ClipException(ClipError.ToolsMissing, e.Message, e); }
        catch (Exception e) { throw new ClipException(ClipError.Internal, Redact(e.Message), e); }
    }

    /// <summary>Les adresses de médias sont signées et portent l'IP, dans la requête ou dans le chemin (HLS) : seul l'hôte reste.</summary>
    public static string Redact(string text) =>
        SecretPattern().Replace(IpPattern().Replace(UrlPattern().Replace(text, "$1/…"), "…"), "$1…");

    [GeneratedRegex(@"(https?://[^\s/?#'""]+)[/?#][^\s'""]*", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"ERROR:.*(?:part-Frag\d+|\bfragment \d+)", RegexOptions.IgnoreCase)]
    private static partial Regex FragmentPattern();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b|\b[0-9a-f]{1,4}(?::[0-9a-f]{0,4}){4,7}(?![0-9a-f:])", RegexOptions.IgnoreCase)]
    private static partial Regex IpPattern();

    [GeneratedRegex(@"((?:cookies?:|sessionid|csrftoken|auth_token|ct0|SAPISID|__Secure-\w+)\s*[=:]?\s*)[^\s;][^\r\n]*", RegexOptions.IgnoreCase)]
    private static partial Regex SecretPattern();
}
