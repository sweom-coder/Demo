namespace DuetApp;

/// <summary>앱 안에서 열 주소인지, 기본 브라우저로 넘길 주소인지 정한다.</summary>
public static class LinkPolicy
{
    // Claude 화면과 로그인(구글·애플·SSO)에 필요한 곳은 앱 안에서 연다.
    private static readonly string[] InAppHosts =
    {
        "claude.ai", "anthropic.com", "claude.com",
        "accounts.google.com", "appleid.apple.com", "login.microsoftonline.com",
        "challenges.cloudflare.com",
    };

    public static bool IsInApp(string url, string homeUrl)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return true;
        if (u.Scheme == "about" || u.Scheme == "blob" || u.Scheme == "data") return true;
        if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return false;
        if (Uri.TryCreate(homeUrl, UriKind.Absolute, out var h) && SameOrSub(u.Host, h.Host)) return true;
        return InAppHosts.Any(d => SameOrSub(u.Host, d));
    }

    public static bool SameOrSub(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
}
