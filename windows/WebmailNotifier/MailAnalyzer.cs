using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

public enum CheckStatus { Ok, LoginRequired, NotFound, Error, NotConfigured }

/// <summary>웹메일 화면에서 뽑아낸 내용. PwVisible: 보이는 비밀번호 입력칸, PwAny: 숨은 것 포함.</summary>
public sealed record PageSnapshot(string Url, string Title, string Text, bool PwVisible, bool PwAny);

public sealed record CheckResult(CheckStatus Status, int Count, string Message);

public sealed record Candidate(string Label, string Pattern, int Index, int Count);

/// <summary>
/// 화면 내용에서 안읽은 메일 수를 찾는 순수 로직(WebView2 와 무관, 단위 테스트 대상).
/// </summary>
public static class MailAnalyzer
{
    /// <summary>
    /// 페이지(같은 출처 프레임 포함)의 제목·본문 텍스트와 비밀번호 입력칸 유무를 객체로 돌려준다.
    /// ExecuteScriptAsync 결과는 이 객체의 JSON 문자열이다.
    /// </summary>
    public const string ExtractJs = """
        (function(){
          var t = document.title || '', b = '', pv = false, pa = false;
          function scan(w, depth){
            try {
              var d = w.document; if (!d) return;
              if (w !== window && d.title) t += ' ' + d.title;
              if (d.body) b += '\n' + (d.body.innerText || '');
              var a = d.querySelectorAll('input[type=password]');
              for (var i = 0; i < a.length; i++) {
                pa = true;
                var e = a[i], r = e.getBoundingClientRect(), s = (d.defaultView || w).getComputedStyle(e);
                if (r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none') pv = true;
              }
              if (depth < 3) for (var j = 0; j < w.frames.length; j++) scan(w.frames[j], depth + 1);
            } catch (x) { }
          }
          scan(window, 0);
          return { u: location.href, t: t, b: b.substring(0, 60000), pv: pv, pa: pa };
        })()
        """;

    /// <summary>비밀번호 칸이 보이는지만 빠르게 확인(로그인 성공 감지용).</summary>
    public const string PasswordVisibleJs = """
        (function(){
          function vis(d){
            var a = d.querySelectorAll('input[type=password]');
            for (var i = 0; i < a.length; i++) {
              var e = a[i], r = e.getBoundingClientRect(), s = (d.defaultView || window).getComputedStyle(e);
              if (r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none') return true;
            }
            return false;
          }
          function walk(w, depth){
            try { if (vis(w.document)) return true;
                  if (depth < 3) for (var j = 0; j < w.frames.length; j++) if (walk(w.frames[j], depth + 1)) return true;
            } catch (x) { }
            return false;
          }
          return walk(window, 0);
        })()
        """;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    public static PageSnapshot ParseScriptResult(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "null")
            throw new InvalidOperationException("페이지 내용을 읽지 못했습니다.");
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        return new PageSnapshot(S("u"), S("t"), S("b"), B("pv"), B("pa"));
    }

    public static string Haystack(PageSnapshot p) => p.Title + "\n" + p.Text;

    public static bool IsValidPattern(string pattern, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        try { _ = new Regex(pattern, RegexOptions.None, RegexTimeout); return true; }
        catch (ArgumentException e) { error = e.Message; return false; }
    }

    public static int? ExtractCount(PageSnapshot page, string pattern, int index)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        try
        {
            var re = new Regex(pattern, RegexOptions.None, RegexTimeout);
            var m = re.Matches(Haystack(page)).ElementAtOrDefault(Math.Max(0, index));
            if (m is null) return null;
            var g = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
            var digits = new string(g.Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out var n) ? n : null;
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    public static CheckResult Analyze(PageSnapshot page, AppSettings s)
    {
        var kw = s.LoginUrlKeyword.Trim();
        if (page.PwVisible || (kw.Length > 0 && page.Url.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            return new CheckResult(CheckStatus.LoginRequired, -1, "로그인이 필요합니다.");

        var count = ExtractCount(page, s.CountRegex, s.CountIndex);
        if (count is { } n)
            return new CheckResult(CheckStatus.Ok, n, $"안읽은 메일 {n}통");

        if (page.PwAny)
            return new CheckResult(CheckStatus.LoginRequired, -1, "로그인이 필요합니다.");

        if (string.IsNullOrWhiteSpace(s.CountRegex))
            return new CheckResult(CheckStatus.NotFound, -1,
                "알림 기준이 없습니다. 받은편지함 화면에서 [알림 기준 찾기]를 실행하세요.");

        if (s.MissingAsZero)
            return new CheckResult(CheckStatus.Ok, 0, "안읽은 메일 0통 (숫자 표시 없음)");

        return new CheckResult(CheckStatus.NotFound, -1, "화면에서 안읽은 메일 수를 찾지 못했습니다.");
    }

    private static readonly string[] Keywords =
    {
        @"안\s*읽은\s*메일", @"안\s*읽은", @"읽지\s*않은", @"받은\s*편지함", @"받은\s*메일함",
        @"새\s*메일", @"새\s*편지", @"미확인", @"미열람", @"(?i:unread)", @"(?i:inbox)",
    };

    /// <summary>현재 화면에서 '안읽은 메일 수'로 쓸 만한 후보를 찾는다.</summary>
    public static List<Candidate> FindCandidates(PageSnapshot page)
    {
        var hay = Haystack(page);
        var result = new List<Candidate>();
        var seenPos = new HashSet<int>();

        // 1) 창 제목의 (숫자) — 예: "받은편지함 (3) - 웹메일"
        const string titlePattern = @"\((\d{1,5})\)";
        var tm = Regex.Match(page.Title, titlePattern, RegexOptions.None, RegexTimeout);
        if (tm.Success)
        {
            result.Add(new Candidate($"창 제목: {Shorten(page.Title, 50)}", titlePattern, 0, int.Parse(tm.Groups[1].Value)));
            seenPos.Add(tm.Index);
        }

        // 2) 키워드 바로 뒤의 숫자 — 예: "받은편지함 12", "안읽은 메일 3"
        foreach (var kw in Keywords)
        {
            // 같은 줄(최대 10자 사이) 또는 바로 다음 줄 앞부분(배지 형태)의 숫자만 인정
            var pattern = kw + @"[^\d\n]{0,10}?(?:\n[^\d\n]{0,4}?)?(\d{1,5})";
            Regex re;
            try { re = new Regex(pattern, RegexOptions.None, RegexTimeout); }
            catch (ArgumentException) { continue; }

            int i = 0;
            foreach (Match m in re.Matches(hay))
            {
                if (i >= 5) break;
                if (seenPos.Add(m.Index))
                {
                    var label = Regex.Replace(m.Value, @"\s+", " ").Trim();
                    result.Add(new Candidate(label, pattern, i, int.Parse(m.Groups[1].Value)));
                }
                i++;
            }
        }
        return result;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
