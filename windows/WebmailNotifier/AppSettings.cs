using System.Text.Encodings.Web;
using System.Text.Json;

namespace WebmailNotifier;

/// <summary>
/// 사용자 설정과 확인 상태. %LOCALAPPDATA%\WebmailNotifier\settings.json 에 저장한다.
/// 비밀번호·OTP 등 인증정보는 어떤 형태로도 저장하지 않는다.
/// </summary>
public sealed class AppSettings
{
    // ── 사용자 설정 ──
    public const string DefaultHomeUrl = "https://webmail.kotsa.or.kr/";

    public string HomeUrl { get; set; } = DefaultHomeUrl;
    public string CountRegex { get; set; } = "";
    public int CountIndex { get; set; }
    /// <summary>새로고침할 하위 프레임 경로(예: "1")와 그 프레임의 주소 경로. 최상위는 절대 새로고침하지 않음.</summary>
    public string RefreshFramePath { get; set; } = "";
    public string RefreshFrameUrl { get; set; } = "";
    public string LoginUrlKeyword { get; set; } = "";
    /// <summary>받은메일함 외에 따로 감시할 메일함(예: 국토부). 이름과 마지막으로 본 안읽은 수.</summary>
    public List<FolderWatch> Folders { get; set; } = new() { new FolderWatch { Name = "국토부" } };
    public int IntervalMin { get; set; } = 5;
    public int ActiveStartHour { get; set; } = 0;
    public int ActiveEndHour { get; set; } = 24;
    public int MaxSessionHours { get; set; } = 10;
    public int RenderWaitSec { get; set; } = 5;
    public bool MissingAsZero { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    /// <summary>받은메일함 새 메일 알림(메일함 선택 창에서 받은메일함 체크 해제 시 끔).</summary>
    public bool InboxAlerts { get; set; } = true;
    /// <summary>PC를 쓰는 동안(입력이 있는 동안) 웹메일 로그인 유지.</summary>
    public bool KeepAliveEnabled { get; set; } = true;
    /// <summary>PC 입력이 이 시간(분) 이상 없으면 로그인 유지를 멈춤(자리 비움·화면 잠금).</summary>
    public int KeepAliveIdleLimitMin { get; set; } = 10;
    /// <summary>PC를 안 쓸 때(자리 비움·화면 잠금)도 로그인 유지. 켜면 KeepAliveIdleLimitMin 은 무시.</summary>
    public bool KeepAliveAlways { get; set; } = true;
    /// <summary>앱이 실행 중인 동안 시스템 절전 진입을 막음(화면 꺼짐·잠금은 그대로).</summary>
    public bool PreventSleep { get; set; }

    // ── 휴대폰 알림 (텔레그램) ──
    public bool TelegramEnabled { get; set; }
    /// <summary>봇 토큰. DPAPI(현재 윈도우 사용자)로 암호화한 값만 저장.</summary>
    public string TelegramTokenProtected { get; set; } = "";
    public string TelegramChatId { get; set; } = "";
    public bool TelegramStatusAlerts { get; set; } = true;
    public string LastPhoneError { get; set; } = "";

    // ── 상태 ──
    public DateTime? LoginAt { get; set; }
    public int LastCount { get; set; } = -1;
    public DateTime? LastCheckAt { get; set; }
    public string LastStatus { get; set; } = "";
    public bool SessionNotified { get; set; }

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WebmailNotifier");

    private static string FilePath => Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOpts) ?? new AppSettings();
        }
        catch
        {
            // 손상된 설정은 무시하고 기본값으로 시작
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>확인 시간대 안인지. 시작==끝 이거나 0~24 이면 항상.</summary>
    public bool InActiveHours(DateTime now)
    {
        int s = Math.Clamp(ActiveStartHour, 0, 24), e = Math.Clamp(ActiveEndHour, 0, 24);
        if (s == e || (s == 0 && e == 24)) return true;
        int h = now.Hour;
        return s < e ? (h >= s && h < e) : (h >= s || h < e);
    }

    public bool SessionExpired(DateTime now) =>
        MaxSessionHours > 0 && LoginAt is { } t && now - t > TimeSpan.FromHours(MaxSessionHours);
}

public sealed class FolderWatch
{
    public string Name { get; set; } = "";
    public int LastCount { get; set; } = -1;
}
