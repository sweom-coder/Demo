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
    /// 화면의 메일 목록 줄(칸별 글자·안읽음 표시)을 읽는다. 메일을 열거나 누르지 않는다.
    /// v0.6.3: 안드로이드 앱(android/app/src/main/assets/js/rows_lib.js)에서 실제 웹메일로 확인한 방식으로 교체.
    /// ① 이 웹메일의 목록 표(table#mailList_b 등)가 보이면 그 안에서만 ② 없으면 화면 전체에서(크기+날짜, 날짜 칸 방식).
    /// 실제 화면은 날짜·크기가 한 칸(td.td_cont2)에, 보낸 사람·제목이 다른 칸(td.td_cont1)에 있어
    /// v0.6.1~0.6.2 방식은 날짜·크기 칸만 줄로 잡아 보낸 사람·제목을 하나도 못 읽었다(이미 본 메일 0개).
    /// 메일 한 통을 열어 둔 화면이면 빈 목록. 최대 60줄.
    /// </summary>
    public const string ReadRowsJs = """
        (function(){
        // 화면 읽기·조작 공용 함수. 각 스크립트(read_rows·open_folder·open_mail·find_editor·editing) 앞에 붙여 쓴다(Js.call).
        // 원칙: 최상위 페이지는 건드리지 않는다. 누를 때는 찾은 요소 자신만 누른다(줄 안의 '삭제' 같은 다른 링크를 찾아 들어가지 않는다).
        var wnDateRe = /\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}|\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|(^|[^\d:])\d{1,2}:\d{2}(?![\d:]\d)/;
        var wnSizeRe = /\d+(\.\d+)?\s?(bytes?|[KMG](B|bytes?)?|B)\b/i;   // 12KB · 1.2MB · 340B · 12K · 12Kbyte
        var wnLooseRe = /\d:\d{2}|\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}/;   // textContent 는 칸 사이 공백이 없어 느슨하게

        function wnNorm(s){ return (s || '').replace(/\s+/g, ''); }
        function wnShown(el){ try { return el.getClientRects().length > 0; } catch (x) { return true; } }
        function wnMaybeRow(t){ return !!t && t.length < 2000 && wnSizeRe.test(t) && wnLooseRe.test(t); }
        function wnIsRow(t){ return !!t && t.length < 2000 && wnSizeRe.test(t) && wnDateRe.test(t); }

        // 글을 쓸 만한 크기로 화면에 보이는지(복사용 1px 입력 칸, 숨겨 둔 편집기는 '작성 중'으로 보지 않는다)
        function wnBig(el, w){
          try {
            var r = el.getBoundingClientRect();
            if (r.width < 120 || r.height < 50) return false;
            var s = w.getComputedStyle(el);
            return !s || (s.visibility !== 'hidden' && s.display !== 'none');
          } catch (x) { return false; }
        }
        // 메일 작성 편집기(글을 쓸 만한 크기로 보이는 textarea·contenteditable·designMode 프레임)가 어느 프레임에든 열려 있으면
        // 그 종류를 글자로 돌려준다(없으면 ''). 진단 화면에서 무엇 때문에 '작성 중'으로 봤는지 보여 주는 데도 쓴다.
        function wnEditingWhy(w, depth){
          try {
            var doc = w.document;
            if (doc.designMode === 'on' || (doc.body && doc.body.isContentEditable)) {
              var fe = null; try { fe = w.frameElement; } catch (x0) { }
              if (!fe || wnBig(fe, w.parent)) return 'designMode';
            }
            var t = doc.querySelectorAll('textarea,[contenteditable=""],[contenteditable=true],[contenteditable=plaintext-only]');
            for (var k = 0; k < t.length; k++) {
              if (t[k].readOnly || t[k].disabled) continue;
              if (wnBig(t[k], w)) { var r = t[k].getBoundingClientRect(); return t[k].tagName.toLowerCase() + ' ' + Math.round(r.width) + 'x' + Math.round(r.height); }
            }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var y = wnEditingWhy(w.frames[j], depth + 1); if (y) return y; }
          } catch (e) { }
          return '';
        }
        function wnEditing(w, depth){ return wnEditingWhy(w, depth) !== ''; }

        // 사람이 누른 것처럼 누른다(누르는 순간·떼는 순간에 반응하는 화면도 있으므로 순서대로 보낸다). 찾은 요소 자신만 누른다.
        function wnClick(el){
          try {
            var v = el.ownerDocument.defaultView, o = { bubbles: true, cancelable: true, view: v, button: 0 };
            el.dispatchEvent(new v.MouseEvent('mousedown', o));
            el.dispatchEvent(new v.MouseEvent('mouseup', o));
          } catch (x) { }
          el.click();
        }

        // 한 줄에서 칸별 글자를 뽑는다. 칸 하나(td)에 보낸 사람·제목이 위아래로 함께 들어 있는 화면이 있으므로
        // (table#mailList_b 의 td.td_cont1 처럼) 칸 수와 상관없이 '글자를 직접 담은 가장 바깥 요소' 단위로 나눈다.
        // 글자와 꾸밈 요소가 섞인 요소("<b>[긴급]</b> 제목")는 한 칸으로 두고, 그 안의 줄바꿈·탭에서만 나눈다.
        function wnSegs(el, out, depth){
          if (out.length >= 30) return;
          var tag = el.tagName;
          if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'SELECT' || tag === 'OPTION' || tag === 'NOSCRIPT' || !wnShown(el)) return;
          var kids = [], mixed = false;
          for (var n = el.firstChild; n; n = n.nextSibling) {
            if (n.nodeType === 3) { if ((n.nodeValue || '').trim()) mixed = true; }
            else if (n.nodeType === 1 && (n.textContent || '').trim()) kids.push(n);
          }
          // 한 줄짜리 링크(제목 링크 안에 강조 글자가 여러 조각으로 들어 있는 경우)는 나누지 않는다
          // (줄 전체를 감싼 링크는 예외: 안에 날짜 칸이나 크기 칸이 따로 있으면 나눈다)
          var oneLink = false;
          if (tag === 'A' && kids.length > 0 && !/[\n\t]/.test((el.innerText || '').trim())) {
            oneLink = true;
            var inl = el.getElementsByTagName('*');
            for (var q = 0; q < inl.length && q < 40; q++) {
              var qt = (inl[q].textContent || '').trim();
              if (wnIsDateCell(qt) || /^\d+(\.\d+)?\s?(bytes?|[KMG](B|bytes?)?|B)$/i.test(qt)) { oneLink = false; break; }
            }
          }
          if (mixed || !kids.length || oneLink || depth >= 8) {
            var parts = (el.innerText || '').split(/[\n\t]+/);
            for (var i = 0; i < parts.length && out.length < 30; i++) { var t = parts[i].trim(); if (t) out.push(t); }
            return;
          }
          for (var k = 0; k < kids.length; k++) wnSegs(kids[k], out, depth + 1);
        }
        var wnDateSizeRe = /^(.*\d)\s+(\d+(\.\d+)?\s?(bytes?|[KMG](B|bytes?)?|B))$/i;   // "12/02 18:08 243.44KB" 처럼 날짜와 크기가 한 칸에 붙은 것
        function wnCells(e, doc){
          var segs = [], cells = [];
          wnSegs(e, segs, 0);
          for (var i = 0; i < segs.length; i++) {
            var m = wnDateSizeRe.exec(segs[i]);
            if (m && wnIsDateCell(m[1])) { cells.push(m[1].trim()); cells.push(m[2]); } else cells.push(segs[i]);
          }
          return cells;
        }
        // 안읽음 표시(굵은 글씨, unread 류 class)
        function wnUnread(e, w, doc){
          var box = e, own = (e.textContent || '').trim();
          while (box.parentElement && box.parentElement !== doc.body && (box.parentElement.textContent || '').trim().length <= own.length + 15) box = box.parentElement;
          var cls = '';
          for (var up = box, n2 = 0; up && n2 < 8; up = up.parentElement, n2++) { cls += ' ' + (typeof up.className === 'string' ? up.className : ''); if (up === e) break; }
          cls += ' ' + Array.prototype.map.call(e.querySelectorAll('[class]'), function(n){ return typeof n.className === 'string' ? n.className : ''; }).join(' ');
          var fw = 400; try { fw = parseInt((w.getComputedStyle(e).fontWeight || '400'), 10); } catch (x2) { }
          var bold = fw >= 600 || !!e.querySelector('b,strong');
          if (!bold) { var s = e.querySelectorAll('td,span,a,div'); for (var m = 0; m < s.length && m < 30; m++) { try { if (parseInt(w.getComputedStyle(s[m]).fontWeight, 10) >= 600) { bold = true; break; } } catch (x3) { } } }
          return bold || /unread|unseen|noread|not_?read|new_?mail|\bnew\b/i.test(cls);
        }

        // 날짜·크기 말고는 글자가 없는 요소인지(날짜·크기만 모아 둔 칸)
        function wnThin(el){
          var t = (el.textContent || '').replace(/\d+(\.\d+)?\s?(bytes?|[KMG](B|bytes?)?|B)\b/gi, '').replace(/오늘|어제|그제|오전|오후|AM|PM/gi, '').replace(/[\s\d:\/.\-()|,월화수목금토일]+/g, '');
          return t.length < 2;
        }
        // 크기+날짜가 든 가장 작은 요소(leaf)에서 메일 한 통의 줄 요소를 정한다.
        // 그 요소가 표의 칸(td)이면 그 줄(tr)로, 날짜·크기만 든 요소이면 다른 글자(보낸 사람·제목)가 함께 들어올 때까지만 위로 올라간다.
        // 올라간 요소가 다른 메일의 줄까지 품게 되면 올라가지 않는다.
        function wnRowOf(leaf, leaves, doc){
          function one(el){ var n = 0; for (var k = 0; k < leaves.length && n < 2; k++) if (el.contains(leaves[k])) n++; return n === 1 && (el.textContent || '').length < 2000; }
          var cur = leaf;
          for (var n = 0; n < 5 && wnThin(cur) && !/^(TD|TH)$/.test(cur.tagName); n++) {
            var pe = cur.parentElement;
            if (!pe || pe === doc.body || /^(TBODY|THEAD|TABLE|UL|OL)$/.test(pe.tagName) || !one(pe)) break;
            cur = pe;
          }
          if (/^(TD|TH)$/.test(cur.tagName)) {
            var tr = cur.closest ? cur.closest('tr') : null;
            if (tr && one(tr)) cur = tr;
          }
          return cur;
        }

        // 메일 목록의 줄을 찾는다(windows/WebmailNotifier/MailList.cs 의 ReadRowsJs 와 같은 방식).
        // 크기(KB·MB)와 날짜·시각이 함께 있는 가장 작은 요소를 찾고(leaf), 거기서 줄 요소를 정해(wnRowOf)
        // 칸별 글자(c)·안읽음 표시(u)·요소(e)를 out 에 담는다. leaf 는 진단용으로 함께 둔다.
        function wnScanStrict(w, depth, out, root){
          var doc; try { doc = w.document; if (!doc || !doc.body) return; } catch (e) { return; }
          try {
            var all = (root || doc.body).getElementsByTagName('*'), leaves = [];
            for (var i = 0; i < all.length && leaves.length < 60; i++) {
              var e = all[i], tag = e.tagName;
              if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'OPTION' || tag === 'SELECT') continue;
              if (!wnMaybeRow(e.textContent || '') || !wnShown(e)) continue;
              var inner = false;
              for (var c = 0; c < e.children.length; c++) if (wnMaybeRow(e.children[c].textContent || '') && wnShown(e.children[c])) { inner = true; break; }
              if (inner) continue;
              leaves.push(e);
            }
            var seen = [];
            for (var a = 0; a < leaves.length && out.length < 60; a++) {
              var row = wnRowOf(leaves[a], leaves, doc);
              if (seen.indexOf(row) >= 0) continue;
              seen.push(row);
              var cells = wnCells(row, doc);
              var t = row.innerText || '';
              if (!wnIsRow(t) && !wnIsRow(cells.join('\t'))) continue;
              if (cells.length < 3) cells = [];
              out.push({ t: t, c: cells, u: wnUnread(row, w, doc), e: row, leaf: leaves[a] });
            }
          } catch (x) { }
          if (!root && depth < 4) for (var j = 0; j < w.frames.length; j++) wnScanStrict(w.frames[j], depth + 1, out);
        }

        // 칸 전체가 날짜·시각인 글자("2026/12/02 09:35", "12/02 09:35", "09:35", "오늘 09:35", "오후 3:05")
        var wnDateCellRe = /^(오늘|어제|그제)?\s*(\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\.?)?\s*(\(?[월화수목금토일]\)?)?\s*((오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(:\d{2})?)?$/i;
        var wnShortDateRe = /^\d{1,2}[\/.\-]\d{1,2}\.?\s*(\(?[월화수목금토일]\)?)?\s+(오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(:\d{2})?$/i;   // "12/02 09:35"(연도 없음)
        function wnIsDateCell(t){ t = (t || '').trim(); return t.length >= 4 && t.length <= 26 && /\d/.test(t) && (wnDateCellRe.test(t) || wnShortDateRe.test(t)); }

        // 느슨한 방식: 크기 표시가 없거나 모양이 다른 목록용. 날짜·시각만 들어 있는 칸을 찾고, 그 칸에서 위로 올라가
        // '날짜 칸이 하나뿐인 가장 큰 요소'를 한 줄로 본다. 메일함 목록(tree) 안은 보지 않는다. 엄격한 방식이 한 줄도 못 찾았을 때만 쓴다.
        function wnScanLoose(w, depth, out, tree){
          var doc; try { doc = w.document; if (!doc || !doc.body) return; } catch (e) { return; }
          try {
            var all = doc.body.getElementsByTagName('*'), leaves = [];
            for (var i = 0; i < all.length && leaves.length < 400; i++) {
              var e = all[i], tag = e.tagName;
              if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'OPTION' || tag === 'SELECT' || tag === 'INPUT') continue;
              if (e.children.length > 2) continue;
              var tc = e.textContent || '';
              if (tc.length > 40 || !wnIsDateCell(tc) || !wnShown(e)) continue;
              if (e.parentElement && wnIsDateCell(e.parentElement.textContent || '')) continue;   // 가장 바깥 날짜 칸만
              if (tree && tree.contains(e)) continue;
              leaves.push(e);
            }
            function count(el){ var n = 0; for (var k = 0; k < leaves.length; k++) if (el.contains(leaves[k])) n++; return n; }
            var seen = [];
            for (var a = 0; a < leaves.length && out.length < 60; a++) {
              var row = leaves[a];
              while (row.parentElement && row.parentElement !== doc.body && !/^(TBODY|THEAD|TABLE|UL|OL)$/.test(row.parentElement.tagName) &&
                     count(row.parentElement) === 1 && (row.parentElement.textContent || '').length < 2000) row = row.parentElement;
              if (row === leaves[a] || seen.indexOf(row) >= 0) continue;
              seen.push(row);
              var cells = wnCells(row, doc);
              if (cells.length < 3) continue;
              out.push({ t: row.innerText || '', c: cells, u: wnUnread(row, w, doc), e: row, loose: true });
            }
          } catch (x) { }
          if (depth < 4) for (var j = 0; j < w.frames.length; j++) wnScanLoose(w.frames[j], depth + 1, out, tree);
        }

        // 이 웹메일의 메일 목록 표(table#mailList_b 등)가 화면에 보이면 그것들을 돌려준다(읽기 진단으로 확인한 실제 구조).
        function wnListTables(w, depth, found){
          try {
            var t = w.document.querySelectorAll('table[id^=mailList]');
            for (var i = 0; i < t.length; i++) if (wnShown(t[i])) found.push({ w: w, el: t[i] });
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) wnListTables(w.frames[j], depth + 1, found);
          } catch (e) { }
          return found;
        }

        // 이름표 글자만 남긴다: 이름표 옆의 접기 단추 글자("받는사람 열기/닫기")와 끝의 쌍점을 뗀다.
        var wnToggleRe = /^(.+?)((보낸사람|받는사람|참조)?(열기\/닫기|펼치기|접기|더보기|상세보기))+$/;
        function wnLabelText(t){
          t = wnNorm(t);
          var m = wnToggleRe.exec(t);
          if (m) t = m[1];
          return t.replace(/[:：]$/, '');
        }
        // 화면에는 있지만 눈에는 보이지 않게 해 둔 요소인지(화면낭독기용 글자, 숨긴 층 등)
        function wnHiddenCs(cs, n){
          try {
            if (!cs) return false;
            if (cs.display === 'none' || cs.visibility === 'hidden' || cs.opacity === '0') return true;
            if (parseFloat(cs.fontSize) === 0 || parseFloat(cs.textIndent) <= -500) return true;
            if (cs.position === 'absolute' || cs.position === 'fixed') {
              if (cs.clip && cs.clip !== 'auto' && /rect\(\s*[01](px)?[ ,]+[01](px)?[ ,]+[01](px)?[ ,]+[01](px)?\s*\)/.test(cs.clip)) return true;
              if (/inset\(\s*(50|100)%/.test(cs.clipPath || '')) return true;
              if (parseFloat(cs.left) <= -500 || parseFloat(cs.top) <= -500) return true;
            }
            if (cs.overflow !== 'visible' && n.tagName !== 'IMG' && cs.display !== 'inline' && (n.offsetWidth <= 1 || n.offsetHeight <= 1) && (n.textContent || '').trim()) return true;
          } catch (x) { }
          return false;
        }
        function wnHiddenEl(n, w){ try { return wnHiddenCs(w.getComputedStyle(n), n); } catch (x) { return false; } }

        // 메일 한 통을 열어 둔 화면(읽기 화면)인지: '보낸사람'·'받는사람' 이름표가 함께 보이는 문서를 찾는다.
        // 돌려주는 값: { w: 그 창, from: '보낸사람' 이름표 요소, to: '받는사람' 이름표 요소 } 또는 null
        function wnMailView(w, depth){
          try {
            var d = w.document, from = null, to = null;
            var els = d.querySelectorAll('th,td,dt,dd,span,label,div,strong,b,em,li,p');
            for (var i = 0; i < els.length && !(from && to); i++) {
              var e = els[i];
              if (e.children.length > 3) continue;
              var t = (e.textContent || '');
              if (t.length > 30) continue;
              t = wnLabelText(t);
              var isFrom = /^(보낸사람|보낸이|보낸분|보내는사람)$/.test(t), isTo = /^(받는사람|받는이|받는분)$/.test(t);
              if ((!isFrom && !isTo) || !wnShown(e) || wnHiddenEl(e, w)) continue;
              if (isFrom && !from) from = e;
              else if (isTo && !to && !(from && from.contains(e))) to = e;
            }
            if (from && to) return { w: w, from: from, to: to };
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r = wnMailView(w.frames[j], depth + 1); if (r) return r; }
          } catch (x) { }
          return null;
        }

        // 지금 화면이 '메일 한 통을 열어 둔 화면'인지: 메일 목록 표가 보이지 않고 읽기 화면의 이름표가 있을 때. 없으면 null.
        function wnOpenMail(w, depth){
          if (wnListTables(w, depth, []).length) return null;
          return wnMailView(w, depth);
        }

        // 메일 목록의 줄을 읽는다. ① 이 웹메일의 목록 표가 보이면 그 안에서만 ② 없으면 화면 전체에서(크기+날짜 방식, 날짜 칸 방식).
        // 목록이 아닌 화면에서는 읽지 않고 out.mailview = true 로 알린다(메일 본문의 날짜·크기 글자를 목록 줄로 잘못 읽지 않게):
        // 메일 한 통을 열어 둔 화면이거나, tableOnly(이 웹메일은 목록 표를 쓴다는 것을 앱이 이미 확인함)인데 목록 표가 안 보일 때.
        function wnScanRows(w, depth, out, tableOnly){
          var tables = wnListTables(w, depth, []);
          for (var i = 0; i < tables.length; i++) wnScanStrict(tables[i].w, 0, out, tables[i].el);
          if (out.length) return;
          if (tableOnly) { if (!tables.length) out.mailview = true; return; }
          if (!tables.length && wnMailView(w, depth)) { out.mailview = true; return; }
          wnScanStrict(w, depth, out);
          if (out.length === 0) wnScanLoose(w, depth, out, wnTree(w, 0));
        }

        // 메일 목록이 섞인 글자인지: 날짜+시각, 날짜·시각 바로 뒤의 크기, 페이지 번호, 크기 표시 3개 이상.
        // (메일함 목록 아래의 "메일 사용량 120.5MB / 1GB" 한 줄은 메일 목록으로 보지 않는다)
        function wnListLike(t){
          if (/\d{4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|처음\s*이전/.test(t)) return true;
          if (/(\d{1,2}:\d{2}|\d{1,2}[\/.\-]\d{1,2})\s*\d+(\.\d+)?\s?(B|KB|MB|GB)\b/i.test(t)) return true;
          var m = t.match(/\d+(\.\d+)?\s?(KB|MB)\b/gi);
          return !!m && m.length >= 3;
        }

        // 메일함 목록의 기준 글자('보낸메일함')가 든 요소
        function wnTreeAnchor(d){
          var els = d.querySelectorAll('a,span,li,td,div,p,label,dt,dd');
          for (var i = 0; i < els.length; i++) if (/^보낸(메일|편지)함\d*$/.test(wnNorm(els[i].textContent))) return els[i];
          return null;
        }
        // 메일함 목록 영역(extract.js 의 findTree 와 같은 방식): '보낸메일함' 글자에서 위로 올라가되 메일 목록이 섞이기 직전까지.
        function wnTree(w, depth){
          try {
            var d = w.document;
            var bad = wnListLike;
            var anchor = wnTreeAnchor(d);
            if (anchor) {
              var best = anchor, cur = anchor.parentElement;
              while (cur && cur !== d.documentElement && cur !== d.body) {
                if (bad(cur.innerText || '')) break;
                best = cur; cur = cur.parentElement;
              }
              return best;
            }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r = wnTree(w.frames[j], depth + 1); if (r) return r; }
          } catch (e) { }
          return null;
        }

        var out = []; wnScanRows(window, 0, out, false);
        if (out.mailview) return [];   // 메일 한 통을 열어 둔 화면: 목록이 아니다
        return out.slice(0, 60).map(function(r){ return { t: r.t, c: r.c, u: r.u }; });
        })()
        """;

    // 날짜 칸: "2026/12/02 09:35", "26.12.02 09:35", "12/02 09:35", "2026-12-02", "09:35", "오후 3:05"
    private const string DateCore =
        @"(?:\d{2,4}[/.\-]\d{1,2}[/.\-]\d{1,2}\.?(?:\s*\(?[월화수목금토일]\)?)?(?:\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)?" +
        @"|\d{1,2}[/.\-]\d{1,2}\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?" +
        @"|(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)";
    /// <summary>칸 전체가 날짜·시각인 경우(제목 속 "14:00 회의" 같은 글자와 구분).</summary>
    private static readonly Regex DateCellRe = new(@"^(?:(?:오늘|어제|그제)\s*)?" + DateCore + @"$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    /// <summary>칸 안 어딘가에 연-월-일 + 시:분이 있는 경우(칸이 합쳐진 화면).</summary>
    private static readonly Regex DateInRe = new(@"\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}\s+\d{1,2}:\d{2}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex SizeRe = new(@"^\d+(\.\d+)?\s?(bytes?|[KMG](B|bytes?)?|B)$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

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
    // ───────── 다른 메일함 목록 읽기 (v0.6.6) ─────────

    /// <summary>ReadRowsJs 의 공용 함수 부분(맨 앞 "(function(){" 뒤부터 본문 앞까지).</summary>
    private static string LibJs
    {
        get
        {
            int a = ReadRowsJs.IndexOf("(function(){", StringComparison.Ordinal) + "(function(){".Length;
            int b = ReadRowsJs.IndexOf("var out = []; wnScanRows", StringComparison.Ordinal);
            return ReadRowsJs[a..b];
        }
    }

    /// <summary>메일함 목록에서 이름이 같은 메일함 요소를 찾는다(안드로이드 rows_lib.js wnFindFolder 그대로).</summary>
    private const string FindFolderJs = """
        function wnFindFolder(names){
          var wants = []; for (var n = 0; n < names.length; n++) { var x0 = wnNorm(names[n]); if (x0) wants.push(x0); }
          if (!wants.length) return null;
          function matches(el){
            var x = wnNorm(el.textContent).replace(/^[\-·•▶▷+└├]+/, '');
            if (!x || x.length > 60) return false;
            var c = [x, x.replace(/\(?\d{1,5}\)?$/, '')];
            for (var i = 0; i < c.length; i++) for (var k = 0; k < wants.length; k++) {
              if (c[i] === wants[k]) return true;
              var m = /^\d{1,2}[.)]?(.+)$/.exec(c[i]);
              if (m && m[1] === wants[k]) return true;
            }
            return false;
          }
          function inRoot(root){
            var els = root.querySelectorAll('*'), hit = null;
            for (var i = 0; i < els.length && !hit; i++) {
              var e = els[i];
              if (!wnShown(e) || !matches(e)) continue;
              var deeper = false;
              for (var c = 0; c < e.children.length; c++) if (matches(e.children[c])) { deeper = true; break; }
              if (!deeper) hit = e;
            }
            if (!hit && root.nodeType === 1 && matches(root)) hit = root;
            if (!hit) return null;
            var a = hit.closest ? hit.closest('a') : null;
            if (a && root.contains(a) && matches(a)) hit = a;
            return hit;
          }
          var tree = wnTree(window, 0);
          return tree ? inRoot(tree) : null;
        }
        """;

    /// <summary>
    /// 메일함 목록에서 이름이 같은 메일함을 눌러 그 메일함의 **목록**을 띄운다(메일은 열지 않음, 최상위 페이지는 이동하지 않음).
    /// 메일 작성 중이면 누르지 않는다. 결과: 'ok' | 'editing' | 'notree' | 'notfound'
    /// </summary>
    public static string BuildOpenFolderJs(params string[] names) =>
        "(function(names){" + LibJs + FindFolderJs + """
          if (wnEditing(window, 0)) return 'editing';
          if (!wnTree(window, 0)) return 'notree';
          var hit = wnFindFolder(names);
          if (!hit) return 'notfound';
          wnClick(hit);
          return 'ok';
        """ + "})(" + JsonSerializer.Serialize(names) + ")";

    public static string OpenInboxJs => BuildOpenFolderJs("받은메일함", "받은편지함");

    /// <summary>
    /// 다른 메일함에서 새로 온 메일 줄. 처음 읽는 메일함(본 기록 없음)이면 안읽음 줄을 위에서부터 늘어난 수만큼.
    /// </summary>
    public static List<MailRow> FindNewInFolder(IReadOnlyList<MailRow> rows, ICollection<string> seenKeys, int increase)
    {
        if (increase <= 0) return new List<MailRow>();
        if (seenKeys.Count > 0) return FindNew(rows, seenKeys, increase);
        return rows.Where(r => r.Unread).Take(Math.Min(increase, 5)).ToList();
    }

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
