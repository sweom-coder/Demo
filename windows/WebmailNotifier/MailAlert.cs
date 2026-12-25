using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>
/// PC 윈도우 알림 글자 만들기와 중요 메일 가리기(v0.6.8). 내용은 PC 안에서만 쓴다(텔레그램은 따로, 기본 '메일 수만').
/// </summary>
public static class MailAlert
{
    public const string DefaultKeywords = "국회, 의원실, 국회의원, 국토부, 국토교통부, molit.go.kr, assembly.go.kr, 긴급, 시급, 요구자료, 국정감사";

    /// <summary>새 메일 한 통과 그 메일함. Hit: 중요 메일로 본 낱말(아니면 null).</summary>
    public sealed record Item(MailRow Mail, string Folder, string? Hit);

    public static List<string> ParseKeywords(string? text) =>
        (text ?? "").Split(new[] { ',', '，', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(40).ToList();

    private static string Squash(string s) => Regex.Replace(s ?? "", @"\s+", "");

    /// <summary>글자들 가운데 처음 맞는 중요 낱말(띄어쓰기·대소문자 무시). 없으면 null. 메일함 이름 앞 번호("1 국토부")는 상관없음.</summary>
    public static string? Match(IReadOnlyList<string> keywords, params string?[] texts)
    {
        foreach (var k in keywords)
        {
            var kk = Squash(k);
            if (kk.Length == 0) continue;
            foreach (var t in texts)
                if (t is { Length: > 0 } && Squash(t).Contains(kk, StringComparison.OrdinalIgnoreCase)) return k;
        }
        return null;
    }

    public static Item Classify(MailRow m, string folder, IReadOnlyList<string> keywords, bool enabled) =>
        new(m, folder, enabled ? Match(keywords, m.Sender, m.Subject, folder) : null);

    /// <summary>메일함 숫자만 늘어 줄을 못 읽었을 때도 메일함 이름으로 중요 여부를 본다(예: '1 국토부' +1).</summary>
    public static string? FolderHit(string folder, IReadOnlyList<string> keywords, bool enabled) =>
        enabled ? Match(keywords, folder) : null;

    /// <summary>
    /// PC 알림(제목·본문). 중요 메일이 있으면 제목 앞에 '⚠ 중요'와 걸린 낱말을 붙이고 그 메일을 먼저 적는다.
    /// detail=false 면 보낸 사람·제목 없이 메일함별 수만.
    /// </summary>
    public static (string Title, string Text, bool Important) BuildPc(IReadOnlyList<Item> items, IReadOnlyList<string> parts,
        IReadOnlyList<string> folderHits, IReadOnlyList<string> importantFolders, int unread, bool detail, int total, int max = 6)
    {
        var hits = items.Where(i => i.Hit is not null).Select(i => i.Hit!).Concat(importantFolders).Distinct().ToList();
        bool important = hits.Count > 0;
        var ordered = items.OrderBy(i => i.Hit is null ? 1 : 0).ToList();
        var title = important
            ? $"⚠ 중요 메일 ({string.Join(", ", hits.Take(3))}) — 새 메일 {Math.Max(total, items.Count)}통"
            : folderHits.Count > 0
                ? $"[{string.Join(", ", folderHits.Select(FolderLabel))}] 새 메일 {Math.Max(total, items.Count)}통"
                : $"새 메일 {Math.Max(total, items.Count)}통";
        string text;
        if (detail && ordered.Count > 0)
        {
            var lines = ordered.Take(max).Select(i =>
                $"{(i.Hit is null ? "·" : "★")} {MailList.NameOnly(i.Mail.Sender)} — {MailList.Short(i.Mail.Subject, 48)} [{FolderLabel(i.Folder)}]").ToList();
            if (ordered.Count > max) lines.Add($"… 외 {ordered.Count - max}통");
            text = string.Join("\n", lines) + $"\n({string.Join(", ", parts)} · 받은메일함 안읽음 {unread}통)";
        }
        else
            text = string.Join(", ", parts) + $"  (받은메일함 안읽음 {unread}통)";
        if (text.Length > 250) text = text[..250] + "…";
        if (title.Length > 63) title = title[..62] + "…";
        return (title, text, important);
    }

    /// <summary>중요 메일 알림창에 적을 줄. detail=false 면 메일함·걸린 낱말만.</summary>
    public static List<string> PopupLines(IReadOnlyList<Item> items, IReadOnlyList<(string Folder, string Hit, int Inc)> importantFolders, bool detail)
    {
        var lines = items.Where(i => i.Hit is not null).Select(i => detail
            ? $"{MailList.NameOnly(i.Mail.Sender)} — {MailList.Short(i.Mail.Subject, 40)} [{FolderLabel(i.Folder)}]"
            : $"[{FolderLabel(i.Folder)}] 중요 메일 ('{i.Hit}')").ToList();
        foreach (var (folder, hit, inc) in importantFolders)
            if (!items.Any(i => i.Hit is not null && i.Folder == folder))
                lines.Add($"[{FolderLabel(folder)}] 새 메일 +{inc} ('{hit}' 메일함)");
        return lines;
    }

    /// <summary>"1 국토부" → "국토부" (앞 번호 떼기).</summary>
    public static string FolderLabel(string folder) => Regex.Replace(folder ?? "", @"^\d{1,2}[.)]?\s+", "");
}
