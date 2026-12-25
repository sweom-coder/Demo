using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WebmailNotifier;

/// <summary>Gmail 알림에 담을 메일 한 통(보낸 사람 이름·도메인·제목·시각만).</summary>
public sealed record GmailItem(string Id, string Date, string From, string Dom, string Subject, bool Unread);

/// <summary>
/// 「메일관련-알림」 채널용 Gmail 알림(v0.6.3, 기본 꺼짐).
/// 확인 1회에 새로 본 받은메일함 메일을 묶어, 박사님 Gmail에서 박사님 Gmail로만 한 통 보낸다(앱 비밀번호 + smtp.gmail.com:587 TLS).
/// 담는 것: 보낸 사람 이름, 주소의 @도메인, (선택) 제목, 목록 시각, 안읽음. 본문·첨부·받는 사람·주소 앞부분·웹메일 링크는 넣지 않는다.
/// 제목은 검색용 고정 낱말 WMN-ALERT 로 시작하고, 본문 아래에 채널이 읽는 한 줄 JSON(WMN1 {...})을 붙인다.
/// </summary>
public static class GmailAlert
{
    public const string Tag = "[WMN-ALERT]";
    public const int MaxListed = 10;
    public const int MaxPending = 50;

    private static readonly JsonSerializerOptions JsonOpts = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static GmailItem ToItem(MailRow r)
    {
        var (name, addr) = MailLog.SplitSender(r.Sender, domainOnly: true);
        var subject = r.Subject.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (subject.Length > MailLog.SubjectMax) subject = subject[..MailLog.SubjectMax];
        return new GmailItem(MailLog.IdOf(r), r.Date, name, addr, subject, r.Unread);
    }

    /// <summary>알림 메일 제목·본문. detail: 1 = 보낸 사람만, 2 = 보낸 사람 + 제목.</summary>
    public static (string Subject, string Body) Build(IReadOnlyList<GmailItem> items, int detail, int unreadCount, DateTime now)
    {
        bool withSubject = detail >= 2;
        var subject = $"{Tag} 새 업무메일 {items.Count}통 · {now:MM/dd HH:mm}";
        var sb = new StringBuilder();
        foreach (var m in items.Take(MaxListed))
        {
            sb.Append("• ").Append(m.Date).Append("  ").Append(m.From);
            if (m.Dom.Length > 0) sb.Append(" (").Append(m.Dom).Append(')');
            if (withSubject) sb.Append(" — ").Append(m.Subject);
            sb.Append('\n');
        }
        if (items.Count > MaxListed) sb.Append($"외 {items.Count - MaxListed}통\n");
        if (unreadCount >= 0) sb.Append($"(받은메일함 안읽음 {unreadCount}통)\n");
        sb.Append("\n--- 기계용 ---\n");
        foreach (var m in items.Take(MaxListed))
        {
            var o = new Dictionary<string, object?>
            {
                ["v"] = 1, ["id"] = m.Id, ["date"] = m.Date, ["from"] = m.From, ["dom"] = m.Dom,
                ["subject"] = withSubject ? m.Subject : null, ["unread"] = m.Unread,
            };
            sb.Append("WMN1 ").Append(JsonSerializer.Serialize(o, JsonOpts)).Append('\n');
        }
        sb.Append("이 메일은 업무메일 알리미가 자동으로 보낸 것입니다.\n");
        return (subject, sb.ToString());
    }

    /// <summary>보낼 시간대 안인지(평일만 옵션, 시작~끝 시각).</summary>
    public static bool InWindow(DateTime now, int startHour, int endHour, bool weekdaysOnly)
    {
        if (weekdaysOnly && (now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday)) return false;
        int s = Math.Clamp(startHour, 0, 24), e = Math.Clamp(endHour, 0, 24);
        if (s == e || (s == 0 && e == 24)) return true;
        int h = now.Hour;
        return s < e ? (h >= s && h < e) : (h >= s || h < e);
    }

    /// <summary>대기 목록에 새 메일을 더한다(같은 번호 제외, 오래된 것부터 버려 최대 MaxPending).</summary>
    public static List<GmailItem> AddPending(List<GmailItem> pending, IEnumerable<MailRow> rows)
    {
        var list = new List<GmailItem>(pending);
        var ids = new HashSet<string>(list.Select(p => p.Id));
        foreach (var r in rows)
        {
            var it = ToItem(r);
            if (ids.Add(it.Id)) list.Add(it);
        }
        if (list.Count > MaxPending) list = list.Skip(list.Count - MaxPending).ToList();
        return list;
    }

    public static bool LooksLikeGmail(string addr) =>
        System.Text.RegularExpressions.Regex.IsMatch(addr.Trim(), @"^[^@\s]+@(gmail|googlemail)\.com$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>본인 Gmail → 본인 Gmail 로만 보낸다. 실패하면 까닭 글자, 성공하면 "".</summary>
    public static async Task<string> SendAsync(string gmail, string appPassword, string subject, string body)
    {
        gmail = gmail.Trim();
        var pw = appPassword.Replace(" ", "");
        if (!LooksLikeGmail(gmail)) return "Gmail 주소(@gmail.com)가 아닙니다.";
        if (pw.Length == 0) return "앱 비밀번호가 없습니다.";
        try
        {
            using var client = new SmtpClient("smtp.gmail.com", 587)
            {
                EnableSsl = true,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(gmail, pw),
                Timeout = 20_000,
            };
            using var msg = new MailMessage(new MailAddress(gmail, "업무메일 알리미"), new MailAddress(gmail))
            {
                Subject = subject,
                Body = body,
                SubjectEncoding = Encoding.UTF8,
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = false,
            };
            await client.SendMailAsync(msg);
            return "";
        }
        catch (SmtpException ex) when (ex.StatusCode == SmtpStatusCode.MustIssueStartTlsFirst || ex.Message.Contains("5.7"))
        {
            return "Gmail 로그인 실패(앱 비밀번호·2단계 인증 확인): " + ex.Message;
        }
        catch (Exception ex)
        {
            return ex.InnerException?.Message ?? ex.Message;
        }
    }
}
