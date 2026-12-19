using System.Text;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>
/// [지금 확인] 점검 결과 창의 글자(v0.6.8). 캡처 한 장으로 무엇이 되고 안 됐는지 보이게 한다.
/// 기본은 보낸 사람·제목을 가린다(이름 첫 글자, 주소는 @도메인, 제목은 앞 두 글자와 글자 수).
/// </summary>
public static class DiagReport
{
    public sealed record FolderLine(string Name, int? Count, int LastCount, string ListResult);

    public sealed class Data
    {
        public string Version = "";
        public DateTime At;
        public string Status = "";
        public CheckStatus Kind;
        public bool TopNavFailed, LooksWebmail, PwVisible, CriteriaSet, InboxHeader;
        public string FramePath = "", FrameUrl = "", FrameReload = "", Screen = "";
        public List<MailRow> Rows = new();
        public List<FolderLine> Folders = new();
        public LoginAssist.LoginState? Login;
        public string LastPick = "", LastFill = "";
        public DateTime? LastAssistAt;
        public bool LoginSaved, PreferBio, BioAlerts, AutoStart;
        public string LoginHint = "", BioState = "";
        public DateTime? LoginAt;
        public string Session = "";
        public string LastDialog = "";
        public List<string> RecentLog = new();
        public string Phone = "", Gmail = "", MailLog = "", Important = "";
    }

    public static string MaskName(string sender)
    {
        var name = MailList.NameOnly(sender).Trim();
        var dom = Regex.Match(sender ?? "", @"@([\w.-]+)").Groups[1].Value;
        var masked = name.Length == 0 ? "(이름 없음)" : name[..1] + new string('*', Math.Clamp(name.Length - 1, 1, 6));
        return dom.Length > 0 ? $"{masked} <@{dom}>" : masked;
    }

    public static string MaskSubject(string subject)
    {
        var s = (subject ?? "").Trim();
        if (s.Length == 0) return "(제목 없음)";
        var tag = Regex.Match(s, @"^\[[^\]]{1,12}\]\s*").Value;   // 알리미가 붙인 [메일함] 표시는 그대로
        var rest = s[tag.Length..];
        return tag + (rest.Length <= 2 ? rest : rest[..2] + "○○") + $" ({s.Length}자)";
    }

    private static string Yn(bool b) => b ? "예" : "아니오";

    public static string Build(Data d, bool mask)
    {
        var sb = new StringBuilder();
        void L(string s = "") => sb.AppendLine(s);
        L($"업무메일 알리미 v{d.Version} 점검 결과  ({d.At:yyyy-MM-dd HH:mm:ss})");
        L($"결과: {d.Status}");
        L(mask ? "※ 보낸 사람·제목은 가렸습니다(캡처해 보내도 됩니다)." : "※ 보낸 사람·제목을 그대로 보이는 중입니다. 캡처해 보내기 전에 '가리기'를 켜세요.");
        L();
        L("[1] 웹메일 화면");
        L($"  웹메일 화면으로 보임: {Yn(d.LooksWebmail)}   연결 오류 화면: {Yn(d.TopNavFailed)}   비밀번호 칸 보임: {Yn(d.PwVisible)}");
        L($"  알림 기준: {(d.CriteriaSet ? "있음" : "없음 → 받은메일함에서 [설정] → 고급 → [알림 기준 찾기]")}   새로고침 프레임: {(d.FramePath.Length > 0 ? $"{d.FramePath} ({d.FrameUrl})" : "없음")}   이번 새로고침: {(d.FrameReload.Length > 0 ? d.FrameReload : "안 함")}");
        if (d.Screen.Length > 0) L($"  화면 글자(메일 화면이 아닐 때만): {d.Screen}");
        L();
        L("[2] 받은메일함 목록 읽기");
        if (d.Kind != CheckStatus.Ok) L("  (확인이 성공하지 않아 목록을 읽지 않았습니다)");
        else
        {
            L($"  받은메일함 머리글('받은메일함 N / M통') 찾음: {Yn(d.InboxHeader)}   읽은 줄: {d.Rows.Count}줄 (안읽음 {d.Rows.Count(r => r.Unread)}줄)");
            foreach (var r in d.Rows.Take(3))
                L($"   {(r.Unread ? "●" : "○")} {(mask ? MaskName(r.Sender) : MailList.NameOnly(r.Sender))} | {(mask ? MaskSubject(r.Subject) : MailList.Short(r.Subject, 50))} | {r.Date} | {r.Size}");
            if (d.Rows.Count == 0) L("  → 메일 줄을 못 읽었습니다. 이 창을 캡처해 주세요.");
        }
        L();
        L("[3] 알림 받을 메일함");
        if (d.Folders.Count == 0) L("  (받은메일함만)");
        foreach (var f in d.Folders)
            L($"  · {f.Name}: 지금 {(f.Count is { } c ? c + "통" : "화면에서 못 찾음")} (지난번 {(f.LastCount >= 0 ? f.LastCount + "통" : "-")}) — {f.ListResult}");
        L();
        L("[4] 로그인");
        L($"  로그인 정보 저장: {(d.LoginSaved ? "있음 (" + d.LoginHint + ")" : "없음")}   생체인증 기본 선택: {(d.PreferBio ? "켜짐" : "꺼짐")}   생체인증 진행 알림: {(d.BioAlerts ? "켜짐" : "꺼짐")}");
        L($"  로그인 시각: {(d.LoginAt is { } la ? la.ToString("MM-dd HH:mm") + $" ({SessionStats.Hm((d.At - la).TotalMinutes)}째)" : "-")}   윈도우 시작 때 자동 실행: {(d.AutoStart ? "켜짐" : "꺼짐")}");
        if (d.Login is { } g)
        {
            L($"  지금 화면: 로그인 칸 {(g.Form ? "찾음" : "없음")} · 생체인증 버튼 {g.Bio switch { "checked" => "골라져 있음", "unchecked" => "있음(안 골라짐)", _ => "못 찾음" }} · OTP 칸 {g.Otp switch { "visible" => "보임", "hidden" => "숨김", _ => "없음" }}");
            if (g.Radios.Count > 0) L($"  라디오 버튼: {string.Join("  ", g.Radios)}");
            if (g.Wait.Length > 0) L($"  대기 안내 글자: {g.Wait}");
            if (g.Fail.Length > 0) L($"  실패 안내 글자: {g.Fail}");
        }
        if (d.LastAssistAt is { } at)
            L($"  마지막 로그인 화면 도움({at:MM-dd HH:mm}): 생체인증 고르기 '{(d.LastPick.Length > 0 ? d.LastPick : "-")}', 칸 채우기 '{(d.LastFill.Length > 0 ? d.LastFill : "-")}'");
        if (d.BioState.Length > 0) L($"  생체인증 진행: {d.BioState}");
        if (d.LastDialog.Length > 0) L($"  마지막 웹메일 안내창: {d.LastDialog}");
        L();
        L("[5] 세션 끊김");
        L("  " + d.Session);
        if (d.RecentLog.Count > 0)
        {
            L("  끊김 기록 최근:");
            foreach (var x in d.RecentLog) L("   " + x);
        }
        L();
        L("[6] 알림");
        L($"  중요 메일 강조: {d.Important}");
        L($"  휴대폰(텔레그램): {d.Phone}   Gmail: {d.Gmail}   메일 기록: {d.MailLog}");
        return sb.ToString();
    }
}
