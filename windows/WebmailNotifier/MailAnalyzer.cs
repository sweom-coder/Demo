using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

public enum CheckStatus { Ok, LoginRequired, NotFound, Error, NotConfigured }

/// <summary>Haystack 안에서 한 프레임 텍스트가 차지하는 구간. Path 는 "0", "0.1" 처럼 frames 인덱스 경로.</summary>
public sealed record FrameRange(string Path, string Url, int Start, int End);

/// <summary>웹메일 화면에서 뽑아낸 내용. PwVisible: 보이는 비밀번호 입력칸, PwAny: 숨은 것 포함.</summary>
public sealed record PageSnapshot(string Url, string Title, string Text, bool PwVisible, bool PwAny,
    IReadOnlyList<FrameRange>? Frames = null, string FolderTree = "");

public sealed record CheckResult(CheckStatus Status, int Count, string Message);

/// <summary>FramePath/FrameUrl: 숫자가 들어 있던 프레임(새로고침 대상). 최상위 문서면 빈 값.</summary>
public sealed record Candidate(string Label, string Pattern, int Index, int Count, string FramePath = "", string FrameUrl = "");

/// <summary>
/// 화면 내용에서 안읽은 메일 수를 찾는 순수 로직(WebView2 와 무관, 단위 테스트 대상).
/// </summary>
public static class MailAnalyzer
{
    /// <summary>
    /// 최상위 문서와 같은 출처 프레임들의 텍스트를 프레임별로, 그리고 비밀번호 입력칸 유무를 돌려준다.
    /// 화면을 이동시키지 않는다(공단 웹메일은 최상위 페이지를 벗어나면 강제 로그아웃).
    /// </summary>
    public const string ExtractJs = """
        (function(){
          var t = document.title || '', f = [], pv = false, pa = false;
          function scan(w, path, depth){
            var d;
            try { d = w.document; if (!d) return; } catch (x) { f.push({ p: path, u: '(다른 도메인)', x: '' }); return; }
            try {
              if (w !== window && d.title) t += ' ' + d.title;
              f.push({ p: path, u: w.location.pathname, x: d.body ? (d.body.innerText || '') : '' });
              var a = d.querySelectorAll('input[type=password]');
              for (var i = 0; i < a.length; i++) {
                pa = true;
                var e = a[i], r = e.getBoundingClientRect(), s = (d.defaultView || w).getComputedStyle(e);
                if (r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none') pv = true;
              }
            } catch (x) { }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++)
              scan(w.frames[j], path === '' ? String(j) : path + '.' + j, depth + 1);
          }
          scan(window, '', 0);

          // 메일함 목록 영역: '보낸메일함' 글자에서 위로 올라가되, 메일 목록(크기·날짜·페이지 번호)이
          // 들어가기 직전 단계까지만. 같은 문서에 메일함 목록과 메일 목록이 함께 있는 웹메일 대응.
          var tree = null;
          function findTree(d){
            var bad = /\d+(\.\d+)?\s?(KB|MB)\b|\d{4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|처음\s*이전/i;
            var els = d.querySelectorAll('a,span,li,td,div,p,label,dt,dd');
            var anchor = null;
            for (var i = 0; i < els.length; i++) {
              var t = (els[i].textContent || '').replace(/\s+/g, '');
              if (/^보낸(메일|편지)함\d*$/.test(t)) { anchor = els[i]; break; }
            }
            if (!anchor) return '';
            var best = anchor, cur = anchor.parentElement;
            while (cur && cur !== d.documentElement && cur !== d.body) {
              if (bad.test(cur.innerText || '')) break;
              best = cur; cur = cur.parentElement;
            }
            return best.innerText || '';
          }
          (function walk(w, path, depth){
            if (tree) return;
            try { var x = findTree(w.document); if (x) { tree = { p: path, x: x.substring(0, 20000) }; return; } } catch (e) { }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++)
              walk(w.frames[j], path === '' ? String(j) : path + '.' + j, depth + 1);
          })(window, '', 0);

          var total = 0;
          for (var k = 0; k < f.length; k++) {
            var rem = Math.max(0, 80000 - total);
            if (f[k].x.length > rem) f[k].x = f[k].x.substring(0, rem);
            total += f[k].x.length;
          }
          return { u: location.href, t: t, pv: pv, pa: pa, f: f, tree: tree };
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
                  if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (walk(w.frames[j], depth + 1)) return true;
            } catch (x) { }
            return false;
          }
          return walk(window, 0);
        })()
        """;

    /// <summary>
    /// 웹메일 화면(같은 출처 프레임 포함)의 [로그아웃] 버튼·링크를 찾아 누른다. 눌렀으면 true.
    /// 최신 Chromium 은 unload 이벤트를 실행하지 않아 forceLogout 에 기댈 수 없으므로 서버 로그아웃을 직접 요청한다.
    /// </summary>
    public const string ClickLogoutJs = """
        (function(){
          function label(e){ return ((e.innerText || e.value || e.alt || e.title || '') + '').replace(/[\s\[\]]/g, ''); }
          function find(w, sel, depth){
            try {
              var els = w.document.querySelectorAll(sel);
              for (var i = 0; i < els.length; i++) if (label(els[i]) === '로그아웃') { els[i].click(); return true; }
              if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (find(w.frames[j], sel, depth + 1)) return true;
            } catch (x) { }
            return false;
          }
          return find(window, 'a,button,input[type=button],input[type=submit],input[type=image],img', 0)
              || find(window, 'span,div,li,td', 0);
        })()
        """;

    /// <summary>
    /// 지정한 하위 프레임만 새로고침한다. 최상위 문서는 절대 새로고침하지 않으며(강제 로그아웃 방지),
    /// 프레임이 그 사이 다른 화면으로 바뀌었거나 메일 작성 편집기가 열려 있으면 건드리지 않는다.
    /// </summary>
    public static string BuildReloadFrameJs(string framePath, string expectedPathname) =>
        "(function(p,u){" +
        "if(!p)return false;var w=window,parts=p.split('.');" +
        "for(var i=0;i<parts.length;i++){w=w.frames[+parts[i]];if(!w)return false;}" +
        "if(w===window)return false;" +
        // 그 프레임(하위 포함)에 메일 작성 중인 편집기가 보이면 새로고침하지 않음 — 작성 중인 내용 보호
        "function editing(x,d){try{var doc=x.document;" +
        "if(doc.designMode==='on'||(doc.body&&doc.body.isContentEditable))return true;" +
        "var t=doc.querySelectorAll('textarea,[contenteditable=\"\"],[contenteditable=true]');" +
        "for(var k=0;k<t.length;k++){var r=t[k].getBoundingClientRect();if(r.width>0&&r.height>0)return true;}" +
        "if(d<4)for(var j=0;j<x.frames.length;j++)if(editing(x.frames[j],d+1))return true;" +
        "}catch(e){}return false;}" +
        "try{if(u&&w.location.pathname!==u)return false;if(editing(w,0))return 'editing';w.location.reload();return true;}catch(e){return false;}" +
        "})(" + JsonSerializer.Serialize(framePath) + "," + JsonSerializer.Serialize(expectedPathname) + ")";

    /// <summary>
    /// 복구용(v0.6.4): 멈춘 목록 프레임을 그 프레임의 원래 주소(frame 요소의 src)로 다시 불러온다.
    /// 프레임이 오류 화면이라 안을 읽을 수 없어도(다른 출처) 바깥 문서에서 frame 요소를 바꾸므로 동작한다.
    /// 최상위 페이지는 건드리지 않는다(강제 로그아웃 방지). 읽을 수 있는 프레임에 작성 중 편집기가 있으면 하지 않음('editing').
    /// </summary>
    public static string BuildForceReloadFrameJs(string framePath) =>
        "(function(p){" +
        "if(!p)return 'nopath';var parts=p.split('.'),w=window;" +
        "for(var i=0;i<parts.length-1;i++){w=w.frames[+parts[i]];if(!w)return 'noframe';}" +
        "var idx=+parts[parts.length-1],doc;try{doc=w.document;}catch(e){return 'noaccess';}" +
        "var els=doc.querySelectorAll('frame,iframe'),el=els[idx];if(!el)return 'noframe';" +
        "function editing(x,d){try{var dd=x.document;if(dd.designMode==='on'||(dd.body&&dd.body.isContentEditable))return true;" +
        "var t=dd.querySelectorAll('textarea,[contenteditable=\"\"],[contenteditable=true]');" +
        "for(var k=0;k<t.length;k++){var r=t[k].getBoundingClientRect();if(r.width>120&&r.height>50)return true;}" +
        "if(d<4)for(var j=0;j<x.frames.length;j++)if(editing(x.frames[j],d+1))return true;}catch(e){}return false;}" +
        "try{if(el.contentWindow&&editing(el.contentWindow,0))return 'editing';}catch(e){}" +
        "var src=el.getAttribute('src')||el.src;if(!src)return 'nosrc';" +
        "try{el.src='about:blank';}catch(e){}el.src=src;return 'ok';" +
        "})(" + JsonSerializer.Serialize(framePath) + ")";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// 웹메일 화면에 '사용 중' 신호(마우스 이동·Shift 키)를 보낸다. 같은 출처 프레임 전부에 보낸다.
    /// 웹메일의 유휴 타이머(입력이 없으면 로그아웃)를 초기화하기 위한 것. 클릭·입력은 하지 않는다.
    /// </summary>
    public const string KeepAliveJs = """
        (function(){
          var n = 0;
          function poke(w, d){
            try {
              var doc = w.document;
              doc.dispatchEvent(new w.MouseEvent('mousemove', { bubbles: true, clientX: 2, clientY: 2 }));
              doc.dispatchEvent(new w.KeyboardEvent('keydown', { bubbles: true, key: 'Shift', code: 'ShiftLeft' }));
              doc.dispatchEvent(new w.KeyboardEvent('keyup', { bubbles: true, key: 'Shift', code: 'ShiftLeft' }));
              w.dispatchEvent(new w.MouseEvent('mousemove', { bubbles: true }));
              n++;
              if (d < 4) for (var j = 0; j < w.frames.length; j++) poke(w.frames[j], d + 1);
            } catch (e) { }
          }
          poke(window, 0);
          return n;
        })()
        """;

    private static readonly HashSet<string> NonFolderLines = new(StringComparer.OrdinalIgnoreCase)
    {
        "메일쓰기", "내게쓰기", "메일쓰기 내게쓰기", "골라보기", "골라보 기", "골라보", "수신확인", "✔수신확인", "내 메일함", "공유폴더",
        "사용자 검색", "환경설정", "도움말", "FAQ", "웹메일", "주소록", "웹폴더", "로그아웃",
    };

    /// <summary>
    /// 지금 화면의 메일 목록이 받은메일함인지(목록 머리글 "받은메일함 33/1077통" 꼴).
    /// 다른 메일함을 보고 있을 때 그 목록을 새 메일로 오인하지 않기 위함.
    /// </summary>
    public static bool InboxListShown(PageSnapshot page) =>
        Regex.IsMatch(Haystack(page), @"받은\s*(메일|편지)함\s*\d*\s*/\s*[\d,]+\s*통", RegexOptions.None, RegexTimeout);

    private static readonly Regex ListHeader = new(@"(?m)^[^\S\n]*([^\n/]{1,40}?)[^\S\n]*\d*[^\S\n]*/[^\S\n]*[\d,]+[^\S\n]*통", RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>
    /// 지금 목록 머리글("업체 3 / 120통")이 그 메일함인지. 머리글을 못 찾으면 null.
    /// 메일함 이름 앞 번호("3 업체")는 떼고 비교한다.
    /// </summary>
    public static bool? FolderListShown(PageSnapshot page, string folderName)
    {
        static string Norm(string s) => Regex.Replace(Regex.Replace(s, @"\s+", ""), @"^\d{1,2}[.)]?", "");
        var want = Norm(folderName);
        if (want.Length == 0) return null;
        var names = ListHeader.Matches(Haystack(page)).Select(m => Regex.Replace(m.Groups[1].Value, @"\s+", ""))
            .Where(x => x.Length > 0).ToList();
        if (names.Count == 0) return null;
        return names.Any(n => n == want || n.EndsWith(want, StringComparison.Ordinal));
    }

    /// <summary>웹메일의 메일함 화면인지(메일함 영역이 보이거나 받은/보낸 메일함 글자가 있음).</summary>
    public static bool LooksLikeWebmail(PageSnapshot page) =>
        !string.IsNullOrWhiteSpace(page.FolderTree) ||
        Regex.IsMatch(Haystack(page), @"(받은|보낸)\s*(메일|편지)함", RegexOptions.None, RegexTimeout);

    private static readonly Regex SessionEndedRe = new(
        @"세션.{0,12}(만료|종료|끊)|중복\s*로그인|다른\s*(곳|장소|PC|컴퓨터|브라우저|기기).{0,20}(로그인|접속)|" +
        @"다시\s*로그인|로그인\s*(이|을|후|하여|해)\s*(필요|이용|주십시오|주세요|하십시오)|접속이\s*(종료|끊)|로그아웃\s*(되었|됐|처리)|" +
        @"(?i:session\s*(expired|timeout)|login\s*required)",
        RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>
    /// 웹메일 화면이 아닌 화면 글자가 '세션이 끝났다'는 안내인지(v0.6.8). 그렇다면 목록 프레임을 다시 불러와도 소용없으므로
    /// 바로 첫 화면(로그인 화면)으로 돌아가 다시 로그인을 알린다.
    /// </summary>
    public static bool LooksSessionEnded(PageSnapshot page) =>
        !LooksLikeWebmail(page) && SessionEndedRe.IsMatch(Haystack(page));

    /// <summary>
    /// 웹메일 화면이 아닐 때 화면 글자 앞부분(끊김 기록·점검 창용). 메일 목록 화면이면 메일 내용이 섞일 수 있어 빈 값.
    /// </summary>
    public static string ScreenSnippet(PageSnapshot page, int max = 100)
    {
        if (LooksLikeWebmail(page)) return "";
        var t = Regex.Replace(Haystack(page), @"\s+", " ").Trim();
        t = Regex.Replace(t, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "(주소)");
        return t.Length <= max ? t : t[..max] + "…";
    }

    /// <summary>메일함 목록 영역의 텍스트. 화면에서 잘라낸 영역(FolderTree)이 있으면 그것, 없으면 '보낸메일함'이 있는 프레임.</summary>
    public static string FolderScope(PageSnapshot page)
    {
        if (!string.IsNullOrWhiteSpace(page.FolderTree)) return page.FolderTree;
        var hay = Haystack(page);
        var tree = page.Frames?.FirstOrDefault(f =>
            Regex.IsMatch(hay[f.Start..Math.Min(f.End, hay.Length)], @"보낸\s*(메일|편지)함", RegexOptions.None, RegexTimeout));
        return tree is null ? page.Text : hay[tree.Start..Math.Min(tree.End, hay.Length)];
    }

    /// <summary>메일함이 아닌 줄: 메일 크기·날짜·메일주소·페이지 번호·"…삭제"·"…님"·골라보기·메일함 관리 버튼 등.</summary>
    public static bool IsNoiseLine(string line)
    {
        var t = line.Trim();
        return Regex.IsMatch(t,
            @"^\d+(\.\d+)?\s?(B|KB|MB|GB)$" +                         // 116.82KB
            @"|^\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}" +                    // 2026/11/12 15:
            @"|@|<|>" +                                               // 메일주소
            @"|처음\s*이전|다음\s*마지막" +                           // 페이지 번호
            @"|\s삭제$" +                                             // 목록의 '… 삭제' 버튼
            @"|님$" +                                                 // 사용자 이름
            @"|메일함\s*(관리|추가)" +
            @"|^(중요|안\s*읽은|읽은|첨부|내게\s*쓴|보낸\s*사람)\s*메일" + // 골라보기
            @"|^새창\s*쓰기$|^기본\s*메일$" +
            @"|메일\s*쓰기|내게\s*쓰기|^골라\s*보\s*기" +
            @"|\s비우기$|사용량\s*보기",                               // '휴지통 비우기'·'메일함별 사용량 보기'(v0.6.8)
            RegexOptions.IgnoreCase, RegexTimeout);
    }

    /// <summary>
    /// 메일함 목록 프레임(‘보낸메일함’이 있는 프레임)에서 메일함 이름과 안읽은 수를 뽑는다.
    /// "- 1 국토부", "받은메일함 33", 숫자가 다음 줄에 따로 있는 배지 형태를 모두 처리.
    /// </summary>
    public static List<(string Name, int Count)> ListFolders(PageSnapshot page)
    {
        var text = FolderScope(page);
        if (string.IsNullOrWhiteSpace(page.FolderTree))
        {
            // 영역을 못 잘라낸 경우: 상단 메뉴를 건너뛰고 '받은메일함'부터 읽는다
            var m0 = Regex.Match(text, @"(^|\n)[^\S\n]*받은\s*(메일|편지)함", RegexOptions.None, RegexTimeout);
            if (m0.Success) text = text[m0.Index..];
        }
        var result = new List<(string Name, int Count)>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '·', '•', '▶', '▷', '+', '└', '├', ' ', '\t');
            if (line.Length == 0) continue;
            // 숫자만 있는 줄 = 바로 앞 메일함의 배지
            if (Regex.IsMatch(line, @"^\(?\d{1,5}\)?$"))
            {
                if (result.Count > 0 && result[^1].Count == 0)
                    result[^1] = (result[^1].Name, int.Parse(line.Trim('(', ')')));
                continue;
            }
            if (line.Length > 30 || line.Contains('|') || line.Contains("GB") || line.Contains('%') ||
                line.Contains("Copyright", StringComparison.OrdinalIgnoreCase) || IsNoiseLine(line)) continue;

            int count = 0;
            var m = Regex.Match(line, @"^(.*?\S)\s*\(?(\d{1,5})\)?$");
            var name = line;
            if (m.Success && !Regex.IsMatch(m.Groups[1].Value, @"^\d+$"))
            {
                name = m.Groups[1].Value.Trim();
                count = int.Parse(m.Groups[2].Value);
            }
            name = Regex.Replace(name, @"\s*✔?\s*수신\s*확인$", "");   // '보낸메일함 ✔수신확인'
            name = Regex.Replace(name, @"\s+", " ").Trim();
            if (name.Length < 2 || NonFolderLines.Contains(name) || NonFolderLines.Contains(name.Replace(" ", "")) || IsNoiseLine(name)) continue;
            if (result.Any(r => r.Name == name)) continue;
            result.Add((name, count));
        }
        return result;
    }

    /// <summary>
    /// 키워드(메일함 이름) 뒤의 안읽은 메일 수 패턴.
    /// ① 같은 줄에서 최대 10자 안에 나오는 숫자(뒤에 숫자·/·.·: 가 붙으면 제외 — "33/1077통", 날짜 방지)
    /// ② 바로 다음 줄에 숫자만 단독으로 있는 경우(배지 형태).
    /// 다음 줄이 "- 2 KAIA" 처럼 다른 메일함이면 그 번호를 잡지 않는다.
    /// </summary>
    public static string CountPatternFor(string keywordRegex) =>
        keywordRegex +
        @"(?:[^\d\n]{0,10}?(\d{1,5})\)?(?![\d./:])|[^\S\n]*\n[^\S\n]*\(?(\d{1,5})\)?[^\S\n]*(?=\n|$))";

    /// <summary>메일함 이름(예: "국토부", "CSMS 심사 관련")을 정규식으로. 띄어쓰기 차이는 무시.</summary>
    public static string FolderPattern(string folderName) => CountPatternFor(FolderNamePattern(folderName));

    /// <summary>"CSMS 심사관련" → 글자 사이 공백 유무를 무시하는 정규식.</summary>
    public static string FolderNamePattern(string folderName) =>
        string.Join(@"\s*", folderName.Where(c => !char.IsWhiteSpace(c)).Select(c => Regex.Escape(c.ToString())));

    /// <summary>
    /// 메일함 안읽은 수. framePath 가 있으면 그 프레임(메일함 목록) 안에서만 찾는다(메일 제목과 혼동 방지).
    /// 메일함 이름은 보이는데 숫자가 없으면 0, 이름 자체가 안 보이면 null.
    /// </summary>
    public static int? ExtractFolderCount(PageSnapshot page, string folderName, string framePath)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return null;
        var hay = Haystack(page);
        string scope;
        if (!string.IsNullOrWhiteSpace(page.FolderTree))
            scope = page.FolderTree;
        else if (!string.IsNullOrEmpty(framePath))
        {
            var fr = page.Frames?.FirstOrDefault(f => f.Path == framePath);
            if (fr is null) return null;
            scope = hay[fr.Start..Math.Min(fr.End, hay.Length)];
        }
        else
        {
            // 프레임 지정이 없으면 메일함 목록(‘보낸메일함’이 있는 프레임)에서만 찾는다
            var tree = page.Frames?.FirstOrDefault(f =>
                Regex.IsMatch(hay[f.Start..Math.Min(f.End, hay.Length)], @"보낸\s*(메일|편지)함", RegexOptions.None, RegexTimeout));
            scope = tree is null ? hay : hay[tree.Start..Math.Min(tree.End, hay.Length)];
        }

        try
        {
            var m = new Regex(FolderPattern(folderName), RegexOptions.None, RegexTimeout).Match(scope);
            if (m.Success) return FirstNumber(m);
            return Regex.IsMatch(scope, FolderNamePattern(folderName), RegexOptions.None, RegexTimeout) ? 0 : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static int? FirstNumber(Match m)
    {
        for (int i = 1; i < m.Groups.Count; i++)
            if (m.Groups[i].Success && int.TryParse(m.Groups[i].Value, out var n)) return n;
        var digits = new string(m.Value.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var d) ? d : null;
    }

    public static PageSnapshot ParseScriptResult(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "null")
            throw new InvalidOperationException("페이지 내용을 읽지 못했습니다.");
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        static string Str(JsonElement e, string k) =>
            e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        var title = Str(r, "t");
        int baseOffset = title.Length + 1; // Haystack = Title + "\n" + Text
        var sb = new StringBuilder();
        var ranges = new List<FrameRange>();
        if (r.TryGetProperty("f", out var frames) && frames.ValueKind == JsonValueKind.Array)
        {
            foreach (var fr in frames.EnumerateArray())
            {
                sb.Append('\n');
                int start = baseOffset + sb.Length;
                sb.Append(Str(fr, "x"));
                ranges.Add(new FrameRange(Str(fr, "p"), Str(fr, "u"), start, baseOffset + sb.Length));
            }
        }
        else
        {
            sb.Append('\n').Append(Str(r, "b"));
        }
        var folderTree = r.TryGetProperty("tree", out var tr) && tr.ValueKind == JsonValueKind.Object ? Str(tr, "x") : "";
        return new PageSnapshot(Str(r, "u"), title, sb.ToString(), B("pv"), B("pa"), ranges, folderTree);
    }

    public static string Haystack(PageSnapshot p) => p.Title + "\n" + p.Text;

    public static FrameRange? FrameAt(PageSnapshot p, int haystackIndex) =>
        p.Frames?.FirstOrDefault(f => haystackIndex >= f.Start && haystackIndex < Math.Max(f.End, f.Start + 1));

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
            return m is null ? null : FirstNumber(m);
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

        // 연결 오류 화면 등 웹메일 화면이 아니면 '0통'으로 보지 않는다(잘못된 새 메일 알림 방지)
        if (!LooksLikeWebmail(page))
            return new CheckResult(CheckStatus.Error, -1, "웹메일 화면을 읽지 못했습니다(연결 끊김 등).");

        if (string.IsNullOrWhiteSpace(s.CountRegex))
            return new CheckResult(CheckStatus.NotFound, -1,
                "알림 기준이 없습니다. 받은메일함 화면에서 [설정] → 고급 → [알림 기준 찾기]를 실행하세요.");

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

        Candidate Make(string label, string pattern, int index, int count, int pos)
        {
            var fr = FrameAt(page, pos);
            var where = fr is null || fr.Path == "" ? "" : $"   [프레임 {fr.Path}: {fr.Url}]";
            return new Candidate(label + where, pattern, index, count, fr?.Path ?? "", fr?.Url ?? "");
        }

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
            var pattern = CountPatternFor(kw);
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
                    result.Add(Make(label, pattern, i, FirstNumber(m) ?? 0, m.Index));
                }
                i++;
            }
        }
        return result;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
