namespace WebmailNotifier;

/// <summary>
/// 휴대폰(텔레그램) 새 메일 알림을 보낸 사람·제목과 함께 보내기 위한 '잠깐 미루기'(v0.7.4).
/// 휴대폰 알림 내용을 '보낸 사람'·'보낸 사람 + 제목'으로 정했는데 이번 확인에서 그 메일함 목록을 읽지 못했으면
/// (알리미 창을 쓰는 중이거나 받은메일함 목록이 아닌 화면이라 건너뜀) 최대 15분 미뤘다가 다음 확인에서 읽은 줄과 함께 보낸다.
/// '메일 수만'이거나 텔레그램이 꺼져 있으면 미루지 않는다(예전과 같음).
/// </summary>
public sealed class PhoneHold
{
    public const string InboxKey = "\u0001받은메일함";
    public static readonly TimeSpan HoldMax = TimeSpan.FromMinutes(15);

    private readonly Dictionary<string, (int Inc, DateTime Since)> _held = new();

    /// <summary>미뤄 둔 새 메일 수(없으면 0). 다음 확인에서 목록을 읽을 때 늘어난 수에 더한다.</summary>
    public int Held(string key) => _held.TryGetValue(key, out var h) ? h.Inc : 0;

    /// <summary>이번 확인의 메일함 하나. Read: 목록을 읽음(Rows = 새 메일 줄), Tried: 읽으려 했으나 실패.</summary>
    public sealed record Folder(string Name, int Increase, bool Read, bool Tried, IReadOnlyList<MailRow> Rows);

    /// <summary>Message: 보낼 텔레그램 글(없으면 null). Html: 텔레그램 HTML 서식을 쓴 글인지. NewlyHeld: 이번에 미룬 메일함. CountText: 같은 알림의 '메일 수만' 글(v0.7.7).</summary>
    public sealed record Result(string? Message, bool Html, List<string> NewlyHeld, string CountText = "");

    public Result Build(DateTime now, int detail, bool telegramOn, int inboxUnread,
        int inboxIncrease, bool inboxRead, IReadOnlyList<MailRow> inboxMails, IEnumerable<Folder> folders,
        IReadOnlyList<string>? keywords = null)
    {
        bool canHold = detail > 0 && telegramOn;
        var parts = new List<string>();
        var hits = new List<string>();
        var groups = new List<PhoneMessage.Group>();
        var held = new List<string>();
        static string Why(bool expired) => expired ? "알리미 창을 쓰는 중이라 목록을 열지 않음" : "목록에서 찾지 못함";

        bool Old(string key) => _held.TryGetValue(key, out var h) && now - h.Since >= HoldMax;
        void Hold(string key, int inc) => _held[key] = (inc, _held.TryGetValue(key, out var h) ? h.Since : now);

        // 받은메일함
        int inboxPend = inboxIncrease + Held(InboxKey);
        if (inboxPend > 0)
        {
            bool old = Old(InboxKey);
            if (canHold && !inboxRead && !old) { Hold(InboxKey, inboxPend); held.Add("받은메일함"); }
            else
            {
                _held.Remove(InboxKey);
                parts.Add($"받은메일함 +{inboxPend}");
                groups.Add(new("받은메일함", inboxPend, inboxMails.Take(inboxPend).ToList(), Why(old && !inboxRead)));
            }
        }

        // 다른 메일함(업체·국토부 등)
        var names = new HashSet<string>();
        foreach (var f in folders)
        {
            names.Add(f.Name);
            int pend = f.Increase + Held(f.Name);
            if (pend <= 0) continue;
            bool old = Old(f.Name);
            if (canHold && !f.Read && !f.Tried && !old) { Hold(f.Name, pend); held.Add(f.Name); continue; }
            _held.Remove(f.Name);
            parts.Add($"{f.Name} +{pend}");
            hits.Add(f.Name);
            groups.Add(new(f.Name, pend, (f.Read ? f.Rows : Array.Empty<MailRow>()).Take(pend).ToList(), Why(old && !f.Read && !f.Tried)));
        }
        // 감시 목록에서 빠진 메일함의 미룬 기록은 버린다
        foreach (var k in _held.Keys.Where(k => k != InboxKey && !names.Contains(k)).ToList()) _held.Remove(k);

        if (parts.Count == 0) return new Result(null, false, held);
        var count = Telegram.NewMailMessage(hits, parts, inboxUnread, groups.Sum(g => PhoneMessage.ImportantCount(g, keywords ?? Array.Empty<string>())));
        return detail > 0
            ? new Result(PhoneMessage.Build(groups, inboxUnread, detail, keywords), true, held, count)
            : new Result(count, false, held, count);
    }
}
