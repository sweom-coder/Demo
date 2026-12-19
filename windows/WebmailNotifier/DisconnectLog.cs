using System.Text;

namespace WebmailNotifier;

/// <summary>
/// 끊김 기록(v0.6.4): 웹메일 화면을 못 읽은 때, 자동 복구 단계와 결과, 브라우저 엔진 오류를 남긴다.
/// %LOCALAPPDATA%\WebmailNotifier\끊김기록.txt, 최근 500줄. 메일 내용(보낸 사람·제목)은 적지 않는다.
/// </summary>
public static class DisconnectLog
{
    public const int MaxLines = 500;
    public static string FilePath => Path.Combine(AppSettings.Dir, "끊김기록.txt");

    public static void Add(string text, DateTime? at = null) => AddTo(FilePath, text, at ?? DateTime.Now);

    public static void AddTo(string file, string text, DateTime at)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var line = $"{at:yyyy-MM-dd HH:mm:ss}  {text.Replace('\r', ' ').Replace('\n', ' ')}";
            var lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8).ToList() : new List<string>();
            lines.Add(line);
            if (lines.Count > MaxLines) lines = lines.Skip(lines.Count - MaxLines).ToList();
            File.WriteAllLines(file, lines, new UTF8Encoding(true));
        }
        catch { /* 기록 실패는 무시 */ }
    }

    public static string ReadRecent(int n = 60)
    {
        try
        {
            if (!File.Exists(FilePath)) return "(아직 기록이 없습니다)";
            var lines = File.ReadAllLines(FilePath, Encoding.UTF8);
            return string.Join("\r\n", lines.Skip(Math.Max(0, lines.Length - n)));
        }
        catch (Exception ex) { return "기록을 읽지 못했습니다: " + ex.Message; }
    }
}

/// <summary>웹메일 화면을 못 읽을 때의 자동 복구 단계(순수 판단 — 시험용으로 분리).</summary>
public static class Recovery
{
    public enum Step { None, ReloadFrame, ReconnectHome }

    /// <summary>
    /// 연속 실패 횟수로 할 일을 정한다. 1·2번째: 목록 프레임만 다시 불러옴(로그인 유지).
    /// 3번째(이후 3의 배수): 첫 화면으로 다시 접속(다시 로그인 필요). 수동 확인은 프레임 다시 불러오기만.
    /// 최상위 페이지가 연결 오류로 안 열린 상태(topNavFailed)는 기존 재접속(1분 간격)에 맡긴다.
    /// </summary>
    public static Step Decide(int errorStreak, bool manual, bool topNavFailed)
    {
        if (errorStreak <= 0 || topNavFailed) return Step.None;
        if (manual) return Step.ReloadFrame;
        return errorStreak % 3 == 0 ? Step.ReconnectHome : Step.ReloadFrame;
    }

    /// <summary>복구 단계 뒤 다음 확인까지 기다릴 시간(프레임 재로드 뒤엔 1분 만에 다시 확인).</summary>
    public static TimeSpan NextCheckDelay(Step step, int intervalMin) =>
        step == Step.ReloadFrame ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(Math.Max(1, intervalMin));
}
