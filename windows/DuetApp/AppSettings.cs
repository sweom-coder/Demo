using System.Text.Json;

namespace DuetApp;

/// <summary>%APPDATA%\DuetApp\settings.json 에 저장하는 설정.</summary>
public sealed class AppSettings
{
    public const string DefaultHomeUrl = "https://claude.ai/messages";

    public string HomeUrl { get; set; } = DefaultHomeUrl;
    /// <summary>창 닫기(X)를 누르면 끝내지 않고 트레이로 숨긴다.</summary>
    public bool CloseToTray { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public double Zoom { get; set; } = 1.0;
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; } = 1100;
    public int Height { get; set; } = 820;
    public bool Maximized { get; set; }
    /// <summary>트레이로 숨겼다는 풍선 안내를 한 번 보여 줬는지.</summary>
    public bool TrayTipShown { get; set; }

    public static string Version =>
        typeof(AppSettings).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DuetApp");

    /// <summary>로그인(쿠키)이 남는 WebView2 사용자 폴더. 이 폴더가 있으면 다음 실행에도 로그인 유지.</summary>
    public static string WebViewDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuetApp", "WebView2");

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* 깨진 파일이면 기본값 */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { /* 저장 실패는 무시(다음에 다시 저장) */ }
    }

    /// <summary>https 주소만 받는다. 앞뒤 공백 제거, 스킴이 없으면 https 를 붙인다.</summary>
    public static string? NormalizeUrl(string? input)
    {
        var s = (input ?? "").Trim();
        if (s.Length == 0) return null;
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttps) return null;
        return u.ToString();
    }
}
