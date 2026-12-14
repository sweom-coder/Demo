using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>
/// Claude 할 일 정리용 새 메일 기록(v0.6.2, 기본 꺼짐).
/// 받은메일함 목록에서 처음 보는 메일 줄의 보낸 사람·제목·시각·크기만 PC 폴더의
/// mail-YYYY-MM-DD.jsonl 에 한 줄씩 덧붙인다. 메일을 열지 않고, 본문·첨부·인증정보는 기록하지 않는다.
/// 이 파일은 어디로도 보내지 않는다(Claude가 PC 폴더에서 읽을 때만 내용이 Claude 쪽으로 전달됨).
/// Claude 쪽 정리 표시는 claude-정리상태.json 에 Claude만 쓴다(이 프로그램은 건드리지 않음).
/// </summary>
public static class MailLog
{
    public const int FormatVersion = 1;
    public const long DailyLimitBytes = 2 * 1024 * 1024;
    public const int SubjectMax = 200;

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ClaudeAI", "200. 메일어플", "메일기록");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private static readonly Regex FileRe = new(@"^mail-(\d{4})-(\d{2})-(\d{2})\.jsonl$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex AddrRe = new(@"<\s*([^>|\s]+@[^>|\s]+)", RegexOptions.None, TimeSpan.FromSeconds(1));

    public sealed record Entry(int v, string id, string seen, string date, string box, string from, string addr,
        string subject, bool unread, string size, string? preview, string[]? files);

    public static string FileFor(string dir, DateTime day) => Path.Combine(dir, $"mail-{day:yyyy-MM-dd}.jsonl");

    /// <summary>같은 메일이면 늘 같은 번호(목록 열쇠의 SHA-256 앞 16자).</summary>
    public static string IdOf(MailRow r)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(r.Key));
        return Convert.ToHexString(h, 0, 8).ToLowerInvariant();
    }

    /// <summary>"김OO &lt;kim@molit.go.kr|대한민국&gt;" → ("김OO", "@molit.go.kr" 또는 전체 주소).</summary>
    public static (string Name, string Addr) SplitSender(string sender, bool domainOnly)
    {
        var name = MailList.NameOnly(sender);
        var m = AddrRe.Match(sender);
        string addr = "";
        if (m.Success) addr = m.Groups[1].Value.Trim();
        else if (sender.Contains('@')) addr = sender.Trim().Trim('<', '>', '"');
        if (domainOnly && addr.Contains('@')) addr = addr[addr.IndexOf('@')..];
        return (name, addr);
    }

    public static Entry ToEntry(MailRow r, DateTimeOffset seen, string box, bool domainOnly)
    {
        var (name, addr) = SplitSender(r.Sender, domainOnly);
        var subject = r.Subject.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (subject.Length > SubjectMax) subject = subject[..SubjectMax];
        return new Entry(FormatVersion, IdOf(r), seen.ToString("yyyy-MM-dd'T'HH:mm:sszzz"), r.Date, box, name, addr,
            subject, r.Unread, r.Size, null, null);
    }

    /// <summary>최근 days 일 파일에 이미 적힌 번호(껐다 켜도 겹쳐 적지 않게).</summary>
    public static HashSet<string> RecentIds(string dir, DateTime today, int days = 2)
    {
        var ids = new HashSet<string>();
        for (int i = 0; i < days; i++)
        {
            var f = FileFor(dir, today.AddDays(-i));
            if (!File.Exists(f)) continue;
            try
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, new UTF8Encoding(false));
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    try
                    {
                        using var d = JsonDocument.Parse(line);
                        if (d.RootElement.TryGetProperty("id", out var id) && id.GetString() is { } s) ids.Add(s);
                    }
                    catch (JsonException) { /* 깨진 줄은 건너뜀 */ }
                }
            }
            catch (IOException) { }
        }
        return ids;
    }

    /// <summary>
    /// 새 메일 줄을 오늘 파일에 덧붙인다. 이미 적힌 번호는 건너뛴다. 적은 줄 수를 돌려준다.
    /// 하루 크기 상한을 넘으면 적지 않고 예외(상태줄 표시용).
    /// </summary>
    public static int Append(string dir, IEnumerable<MailRow> rows, DateTimeOffset now, string box = "받은메일함", bool domainOnly = true)
    {
        Directory.CreateDirectory(dir);
        EnsureReadme(dir);
        var known = RecentIds(dir, now.LocalDateTime.Date);
        var sb = new StringBuilder();
        int n = 0;
        foreach (var r in rows)
        {
            var e = ToEntry(r, now, box, domainOnly);
            if (!known.Add(e.id)) continue;
            sb.Append(JsonSerializer.Serialize(e, JsonOpts)).Append('\n');
            n++;
        }
        if (n == 0) return 0;
        var file = FileFor(dir, now.LocalDateTime.Date);
        var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
        using var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete);
        if (fs.Length + bytes.Length > DailyLimitBytes)
            throw new IOException("오늘 기록 파일이 2MB를 넘어 기록을 멈췄습니다.");
        fs.Write(bytes, 0, bytes.Length);
        return n;
    }

    /// <summary>보관 기간이 지난 mail-*.jsonl 을 지운다(오늘 포함 keepDays 일 보관). 지운 개수.</summary>
    public static int Prune(string dir, DateTime today, int keepDays)
    {
        if (!Directory.Exists(dir)) return 0;
        keepDays = Math.Clamp(keepDays, 1, 90);
        var cutoff = today.Date.AddDays(-(keepDays - 1));
        int n = 0;
        foreach (var f in Directory.GetFiles(dir, "mail-*.jsonl"))
        {
            var m = FileRe.Match(Path.GetFileName(f));
            if (!m.Success) continue;
            if (!DateTime.TryParse($"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value}", out var day)) continue;
            if (day >= cutoff) continue;
            try { File.Delete(f); n++; } catch { /* 열려 있으면 다음에 */ }
        }
        return n;
    }

    /// <summary>[기록 모두 지우기]: 기록 파일과 Claude 정리 표시 파일을 지운다(다른 파일은 건드리지 않음).</summary>
    public static int DeleteAll(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        int n = 0;
        foreach (var f in Directory.GetFiles(dir, "mail-*.jsonl").Concat(Directory.GetFiles(dir, "claude-정리상태.json")))
        {
            try { File.Delete(f); n++; } catch { }
        }
        return n;
    }

    public const string ReadmeText = """
        업무메일 알리미 — Claude 할 일 정리용 새 메일 기록 (v0.6.2)

        · mail-YYYY-MM-DD.jsonl : 알리미가 받은메일함 목록에서 처음 본 메일 한 통 = 한 줄(JSON).
          항목: v(형식) id(메일 번호) seen(알리미가 본 시각) date(목록 날짜) box(메일함) from(보낸 사람 이름)
                addr(보낸 사람 주소 — 기본은 @도메인만) subject(제목) unread(안읽음) size(크기)
                preview·files(본문·첨부 이름 — 이 버전은 기록하지 않음, 항상 null)
          메일을 열지 않으며, 본문·첨부 내용·비밀번호·OTP·토큰은 기록하지 않습니다.
        · claude-정리상태.json : Claude가 정리한 메일 번호를 적는 파일(Claude만 씀).
        · 보관 기간(기본 14일)이 지난 파일은 알리미가 자동으로 지웁니다. [설정] → [기록 모두 지우기]로 바로 지울 수도 있습니다.

        사용: Claude에게 "메일 할 일 정리해줘"라고 하면 이 폴더의 정리 안 한 메일을 읽어
              해야 할 일 · 회신 필요 · 기한 · 참고만으로 나눠 알려 줍니다.
        주의: Claude가 이 파일을 읽는 순간 그 내용(보낸 사람·제목)은 Anthropic 서버로 전달되어 처리됩니다.
              공단 보안 지침을 확인한 뒤 사용하세요.
        """;

    public static void EnsureReadme(string dir)
    {
        var f = Path.Combine(dir, "README.txt");
        try { if (!File.Exists(f)) File.WriteAllText(f, ReadmeText.Replace("\n", "\r\n"), new UTF8Encoding(true)); } catch { }
    }
}
