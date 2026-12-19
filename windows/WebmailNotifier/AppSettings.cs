using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebmailNotifier;

/// <summary>
/// 사용자 설정과 확인 상태. %LOCALAPPDATA%\WebmailNotifier\settings.json 에 저장한다.
/// 비밀번호·OTP 등 인증정보는 어떤 형태로도 저장하지 않는다.
/// </summary>
public sealed class AppSettings
{
    // ── 사용자 설정 ──
    /// <summary>v0.7.0부터 배포본에 기관 주소를 넣지 않음. 처음 실행할 때 사용자가 입력.</summary>
    public const string DefaultHomeUrl = "";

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

    // ── 로그인 정보 저장·자동 채움 (v0.6.5) ──
    /// <summary>로그인에 성공하면 아이디·비밀번호를 이 PC에 암호화해 두고, 다음 로그인 화면에서 칸만 채움(버튼·OTP는 직접).</summary>
    public bool SaveLogin { get; set; }   // v0.7.0 팀 배포본부터 기본 꺼짐(각자 켬)
    /// <summary>아이디·비밀번호. DPAPI(현재 윈도우 사용자)로 암호화한 값만 저장.</summary>
    public string LoginProtected { get; set; } = "";
    /// <summary>화면 표시용 아이디 앞 두 글자("ab***").</summary>
    public string LoginIdHint { get; set; } = "";

    // ── 업데이트 (v0.7.0) ──
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>새 버전 알림을 이미 띄운 버전(같은 버전은 하루 한 번 확인 때 다시 알리지 않음).</summary>
    public string UpdateNotifiedVersion { get; set; } = "";

    // ── 휴대폰 알림 (텔레그램) ──
    public bool TelegramEnabled { get; set; }
    /// <summary>봇 토큰. DPAPI(현재 윈도우 사용자)로 암호화한 값만 저장.</summary>
    public string TelegramTokenProtected { get; set; } = "";
    public string TelegramChatId { get; set; } = "";
    public bool TelegramStatusAlerts { get; set; } = true;
    /// <summary>휴대폰(텔레그램) 알림 내용: 0 = 메일 수만, 1 = 보낸 사람까지, 2 = 보낸 사람 + 제목.</summary>
    public int PhoneDetail { get; set; }
    /// <summary>PC 윈도우 알림에 보낸 사람·제목 표시(내용이 PC 밖으로 나가지 않음).</summary>
    public bool PcDetail { get; set; } = true;
    /// <summary>이미 본 메일 줄(날짜|보낸 사람|제목) — 새로 온 메일 판별용, 최근 300개.</summary>
    public List<string> SeenMailKeys { get; set; } = new();
    public string LastPhoneError { get; set; } = "";
    /// <summary>연결 끊김 알림을 이미 보냈는지(다시 연결되면 해제).</summary>
    public bool DisconnectNotified { get; set; }

    // ── Claude 할 일 정리용 메일 기록 (v0.6.2, 기본 꺼짐) ──
    /// <summary>받은메일함에서 처음 본 메일의 보낸 사람·제목·시각·크기를 PC 폴더에 기록(메일을 열지 않음, 외부 전송 없음).</summary>
    public bool MailLogEnabled { get; set; }
    /// <summary>기록 폴더. 비우면 기본(%USERPROFILE%\ClaudeAI\200. 메일어플\메일기록).</summary>
    public string MailLogDir { get; set; } = "";
    /// <summary>보관 일수(1~90, 기본 14). 지난 파일은 자동 삭제.</summary>
    public int MailLogKeepDays { get; set; } = 14;
    /// <summary>보낸 사람 주소는 @도메인만 기록.</summary>
    public bool MailLogAddrDomainOnly { get; set; } = true;
    [JsonIgnore] public string MailLogPath => string.IsNullOrWhiteSpace(MailLogDir) ? MailLog.DefaultDir : MailLogDir.Trim();
    public string LastMailLogError { get; set; } = "";
    public DateTime? LastMailLogPrune { get; set; }

    // ── Gmail 알림 (「메일관련-알림」 채널용, v0.6.3, 기본 꺼짐) ──
    public bool GmailAlertEnabled { get; set; }
    /// <summary>보내는·받는 주소 겸용(본인 Gmail).</summary>
    public string GmailAddress { get; set; } = "";
    /// <summary>Gmail 앱 비밀번호. DPAPI(현재 윈도우 사용자)로 암호화한 값만 저장.</summary>
    public string GmailAppPasswordProtected { get; set; } = "";
    /// <summary>1 = 보낸 사람만, 2 = 보낸 사람 + 제목(기본).</summary>
    public int GmailDetail { get; set; } = 2;
    public int GmailStartHour { get; set; } = 7;
    public int GmailEndHour { get; set; } = 20;
    public bool GmailWeekdaysOnly { get; set; } = true;
    public int GmailDailyMax { get; set; } = 60;
    public DateTime? GmailSentDay { get; set; }
    public int GmailSentToday { get; set; }
    /// <summary>시간대 밖이거나 발송 실패로 아직 못 보낸 메일(최대 50).</summary>
    public List<GmailItem> GmailPending { get; set; } = new();
    public int GmailFailStreak { get; set; }
    public string LastGmailError { get; set; } = "";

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

    /// <summary>이 설정을 마지막으로 저장한 프로그램 버전(버전이 바뀌면 자동 백업).</summary>
    public string AppVersion { get; set; } = "";

    /// <summary>설정 파일을 읽지 못해 기본값(또는 백업)으로 시작했는지. 원본은 settings.broken-*.json 으로 보관.</summary>
    [JsonIgnore] public string LoadProblem { get; private set; } = "";

    public static string CurrentVersion
    {
        get
        {
            var v = typeof(AppSettings).Assembly.GetName().Version;
            return v is null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private static string BackupPath => Path.Combine(Dir, "settings.bak.json");

    /// <summary>
    /// 설정을 읽는다. 버전이 바뀌었으면 이전 설정을 settings.v{이전버전}.json 으로 백업한다.
    /// 읽기에 실패하면 원본을 settings.broken-*.json 으로 보관하고(덮어쓰지 않음) 마지막 백업으로 복구를 시도한다.
    /// </summary>
    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings { AppVersion = CurrentVersion };
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOpts) ?? throw new JsonException("빈 설정");
            if (s.AppVersion != CurrentVersion)
            {
                try
                {
                    var tag = string.IsNullOrEmpty(s.AppVersion) ? "old" : s.AppVersion;
                    File.Copy(FilePath, Path.Combine(Dir, $"settings.v{tag}.json"), overwrite: true);
                }
                catch { /* 백업 실패는 무시 */ }
                s.AppVersion = CurrentVersion;
                // 버전업 직후 첫 확인은 알림 없이 기준만 다시 잡는다(이전 버전의 잘못 기록된 수로 인한 오알림 방지)
                s.LastCount = -1;
                foreach (var f in s.Folders) f.LastCount = -1;
                s.Save();
            }
            return s;
        }
        catch (Exception ex)
        {
            var kept = Path.Combine(Dir, $"settings.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(FilePath, kept, overwrite: true); } catch { /* 무시 */ }
            try
            {
                if (File.Exists(BackupPath))
                {
                    var b = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(BackupPath), JsonOpts);
                    if (b is not null)
                    {
                        b.LoadProblem = $"설정 파일을 읽지 못해 마지막 백업으로 복구했습니다.\n원본 보관: {kept}\n({ex.Message})";
                        b.AppVersion = CurrentVersion;
                        return b;
                    }
                }
            }
            catch { /* 백업도 실패 */ }
            return new AppSettings
            {
                AppVersion = CurrentVersion,
                LoadProblem = $"설정 파일을 읽지 못해 기본값으로 시작했습니다.\n원본 보관: {kept}\n({ex.Message})",
            };
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        // 정상 저장 직전 상태를 한 벌 보관(손상 시 복구용)
        try { if (File.Exists(FilePath)) File.Copy(FilePath, BackupPath, overwrite: true); } catch { /* 무시 */ }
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
    /// <summary>이 메일함에서 이미 본 메일 줄(시각|보낸 사람|제목), 최근 300개(v0.6.6).</summary>
    public List<string> SeenKeys { get; set; } = new();
}
