namespace WebmailNotifier;

/// <summary>아직 휴대폰으로 보내지 못한 알림 한 건(v0.7.7). 설정 파일에 저장해 알리미를 다시 켜도 이어서 보낸다.</summary>
public sealed class PhoneItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime At { get; set; }
    /// <summary>mail = 새 메일, login = 로그인 필요, net = 웹메일 연결, info = 그 밖의 상태.</summary>
    public string Topic { get; set; } = PhoneOutbox.Info;
    public string Text { get; set; } = "";
    public bool Html { get; set; }
    /// <summary>글에 담긴 내용 수준(0 = 메일 수만, 1 = 보낸 사람까지, 2 = 보낸 사람 + 제목).</summary>
    public int Detail { get; set; }
    /// <summary>보내기 전에 설정을 더 적은 내용으로 바꾸면 대신 보낼 글(메일 수만).</summary>
    public string CountText { get; set; } = "";
}

/// <summary>
/// 휴대폰 알림 보관함(v0.7.7, 순수 판단). 전송에 실패한 알림을 순서대로 두었다가 연결되면 보낸다.
/// 새 메일은 3일, 상태 알림은 12시간까지 두고, 50건을 넘으면 오래된 것부터 버린다. 버린 새 메일 알림 수는 따로 세어 알린다.
/// </summary>
public static class PhoneOutbox
{
    public const string Mail = "mail", Login = "login", Net = "net", Info = "info";
    public const int MaxItems = 50;
    public static readonly TimeSpan KeepMail = TimeSpan.FromDays(3), KeepStatus = TimeSpan.FromHours(12);
    /// <summary>이보다 늦게 나가는 알림에는 원래 시각을 적는다.</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(2);

    /// <summary>기한이 지났거나 넘치는 알림을 버린다. 돌려주는 값: 버린 새 메일 알림 수.</summary>
    public static int Prune(List<PhoneItem> list, DateTime now)
    {
        int lost = 0;
        lost += list.Count(i => i.Topic == Mail && now - i.At > KeepMail);
        list.RemoveAll(i => now - i.At > (i.Topic == Mail ? KeepMail : KeepStatus));
        while (list.Count > MaxItems)
        {
            if (list[0].Topic == Mail) lost++;
            list.RemoveAt(0);
        }
        return lost;
    }

    /// <summary>실제로 보낼 글. 늦었으면 원래 시각을 맨 위에 적고, 설정이 더 적은 내용으로 바뀌었으면 '메일 수만' 글로 바꾼다.</summary>
    public static (string Text, bool Html) Render(PhoneItem i, DateTime now, int detailNow)
    {
        bool reduce = i.Detail > detailNow && i.CountText.Length > 0;
        var text = reduce ? i.CountText : i.Text;
        if (now - i.At >= LateAfter)
            text = $"🕒 {PhoneStatus.When(i.At, now)} 알림 (연결 문제로 늦게 보냄)\n{text}";
        return (text, i.Html && !reduce);
    }

    /// <summary>n번째(1부터) 연속 실패 뒤 다시 보낼 때까지 기다릴 시간. 텔레그램이 정한 대기 시간이 더 길면 그것을 따른다.</summary>
    public static TimeSpan Backoff(int streak, Telegram.Fail fail, int retryAfterSec = 0)
    {
        var wait = fail == Telegram.Fail.Config
            ? TimeSpan.FromMinutes(30)   // 봇 토큰·Chat ID 문제는 설정을 고쳐야 풀린다
            : streak switch { <= 1 => TimeSpan.FromSeconds(30), 2 => TimeSpan.FromMinutes(1), 3 => TimeSpan.FromMinutes(2), _ => TimeSpan.FromMinutes(5) };
        var asked = TimeSpan.FromSeconds(Math.Clamp(retryAfterSec, 0, 3600));
        return asked > wait ? asked : wait;
    }
}
