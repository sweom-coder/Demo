using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>메일 목록의 한 줄(보낸 사람·제목·날짜). Unread: 굵게 표시 등 안읽음으로 보이는지.</summary>
public sealed record MailRow(string Sender, string Subject, string Date, bool Unread, string Size = "")
{
    /// <summary>
    /// 같은 메일인지 가리는 열쇠. 날짜 대신 시:분만 쓴다 — 오늘 온 메일이 "09:35"로 보이다가
    /// 다음 날 "2026/12/02 09:35"로 바뀌어도 같은 메일로 보기 위함(시각이 없으면 날짜 전체).
    /// </summary>
    public string Key => $"{TimeOf(Date)}|{Sender}|{Subject}";

    private static string TimeOf(string date)
    {
        var m = System.Text.RegularExpressions.Regex.Match(date, @"(오전|오후|AM|PM)?\s*(\d{1,2}):(\d{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return date;
        int h = int.Parse(m.Groups[2].Value);
        var ap = m.Groups[1].Value.ToUpperInvariant();
        if ((ap == "오후" || ap == "PM") && h < 12) h += 12;
        if ((ap == "오전" || ap == "AM") && h == 12) h = 0;
        return $"{h:00}:{m.Groups[3].Value}";
    }
}

/// <summary>
/// 화면의 메일 목록에서 보낸 사람·제목을 읽는다. 메일을 열거나 읽음 처리하지 않고, 이미 화면에 보이는 글자만 읽는다.
/// </summary>
public static class MailList
{
    /// <summary>
    /// 크기(KB·MB)와 날짜·시각이 함께 있는 가장 작은 요소를 메일 한 줄로 보고,
    /// 칸(td 등)별 글자와 안읽음 표시(굵은 글씨·class 이름)를 돌려준다. 같은 출처 프레임 포함, 최대 40줄.
    /// · 표(tr)·목록(li)·div 어느 구조든 찾는다(메일함 목록이 li 이고 메일 목록이 div 인 화면 대응).
    /// · 날짜는 "2026/12/02 09:35", "12/02 09:35", "26.12.02", "09:35"(오늘 온 메일) 꼴을 모두 받는다.
    /// · 먼저 textContent 로 걸러서(빠름) 후보만 innerText 를 읽는다.
    /// </summary>
    public const string ReadRowsJs = """
        (function(){
          var dateRe = /\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}|\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|(^|[^\d:])\d{1,2}:\d{2}(?![\d:]\d)/;
          var sizeRe = /\d+(\.\d+)?\s?(B|KB|MB|GB)\b/i;
          var looseRe = /\d:\d{2}|\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}/;   // textContent 는 칸 사이 공백이 없어 느슨하게
          var rows = [];
          function maybeRow(t){ return !!t && t.length < 2000 && sizeRe.test(t) && looseRe.test(t); }
          function isRow(t){ return !!t && t.length < 2000 && sizeRe.test(t) && dateRe.test(t); }
          function shown(el){ try { return el.getClientRects().length > 0; } catch (x) { return true; } }
          function scan(w, depth){
            var doc; try { doc = w.document; if (!doc || !doc.body) return; } catch (e) { return; }
            var all = doc.body.getElementsByTagName('*');
            for (var i = 0; i < all.length && rows.length < 40; i++) {
              var e = all[i], tag = e.tagName;
              if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'OPTION' || tag === 'SELECT') continue;
              if (!maybeRow(e.textContent || '') || !shown(e)) continue;
              // 더 작은 자식 요소에 한 줄이 통째로 들어 있으면 그 자식을 쓴다
              var inner = false;
              for (var c = 0; c < e.children.length; c++) if (maybeRow(e.children[c].textContent || '') && shown(e.children[c])) { inner = true; break; }
              if (inner) continue;
              var cells = [];
              var tds = e.querySelectorAll('td,th,[role=cell],[role=gridcell]');
              if (tds.length >= 3) {
                for (var k = 0; k < tds.length; k++) { var x = (tds[k].innerText || '').trim(); if (x) cells.push(x); }
              } else {
                // div·span 구조: 바로 아래 요소들을 칸으로(인라인 요소는 innerText 에서 칸 구분이 사라짐)
                for (var k2 = 0; k2 < e.children.length; k2++) { var ch = e.children[k2]; if (!shown(ch)) continue; var y = (ch.innerText || '').trim(); if (y) cells.push(y); }
                if (cells.length < 4) {
                  // 칸이 모자라면 화면에 보이는 글자 조각(텍스트 노드) 단위로
                  cells = [];
                  var tw = doc.createTreeWalker(e, 4, null), tn;
                  while ((tn = tw.nextNode()) && cells.length < 30) {
                    var tx = (tn.nodeValue || '').trim(), pe = tn.parentElement;
                    if (tx && pe && shown(pe)) cells.push(tx);
                  }
                }
              }
              var t = e.innerText || '';
              if (!isRow(t) && !isRow(cells.join('\t'))) continue;   // 화면에 안 보이는 글자뿐인 요소 제외
              if (cells.length < 3) cells = [];
              // 안읽음 표시는 이 줄만 감싸는 바깥 요소(예: <div class="row unread"><a>…</a></div>)에 붙어 있을 수 있다
              var box = e, own = (e.textContent || '').trim();
              while (box.parentElement && box.parentElement !== doc.body && (box.parentElement.textContent || '').trim().length <= own.length + 15) box = box.parentElement;
              var cls = '';
              for (var up = box, n2 = 0; up && n2 < 8; up = up.parentElement, n2++) { cls += ' ' + (typeof up.className === 'string' ? up.className : ''); if (up === e) break; }
              cls += ' ' + Array.prototype.map.call(e.querySelectorAll('[class]'), function(n){ return typeof n.className === 'string' ? n.className : ''; }).join(' ');
              var fw = 400; try { fw = parseInt((w.getComputedStyle(e).fontWeight || '400'), 10); } catch (x2) { }
              var bold = fw >= 600 || !!e.querySelector('b,strong');
              if (!bold) { var s = e.querySelectorAll('td,span,a,div'); for (var m = 0; m < s.length && m < 30; m++) { try { if (parseInt(w.getComputedStyle(s[m]).fontWeight, 10) >= 600) { bold = true; break; } } catch (x3) { } } }
              rows.push({ t: t, c: cells, u: bold || /unread|unseen|noread|not_?read|new_?mail|\bnew\b/i.test(cls) });
            }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) scan(w.frames[j], depth + 1);
          }
          scan(window, 0);
          return rows;
        })()
        """;

    // 날짜 칸: "2026/12/02 09:35", "26.12.02 09:35", "12/02 09:35", "2026-12-02", "09:35", "오후 3:05"
    private const string DateCore =
        @"(?:\d{2,4}[/.\-]\d{1,2}[/.\-]\d{1,2}\.?(?:\s*\(?[월화수목금토일]\)?)?(?:\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)?" +
        @"|\d{1,2}[/.\-]\d{1,2}\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?" +
        @"|(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)";
    /// <summary>칸 전체가 날짜·시각인 경우(제목 속 "14:00 회의" 같은 글자와 구분).</summary>
    private static readonly Regex DateCellRe = new(@"^" + DateCore + @"$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    /// <summary>칸 안 어딘가에 연-월-일 + 시:분이 있는 경우(칸이 합쳐진 화면).</summary>
    private static readonly Regex DateInRe = new(@"\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}\s+\d{1,2}:\d{2}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex SizeRe = new(@"^\d+(\.\d+)?\s?(B|KB|MB|GB)$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    public static List<MailRow> Parse(string json)
    {
        var list = new List<MailRow>();
        if (string.IsNullOrWhiteSpace(json) || json == "null") return list;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            var text = r.TryGetProperty("t", out var t) ? t.GetString() ?? "" : "";
            var cells = r.TryGetProperty("c", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                : new List<string>();
            bool unread = r.TryGetProperty("u", out var u) && u.ValueKind == JsonValueKind.True;
            var row = ParseRow(text, cells, unread);
            if (row is not null) list.Add(row);
        }
        return list;
    }

    /// <summary>칸 목록(없으면 줄바꿈·탭으로 나눈 글자)에서 날짜 바로 앞 칸을 제목, 그 앞 칸을 보낸 사람으로 본다.</summary>
    public static MailRow? ParseRow(string text, List<string> cells, bool unread)
    {
        var parts = (cells.Count >= 3 ? cells : text.Split('\t', '\n').ToList())
            .Select(Clean).Where(x => x.Length > 0 && x != "삭제").ToList();   // 따로 떨어진 '삭제' 버튼 글자 제외
        // 날짜 칸: 칸 전체가 날짜·시각인 것을 먼저, 없으면 칸 안에 '연-월-일 시:분'이 들어 있는 것
        int di = parts.FindIndex(p => DateCellRe.IsMatch(p));
        string date;
        if (di >= 0) date = parts[di];
        else
        {
            di = parts.FindIndex(p => DateInRe.IsMatch(p));
            if (di < 0) return null;
            date = DateInRe.Match(parts[di]).Value;
        }
        var size = parts.FirstOrDefault(p => SizeRe.IsMatch(p)) ?? "";
        static bool Meaningful(string p) => p.Length > 1 && !DateCellRe.IsMatch(p) && !DateInRe.IsMatch(p) && !SizeRe.IsMatch(p);   // ☆·아이콘 칸 제외

        // 목록 칸 순서(보낸 사람 → 제목 → 날짜)를 따른다: 날짜 바로 앞 칸이 제목, 그 앞이 보낸 사람
        var before = parts.Take(di).Where(Meaningful).ToList();
        if (before.Count >= 2) return new MailRow(before[^2], before[^1], date, unread, size);

        // 칸 순서가 다른 목록: 날짜 외 칸 중 가장 긴 것을 제목으로
        var rest = parts.Where(Meaningful).ToList();
        if (rest.Count == 0) return null;
        int si = 0;
        for (int i = 1; i < rest.Count; i++) if (rest[i].Length > rest[si].Length) si = i;
        var sender = si > 0 ? rest[si - 1] : (rest.Count > 1 ? rest[1] : "");
        return new MailRow(sender, rest[si], date, unread, size);
    }

    private static string Clean(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        s = Regex.Replace(s, @"\s*삭제$", "");                 // 목록의 '삭제' 버튼 글자
        return s.Trim();
    }

    /// <summary>
    /// 이번에 새로 들어온 메일 줄. 처음 보는 줄 중 안읽음 표시가 있는 것을 우선하고, 늘어난 수(increase)만큼만.
    /// </summary>
    public static List<MailRow> FindNew(IReadOnlyList<MailRow> rows, ICollection<string> seenKeys, int increase)
    {
        if (increase <= 0 || seenKeys.Count == 0) return new List<MailRow>();
        var unseen = rows.Where(r => !seenKeys.Contains(r.Key)).ToList();
        var preferred = unseen.Where(r => r.Unread).ToList();
        return (preferred.Count > 0 ? preferred : unseen).Take(Math.Min(increase, 5)).ToList();
    }

    /// <summary>
    /// 처음 보는 메일 줄 전부(메일 기록용 — 알림용 FindNew 의 5통 제한과 별개).
    /// 기준이 아직 없으면(처음 실행·버전업 직후) 이미 와 있던 메일이 한꺼번에 적히지 않도록 빈 목록.
    /// </summary>
    public static List<MailRow> FindUnseen(IReadOnlyList<MailRow> rows, ICollection<string> seenKeys)
    {
        if (seenKeys.Count == 0) return new List<MailRow>();
        return rows.Where(r => !seenKeys.Contains(r.Key)).GroupBy(r => r.Key).Select(g => g.First()).ToList();
    }

    /// <summary>본 메일 기록 갱신(최근 300개만 유지).</summary>
    public static List<string> Remember(IEnumerable<string> seen, IEnumerable<MailRow> rows)
    {
        var keys = rows.Select(r => r.Key).Concat(seen).Distinct().Take(300).ToList();
        return keys;
    }

    public static string Short(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    /// <summary>메일주소 꼴을 빼고 이름만("김정기 <jkkim@…>" → "김정기"). 이름이 없으면 주소 앞부분.</summary>
    public static string NameOnly(string sender)
    {
        var name = Regex.Replace(sender, @"\s*<[^>]*>?\s*$", "").Trim().Trim('"');
        if (name.Length == 0 || name.Contains('@')) name = name.Split('@')[0];
        return name.Length == 0 ? "(알 수 없음)" : name;
    }
}
