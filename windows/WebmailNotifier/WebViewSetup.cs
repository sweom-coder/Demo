using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace WebmailNotifier;

public static class WebViewSetup
{
    /// <summary>공통 보안 설정: 비밀번호·자동완성 저장 끔.</summary>
    public static void ApplySettings(CoreWebView2 core)
    {
        var s = core.Settings;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.AreDevToolsEnabled = false;
        s.IsStatusBarEnabled = true;
        s.AreDefaultContextMenusEnabled = true;
        s.IsZoomControlEnabled = true;
    }

    /// <summary>
    /// 웹메일과 다른 도메인인지. 기관 도메인(.or.kr/.go.kr 등)은 뒤 3마디, 그 외는 뒤 2마디로 비교.
    /// </summary>
    public static bool IsExternal(string url, string homeUrl)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        if (!Uri.TryCreate(homeUrl, UriKind.Absolute, out var h)) return false;
        return !string.Equals(BaseDomain(u.Host), BaseDomain(h.Host), StringComparison.OrdinalIgnoreCase);
    }

    public static string BaseDomain(string host)
    {
        var parts = host.Split('.');
        if (parts.Length <= 2 || System.Net.IPAddress.TryParse(host, out _)) return host;
        string[] secondLevel = { "or", "go", "co", "ac", "re", "ne", "pe", "mil" };
        int take = parts.Length >= 3 && parts[^1] == "kr" && secondLevel.Contains(parts[^2]) ? 3 : 2;
        return string.Join('.', parts[^take..]);
    }

    public static void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* 무시 */ }
    }
}
