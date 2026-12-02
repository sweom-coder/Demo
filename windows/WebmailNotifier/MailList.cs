using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>메일 목록의 한 줄(보낸 사람·제목·날짜). Unread: 굵게 표시 등 안읽음으로 보이는지.</summary>
public sealed record MailRow(string Sender, string Subject, string Date, bool Unread)
{
    public string Key => $"{Date}|{Sender}|{Subject}";
}

/// <summary>
/// 화면의 메일 목록에서 보낸 사람·제목을 읽는다. 메일을 열거나 읽음 처리하지 않고, 이미 화면에 보이는 글자만 읽는다.
/// </summary>
public static class MailList
{
    /// <summary>
    /// 날짜(YYYY/MM/DD HH:MM)와 크기(KB·MB)가 함께 있는 가장 작은 요소를 메일 한 줄로 보고,
    /// 칸(td)별 글자와 안읽음 표시(굵은 글씨·class 이름)를 돌려준다. 같은 출처 프레임 포함, 최대 40줄.
    /// </summary>
    public const string ReadRowsJs = """
        (function(){
          var dateRe = /\d{4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}/, sizeRe = /\d+(\.\d+)?\s?(B|KB|MB|GB)\b/;
          var rows = [];
          function isRow(t){ return t && t.length < 800 && dateRe.test(t) && sizeRe.test(t); }
          function scan(w, depth){
            var doc; try { doc = w.document; if (!doc) return; } catch (e) { return; }
            var els = doc.querySelectorAll('tr,li,[role=row]');
            if (els.length === 0) els = doc.querySelectorAll('div');
            for (var i = 0; i < els.length && rows.length < 40; i++) {
              var e = els[i], t = e.innerText || '';
              if (!isRow(t)) continue;
              var inner = false;
              for (var c = 0; c < e.children.length; c++) if (isRow(e.children[c].innerText || '')) { inner = true; break; }
              if (inner) continue;
              var cells = [];
              var tds = e.querySelectorAll('td,[role=cell],[role=gridcell]');
              for (var k = 0; k < tds.length; k++) { var x = (tds[k].innerText || '').trim(); if (x) cells.push(x); }
              var cls = (e.className || '') + ' ' + Array.prototype.map.call(e.querySelectorAll('[class]'), function(n){ return n.className; }).join(' ');
              var fw = 400; try { fw = parseInt((w.getComputedStyle(e).fontWeight || '400'), 10); } catch (x2) { }
              var bold = fw >= 600 || !!e.querySelector('b,strong');
              if (!bold) { var s = e.querySelectorAll('td,span,a'); for (var m = 0; m < s.length && m < 30; m++) { try { if (parseInt(w.getComputedStyle(s[m]).fontWeight, 10) >= 600) { bold = true; break; } } catch (x3) { } } }
              rows.push({ t: t, c: cells, u: bold || /unread|unseen|noread|new_?mail|\bnew\b/i.test(cls) });
            }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) scan(w.frames[j], depth + 1);
          }
          scan(window, 0);
          return rows;
        })()
        """;

    private static readonly Regex DateRe = new(@"\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}\s+\d{1,2}:\d{2}", RegexOptions.None, TimeSpan.FromSeconds(1));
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
            .Select(Clean).Where(x => x.Length > 0).ToList();
        int di = parts.FindIndex(p => DateRe.IsMatch(p));
        if (di < 0) return null;
        var date = DateRe.Match(parts[di]).Value;
        static bool Meaningful(string p) => p.Length > 1 && !DateRe.IsMatch(p) && !SizeRe.IsMatch(p);   // ☆·아이콘 칸 제외

        // 목록 칸 순서(보낸 사람 → 제목 → 날짜)를 따른다: 날짜 바로 앞 칸이 제목, 그 앞이 보낸 사람
        var before = parts.Take(di).Where(Meaningful).ToList();
        if (before.Count >= 2) return new MailRow(before[^2], before[^1], date, unread);

        // 칸 순서가 다른 목록: 날짜 외 칸 중 가장 긴 것을 제목으로
        var rest = parts.Where(Meaningful).ToList();
        if (rest.Count == 0) return null;
        int si = 0;
        for (int i = 1; i < rest.Count; i++) if (rest[i].Length > rest[si].Length) si = i;
        var sender = si > 0 ? rest[si - 1] : (rest.Count > 1 ? rest[1] : "");
        return new MailRow(sender, rest[si], date, unread);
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
