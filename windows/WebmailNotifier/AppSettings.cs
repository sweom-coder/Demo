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
    /// <summary>v0.7.3: [메일함 고르기]에서 한 번이라도 저장했는지. 안 했으면 처음 기본 체크(스팸·휴지통 등 제외)를 보여 준다.</summary>
    public bool FoldersPicked { get; set; }

    /// <summary>처음 메일함을 고를 때 기본으로 체크하지 않을 메일함(스팸·휴지통·보낸메일·임시보관·'… 비우기').</summary>
    public static bool IsSkipByDefault(string name)
    {
        var n = (name ?? "").Replace(" ", "");
        return n.Length == 0 || n.Contains("스팸") || n.Contains("휴지통") || n.Contains("비우기") || n.Contains("지운편지") ||
               n.Contains("지운메일") || n.StartsWith("보낸") || n.Contains("임시") || n.Contains("Spam", StringComparison.OrdinalIgnoreCase) ||
               n.Contains("Trash", StringComparison.OrdinalIgnoreCase) || n.Contains("Junk", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>아직 메일함을 직접 고른 적이 없는지(예전 버전 사용자는 기본값 '국토부' 하나 그대로일 때만).</summary>
    public bool FoldersNeverPicked =>
        !FoldersPicked && (Folders.Count == 0 || (Folders.Count == 1 && Folders[0].Name == "국토부"));

    /// <summary>처음 고를 때 기본 체크: 스팸·휴지통 등을 뺀 전부.</summary>
    public static List<string> DefaultFolderPick(IEnumerable<string> names) => names.Where(n => !IsSkipByDefault(n)).ToList();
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
    /// <summary>로그인 화면에서 인증 방식을 '모바일생체인증'으로 골라 둠(v0.6.7, 웹메일 기본값 OTP 대신). 로그인 버튼은 직접.</summary>
    public bool PreferBioLogin { get; set; } = true;

    /// <summary>창 크기·위치(x, y, 너비, 높이, 화면 픽셀). 비면 처음 크기(v0.6.9).</summary>
    public int[]? WindowBounds { get; set; }
    /// <summary>창을 최대화해 두었는지.</summary>
    public bool WindowMaximized { get; set; }

    // ── v0.6.8: 생체인증 진행 알림·세션 끊김 주기·중요 메일 강조 ──
    /// <summary>생체인증 로그인 대기·실패·시간 초과를 PC 트레이로 알림.</summary>
    public bool BioLoginAlerts { get; set; } = true;
    /// <summary>생체인증 대기 시간 초과로 볼 초(60~600, 기본 180).</summary>
    public int BioTimeoutSec { get; set; } = 180;
    /// <summary>세션 끊김 기록으로 끊길 때가 일정하면 10분 전에 미리 알림.</summary>
    public bool SessionWarnEnabled { get; set; } = true;
    /// <summary>끊길 때가 가까우면(3분 전), 그리고 10분 넘게 서버 요청이 없으면 목록 프레임만 새로 고침(로그인 버튼은 누르지 않음).</summary>
    public bool SessionRefresh { get; set; } = true;
    /// <summary>세션이 끝난 기록(최근 40개). 메일 내용은 없음.</summary>
    public List<SessionEnd> SessionHistory { get; set; } = new();
    /// <summary>미리 알림을 이미 보낸 로그인(LoginAt 값).</summary>
    public DateTime? SessionWarnedFor { get; set; }
    /// <summary>중요 메일(국회·의원실·국토부·긴급 등) 강조: 경고 아이콘·소리·색 있는 알림창.</summary>
    public bool ImportantEnabled { get; set; } = true;
    /// <summary>중요 메일로 볼 낱말(쉼표로 구분). 보낸 사람·주소·제목·메일함 이름에 들어 있으면 중요.</summary>
    public string ImportantKeywords { get; set; } = MailAlert.DefaultKeywords;
    /// <summary>중요 메일이면 닫을 때까지 남는 색 있는 알림창(화면 오른쪽 아래).</summary>
    public bool ImportantPopup { get; set; } = true;
    /// <summary>중요 메일이면 경고음.</summary>
    public bool ImportantSound { get; set; } = true;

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

    // ── 알림 누락 막기 (v0.7.7) ──
    /// <summary>아직 휴대폰으로 보내지 못한 알림(보관함, PhoneOutbox).</summary>
    public List<PhoneItem> PhonePending { get; set; } = new();
    /// <summary>끝내 보내지 못하고 버린 새 메일 알림 수(다음에 연결되면 알림).</summary>
    public int PhoneLost { get; set; }
    /// <summary>알리미가 마지막으로 살아 있던 때(5분마다 저장).</summary>
    public DateTime? LastAliveAt { get; set; }
    /// <summary>꺼진 것을 휴대폰으로 아직 알리지 못했는지(실행 중에는 true, 꺼짐 알림을 보내면 false).</summary>
    public bool OffUntold { get; set; }
    /// <summary>로그인이 끊겨 알린 때와 까닭, 업무시간 재알림을 했는지.</summary>
    public DateTime? LoginLostAt { get; set; }
    public string LoginLostReason { get; set; } = "";
    public bool LoginReminded { get; set; }
    /// <summary>윈도우 시작 때 자동 실행할지 이미 물었는지.</summary>
    public bool AutoStartAsked { get; set; }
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

/// <summary>세션(로그인)이 끝난 기록 한 건(v0.6.8). 메일 내용은 적지 않는다.</summary>
public sealed class SessionEnd
{
    public DateTime At { get; set; }
    /// <summary>서버(웹메일이 로그아웃시킴) · 화면멈춤(알리미가 다시 접속) · 엔진(브라우저 엔진 오류) · 최대시간 · 직접</summary>
    public string Kind { get; set; } = "";
    public DateTime? LoginAt { get; set; }
    /// <summary>로그인 뒤 마지막으로 정상 확인된 때까지(분). 끊긴 때는 이것과 DetectMin 사이.</summary>
    public double AliveMin { get; set; }
    /// <summary>로그인 뒤 끊김을 알아챈 때까지(분).</summary>
    public double DetectMin { get; set; }
    /// <summary>끊김을 알아챘을 때 PC 입력이 없던 시간(분).</summary>
    public double IdleMin { get; set; }
    /// <summary>그때 '로그인 유지'가 멈춰 있었는지(PC 미사용).</summary>
    public bool KeepAlivePaused { get; set; }
}

public sealed class FolderWatch
{
    public string Name { get; set; } = "";
    public int LastCount { get; set; } = -1;
    /// <summary>이 메일함에서 이미 본 메일 줄(시각|보낸 사람|제목), 최근 300개(v0.6.6).</summary>
    public List<string> SeenKeys { get; set; } = new();
}
