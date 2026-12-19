namespace WebmailNotifier;

/// <summary>
/// 세션 끊김 주기(v0.6.8). 로그인이 끝난 기록(SessionEnd)을 모아, 웹메일 서버가 로그아웃시킨 때가
/// '로그인 뒤 거의 같은 시간'인지 보고, 그렇다면 다음 끊김을 미리 알린다. 순수 계산만(시험용으로 분리).
/// </summary>
public static class SessionStats
{
    public const int MaxHistory = 40;
    public const int MinSamples = 3;
    public const string Server = "서버", Stuck = "화면멈춤", Engine = "엔진", MaxTime = "최대시간", Manual = "직접";

    public sealed record Result(
        int ServerCount, int StuckCount, int EngineCount,
        double? MedianMin, double? MinMin, double? MaxMin,
        bool Regular, double? WarnAtMin, int IdleDrops, string Summary);

    public static List<SessionEnd> Add(List<SessionEnd> history, SessionEnd e)
    {
        var list = history.Append(e).OrderBy(x => x.At).ToList();
        return list.Count > MaxHistory ? list.Skip(list.Count - MaxHistory).ToList() : list;
    }

    /// <summary>
    /// 최근 기록(기본 30일)을 본다. 서버 로그아웃 3번 이상이고 '살아 있던 시간'이 서로 가까우면(폭 30분 또는 중앙값의 15% 이내)
    /// 일정한 끊김으로 보고, 가장 이른 값보다 leadMin 분 앞을 미리 알림 시점으로 준다.
    /// </summary>
    public static Result Analyze(IEnumerable<SessionEnd> history, DateTime now, double idleLimitMin = 10, int leadMin = 10, int days = 30)
    {
        var recent = history.Where(h => now - h.At <= TimeSpan.FromDays(days)).ToList();
        var server = recent.Where(h => h.Kind == Server && h.AliveMin >= 5).OrderBy(h => h.At).ToList();
        int stuck = recent.Count(h => h.Kind == Stuck), engine = recent.Count(h => h.Kind == Engine);
        int idleDrops = server.Count(h => h.KeepAlivePaused || h.IdleMin >= idleLimitMin);
        if (server.Count < MinSamples)
            return new Result(server.Count, stuck, engine, null, null, null, false, null, idleDrops,
                $"웹메일 서버 로그아웃 기록 {server.Count}번(30일) — {MinSamples}번 이상 모이면 끊기는 주기를 계산합니다." + Extra(stuck, engine));

        var last = server.TakeLast(6).Select(h => h.AliveMin).OrderBy(x => x).ToList();
        double med = Median(last), lo = last[0], hi = last[^1];
        bool regular = hi - lo <= Math.Max(30, med * 0.15);
        double? warnAt = regular ? Math.Max(5, lo - leadMin) : null;
        var text = regular
            ? $"웹메일 서버 로그아웃 {server.Count}번(30일): 로그인 뒤 보통 {Hm(med)}쯤 끊깁니다(최근 {last.Count}번 {Hm(lo)}~{Hm(hi)}). " +
              $"로그인 {Hm(warnAt!.Value)}째에 미리 알립니다."
            : $"웹메일 서버 로그아웃 {server.Count}번(30일): 로그인 뒤 {Hm(lo)}~{Hm(hi)}로 들쭉날쭉합니다(가운데 {Hm(med)}). " +
              "정해진 시간보다는 쓰지 않은 시간(유휴)이나 서버 사정으로 끊기는 것으로 보여 미리 알림은 하지 않습니다.";
        if (idleDrops > 0)
            text += $" 그중 {idleDrops}번은 PC를 쓰지 않던 때였습니다.";
        return new Result(server.Count, stuck, engine, med, lo, hi, regular, warnAt, idleDrops, text + Extra(stuck, engine));
    }

    private static string Extra(int stuck, int engine) =>
        (stuck > 0 ? $" 화면이 멈춰 알리미가 다시 접속한 것 {stuck}번." : "") +
        (engine > 0 ? $" 브라우저 엔진 오류로 다시 시작 {engine}번." : "");

    public static double Median(IReadOnlyList<double> sorted) =>
        sorted.Count == 0 ? 0 : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    public static string Hm(double minutes)
    {
        var m = (int)Math.Round(minutes);
        return m >= 60 ? $"{m / 60}시간 {m % 60}분" : $"{m}분";
    }

    /// <summary>미리 알림을 낼 때인지(이번 로그인에 아직 안 냈고, 로그인 뒤 warnAt 분을 지났고, 예상 끊김(가장 이른 값)을 아직 넘지 않음).</summary>
    public static bool ShouldWarn(Result r, DateTime? loginAt, DateTime? warnedFor, DateTime now)
    {
        if (!r.Regular || r.WarnAtMin is not { } w || r.MinMin is not { } lo || loginAt is not { } l) return false;
        if (warnedFor == l) return false;
        var age = (now - l).TotalMinutes;
        return age >= w && age < lo + 5;
    }

    /// <summary>예상 끊김 3분 전부터 끊김 예상 시점까지 한 번 새로 고칠 때인지.</summary>
    public static bool InRefreshWindow(Result r, DateTime? loginAt, DateTime now)
    {
        if (!r.Regular || r.MinMin is not { } lo || loginAt is not { } l) return false;
        var age = (now - l).TotalMinutes;
        return age >= lo - 3 && age < lo + 1;
    }
}
