using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>
/// 휴대폰(텔레그램) 새 메일 알림 글 꾸미기(v0.7.6). '보낸 사람까지'·'보낸 사람 + 제목'일 때만 쓴다.
/// 텔레그램 HTML 서식: 맨 위에 총 통수, 메일함마다 굵은 이름 한 번과 인용 상자 하나, 상자 안에 제목 → 보낸 사람.
/// 제목·이름 속 &lt; &gt; &amp; 는 글자 그대로 보이도록 바꾼다(EscapeHtml).
/// </summary>
public static class PhoneMessage
{
    /// <summary>메일함 하나. Count: 늘어난 수, Mails: 그중 목록에서 읽은 줄, Why: 못 읽은 메일이 있으면 그 까닭.</summary>
    public sealed record Group(string Folder, int Count, IReadOnlyList<MailRow> Mails, string? Why = null);

    /// <summary>한 알림에 적는 메일 줄 수(같은 메일은 합쳐서 한 줄로 센다). 텔레그램 글자 제한(4096자) 안에 들어가는 값.</summary>
    public const int MaxLines = 8;
    private const int MaxSubject = 80, MaxSender = 40, MaxFolder = 40;

    /// <summary>
    /// 텔레그램 HTML 글. detail: 1 = 보낸 사람까지, 2 = 보낸 사람 + 제목.
    /// 차단메일 안내는 매일 같은 내용이라 맨 아래에 통수만 한 줄로 적는다.
    /// keywords: 중요 낱말(v0.7.7, 없으면 강조 안 함). 중요 메일이 있으면 맨 위에 ⚠️ 한 줄, 그 메일과 메일함을 먼저 적고 줄 수 제한에서도 먼저 넣는다.
    /// </summary>
    public static string Build(IReadOnlyList<Group> groups, int inboxUnread, int detail, IReadOnlyList<string>? keywords = null)
    {
        keywords ??= Array.Empty<string>();
        var sb = new StringBuilder();
        int important = groups.Sum(g => ImportantCount(g, keywords));
        if (important > 0)
        {
            // '보낸 사람까지'일 때 제목에서 걸린 낱말은 제목을 드러내므로 적지 않는다
            var hits = groups.Where(g => !IsBlockedNotice(g))
                .SelectMany(g => g.Mails.Select(m => detail >= 2 ? MailAlert.Match(keywords, m.Sender, m.Subject, g.Folder) : MailAlert.Match(keywords, m.Sender, g.Folder))
                    .Append(g.Count > g.Mails.Count ? MailAlert.Match(keywords, g.Folder) : null))
                .Where(h => h is not null).Distinct().Take(3).ToList();
            sb.Append($"⚠️ <b>중요 메일 {important}통</b>{(hits.Count > 0 ? $" ({EscapeHtml(string.Join(", ", hits))})" : "")}\n");
        }
        sb.Append($"📬 <b>새 메일 {groups.Sum(g => g.Count)}통</b> · 받은메일함 안읽음 {inboxUnread}통");
        // 중요 메일이 있는 메일함을 먼저. 줄 수가 모자라면 뒤 메일함의 중요 메일 자리를 남겨 둔다.
        var ordered = groups.Where(g => !IsBlockedNotice(g)).Select(g => (G: g, Lines: Merge(g.Mails, detail, g.Folder, keywords)))
            .OrderBy(x => ImportantCount(x.G, keywords) > 0 ? 0 : 1).ToList();
        int importantLeft = ordered.Sum(x => x.Lines.Count(l => l.Important));
        int left = MaxLines;
        foreach (var (g, lines) in ordered)
        {
            sb.Append($"\n\n📁 <b>{EscapeHtml(Clip(g.Folder, MaxFolder))}</b> {g.Count}통");
            var box = new List<string>();
            int shown = 0;
            foreach (var (mail, n, imp) in lines)
            {
                if (imp) importantLeft--;
                if (left == 0 || (!imp && left <= importantLeft)) continue;
                left--;
                shown += n;
                var times = n > 1 ? $" <b>×{n}</b>" : "";
                var from = EscapeHtml(Clip(MailList.NameOnly(mail.Sender), MaxSender));
                var subject = Clip(mail.Subject, MaxSubject);
                var title = EscapeHtml(subject.Length > 0 ? subject : "(제목 없음)");
                box.Add(detail >= 2
                    ? $"{(imp ? $"⚠️ <b>{title}</b>" : title)}{times}\n– {from}"
                    : $"{(imp ? $"⚠️ <b>{from}</b>" : from)}{times}");
            }
            int unread = Math.Max(0, g.Count - g.Mails.Count);
            int more = Math.Max(0, g.Count - unread - shown);
            if (more > 0) box.Add($"그 밖 {more}통");
            if (unread > 0)
                box.Add($"{(g.Mails.Count > 0 ? "그 밖 " : "")}{unread}통은 {(detail >= 2 ? "보낸 사람·제목" : "보낸 사람")}을 읽지 못함" +
                        (string.IsNullOrEmpty(g.Why) ? "" : $": {EscapeHtml(g.Why)}"));
            sb.Append($"\n<blockquote>{string.Join(detail >= 2 ? "\n\n" : "\n", box)}</blockquote>");
        }
        var blocked = groups.Where(IsBlockedNotice).ToList();
        if (blocked.Count > 0)
            sb.Append("\n\n🛡 " + string.Join(", ", blocked.Select(g => $"{EscapeHtml(Clip(g.Folder, MaxFolder))} {g.Count}통")));
        return sb.ToString();
    }

    /// <summary>
    /// 통수만 적어도 되는 차단메일 안내인지: 메일함 이름에 '차단'이 있고, 늘어난 메일을 모두 읽었는데 제목이 전부 차단·스팸 안내일 때만.
    /// 다른 메일이 섞였거나 못 읽은 메일이 있으면 보통 메일함처럼 적는다.
    /// </summary>
    public static bool IsBlockedNotice(Group g) =>
        g.Folder.Contains("차단") && g.Mails.Count > 0 && g.Mails.Count >= g.Count &&
        g.Mails.All(m => Regex.IsMatch(m.Subject, @"차단\s*메일|스팸"));

    /// <summary>
    /// 메일함 하나에서 중요 메일 수(v0.7.7). 목록에서 못 읽은 메일은 메일함 이름이 중요 낱말에 걸릴 때만 센다. 차단메일 안내는 세지 않는다.
    /// </summary>
    public static int ImportantCount(Group g, IReadOnlyList<string> keywords) =>
        keywords.Count == 0 || IsBlockedNotice(g) ? 0
            : g.Mails.Count(m => MailAlert.Match(keywords, m.Sender, m.Subject, g.Folder) is not null)
              + (MailAlert.Match(keywords, g.Folder) is not null ? Math.Max(0, g.Count - g.Mails.Count) : 0);

    /// <summary>
    /// 보낸 사람(이름)과 제목이 같은 메일을 하나로 합치고 통수를 센다. 중요 메일을 먼저, 나머지는 처음 나온 순서 그대로.
    /// </summary>
    private static List<(MailRow Mail, int N, bool Important)> Merge(IReadOnlyList<MailRow> mails, int detail, string folder, IReadOnlyList<string> keywords) =>
        mails.Select(m => (Mail: m, Imp: MailAlert.Match(keywords, m.Sender, m.Subject, folder) is not null))
            .GroupBy(x => (MailList.NameOnly(x.Mail.Sender), detail >= 2 ? x.Mail.Subject.Trim() : "", x.Imp))
            .Select(g => (g.First().Mail, g.Count(), g.Key.Imp)).OrderBy(x => x.Imp ? 0 : 1).ToList();

    public static string EscapeHtml(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>서식을 뺀 글(텔레그램이 서식을 받아들이지 않을 때 다시 보내는 용도).</summary>
    public static string ToPlain(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(html, @"</?(b|blockquote)>", ""));

    /// <summary>줄바꿈·이어진 공백을 한 칸으로 줄이고 길면 자른다. 이모지 같은 두 칸짜리 글자의 가운데는 자르지 않는다.</summary>
    private static string Clip(string s, int max)
    {
        s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
        if (s.Length <= max) return s;
        if (char.IsHighSurrogate(s[max - 1])) max--;
        return s[..max] + "…";
    }
}
