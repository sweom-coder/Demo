using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>휴대폰 상태 알림 글과 판단(v0.7.7): 알리미 꺼짐·절전, 로그인 끊김 까닭, 업무시간 재알림. 메일 내용은 넣지 않는다.</summary>
public static class PhoneStatus
{
    public enum Off { UserExit, Shutdown, LogOff }

    /// <summary>오늘이면 시각만, 다른 날이면 월·일까지.</summary>
    public static string When(DateTime t, DateTime now) => t.Date == now.Date ? $"{t:HH:mm}" : $"{t:MM-dd HH:mm}";

    public static string OffText(Off why, DateTime now) => why switch
    {
        Off.UserExit => $"⏹ 업무메일 알리미를 껐습니다. ({now:HH:mm})\n지금부터 새 메일 알림이 오지 않습니다. 다시 받으려면 PC에서 알리미를 켜고 로그인해 주세요.",
        Off.LogOff => $"⏹ PC의 윈도우에서 로그아웃해 업무메일 알리미가 꺼집니다. ({now:HH:mm})\n지금부터 새 메일 알림이 오지 않습니다. 다시 받으려면 PC에서 알리미를 켜고 로그인해 주세요.",
        _ => $"⏹ PC가 꺼지거나 다시 시작돼 업무메일 알리미가 꺼집니다. ({now:HH:mm})\n지금부터 새 메일 알림이 오지 않습니다. 다시 받으려면 PC에서 알리미를 켜고 로그인해 주세요.",
    };

    public static string SleepText(DateTime now) =>
        $"🌙 PC가 절전에 들어갑니다. ({now:HH:mm})\nPC가 깨어날 때까지 새 메일 알림이 오지 않습니다.";

    /// <summary>꺼질 때 알리지 못했을 때(전원이 갑자기 꺼짐·인터넷 끊김 등), 다시 켠 뒤 보내는 글.</summary>
    public static string GapText(DateTime from, DateTime now) =>
        $"ℹ️ 업무메일 알리미가 {When(from, now)}쯤 꺼졌다가 {now:HH:mm}에 다시 켜졌습니다.\n그동안 새 메일 알림이 멈춰 있었습니다. PC에서 로그인하면 다시 확인합니다.";

    public static string SleepGapText(DateTime from, DateTime to, DateTime now) =>
        $"ℹ️ PC가 {When(from, now)}부터 {When(to, now)}까지 절전 상태여서 새 메일 알림이 멈춰 있었습니다.\n지금부터 다시 확인합니다.";

    /// <summary>이보다 짧게 멈춘 것은 알리지 않는다(업데이트·다시 시작 포함).</summary>
    public static readonly TimeSpan GapMin = TimeSpan.FromMinutes(10);

    // ───────── 로그인이 끊긴 까닭 ─────────

    public const string Duplicate = "다른 PC나 브라우저에서 같은 아이디로 로그인함",
        Expired = "오래 쓰지 않았거나 로그인 시간이 지남",
        Paused = "PC를 쓰지 않아 로그인 유지가 멈춘 사이 끊김",
        Stuck = "웹메일 화면이 멈춰 알리미가 다시 접속함",
        NotYet = "알리미를 켠 뒤 아직 로그인하지 않음",
        ByUser = "알리미에서 직접 로그아웃함",
        Unknown = "확인하지 못함(웹메일이 안내를 남기지 않음)";

    private static readonly Regex DupRe = new(
        @"(다른|타)\s*(PC|컴퓨터|웹\s*브라우저|브라우저|기기|단말|장소|곳|위치|사용자|IP)[^.\n]{0,40}(로그인|접속)|중복\s*(로그인|접속)|이중\s*(로그인|접속)|동시\s*(로그인|접속)",
        RegexOptions.IgnoreCase);
    private static readonly Regex ExpRe = new(
        @"(세션|로그인|접속|사용)[^.\n]{0,15}(만료|시간\s*초과|종료)|(장시간|오랫동안|오랜\s*시간|일정\s*시간)[^.\n]{0,30}(사용|입력|활동|동작|이용)|미\s*사용으로|자동\s*로그아웃",
        RegexOptions.IgnoreCase);

    /// <summary>웹메일 안내 글자에서 끊긴 까닭을 찾는다. 까닭이 드러나지 않으면 null.</summary>
    public static string? ReasonFromText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : DupRe.IsMatch(text) ? Duplicate : ExpRe.IsMatch(text) ? Expired : null;

    /// <summary>로그인 필요 알림(휴대폰).</summary>
    public static string LoginText(string reason) =>
        $"🔒 업무메일 로그인이 필요합니다.\n까닭: {reason}\n다시 로그인할 때까지 새 메일 알림이 오지 않습니다. PC에서 로그인해 주세요." + DupHint(reason);

    private static string DupHint(string reason) => reason == Duplicate ? "\n본인이 로그인한 것이 아니면 비밀번호를 바꿔 주세요." : "";

    public static string RemindText(string reason, DateTime lostAt, DateTime now) =>
        $"🔔 아직 로그인하지 않아 {When(lostAt, now)}부터 새 메일 알림이 멈춰 있습니다.\n까닭: {reason}\nPC에서 로그인해 주세요. (다시 알림은 이번 한 번입니다)" + DupHint(reason);

    /// <summary>업무시간: 평일 9~18시. 공휴일은 가리지 않는다.</summary>
    public static bool InWorkHours(DateTime t) =>
        t.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && t.Hour >= 9 && t.Hour < 18;

    /// <summary>한 번 더 알릴 때인지: 첫 알림 뒤 1시간이 지났고, 업무시간이고, 이번 끊김에 아직 다시 알리지 않았을 때.</summary>
    public static bool ShouldRemind(DateTime? lostAt, bool reminded, DateTime now) =>
        lostAt is { } t && !reminded && InWorkHours(now) && now - t >= TimeSpan.FromHours(1);
}
