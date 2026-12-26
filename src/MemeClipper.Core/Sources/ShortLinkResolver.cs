namespace MemeClipper.Core.Sources;

/// <summary>Suit à la main les redirections d'un lien court TikTok, pour ne jamais contacter un autre site.</summary>
internal sealed class ShortLinkResolver(HttpClient http)
{
    private const int MaxHops = 5;

    public static ShortLinkResolver Default { get; } = new(CreateClient());

    public async Task<ParsedLink> ResolveAsync(ParsedLink link, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        var address = new Uri(link.Url);
        for (var hop = 0; hop < MaxHops; hop++)
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if ((int)response.StatusCode == 429) throw new ClipException(ClipError.RateLimited);
            if ((int)response.StatusCode >= 500) throw new ClipException(ClipError.Network, $"HTTP {(int)response.StatusCode}");
            if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is not { } location) break;

            address = new Uri(address, location);
            if (address.Scheme != "https" || !address.IsDefaultPort || address.UserInfo.Length > 0
                || !(address.Host == "tiktok.com" || address.Host.EndsWith(".tiktok.com", StringComparison.Ordinal)))
                throw new ClipException(ClipError.UnsupportedUrl);
            try
            {
                if (LinkParser.Parse(address.AbsoluteUri) is { IsShort: false } found) return found;
            }
            catch (ClipException e) when (e.Code == ClipError.UnsupportedUrl) { } // étape intermédiaire
        }
        // Un code expiré ramène à l'accueil.
        throw new ClipException(ClipError.Unavailable);
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        return client;
    }
}
