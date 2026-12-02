// 화면 읽기·조작 공용 함수. 각 스크립트(read_rows·open_folder·open_mail·find_editor·editing) 앞에 붙여 쓴다(Js.call).
// 원칙: 최상위 페이지는 건드리지 않는다. 누를 때는 찾은 요소 자신만 누른다(줄 안의 '삭제' 같은 다른 링크를 찾아 들어가지 않는다).
var wnDateRe = /\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}|\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|(^|[^\d:])\d{1,2}:\d{2}(?![\d:]\d)/;
var wnSizeRe = /\d+(\.\d+)?\s?(B|KB|MB|GB)\b/i;
var wnLooseRe = /\d:\d{2}|\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}/;   // textContent 는 칸 사이 공백이 없어 느슨하게

function wnNorm(s){ return (s || '').replace(/\s+/g, ''); }
function wnShown(el){ try { return el.getClientRects().length > 0; } catch (x) { return true; } }
function wnMaybeRow(t){ return !!t && t.length < 2000 && wnSizeRe.test(t) && wnLooseRe.test(t); }
function wnIsRow(t){ return !!t && t.length < 2000 && wnSizeRe.test(t) && wnDateRe.test(t); }

// 메일 작성 편집기(보이는 textarea·contenteditable·designMode)가 어느 프레임에든 열려 있는지
function wnEditing(w, depth){
  try {
    var doc = w.document;
    if (doc.designMode === 'on' || (doc.body && doc.body.isContentEditable)) return true;
    var t = doc.querySelectorAll('textarea,[contenteditable=""],[contenteditable=true]');
    for (var k = 0; k < t.length; k++) { var r = t[k].getBoundingClientRect(); if (r.width > 0 && r.height > 0) return true; }
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) if (wnEditing(w.frames[j], depth + 1)) return true;
  } catch (e) { }
  return false;
}

// 메일 목록의 줄을 찾는다(windows/WebmailNotifier/MailList.cs 의 ReadRowsJs 와 같은 방식).
// 크기(KB·MB)와 날짜·시각이 함께 있는 가장 작은 요소를 한 줄로 보고 칸별 글자(c)·안읽음 표시(u)·요소(e)를 out 에 담는다.
function wnScanRows(w, depth, out){
  var doc; try { doc = w.document; if (!doc || !doc.body) return; } catch (e) { return; }
  var all = doc.body.getElementsByTagName('*');
  for (var i = 0; i < all.length && out.length < 60; i++) {
    var e = all[i], tag = e.tagName;
    if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'OPTION' || tag === 'SELECT') continue;
    if (!wnMaybeRow(e.textContent || '') || !wnShown(e)) continue;
    var inner = false;
    for (var c = 0; c < e.children.length; c++) if (wnMaybeRow(e.children[c].textContent || '') && wnShown(e.children[c])) { inner = true; break; }
    if (inner) continue;
    var cells = [];
    var tds = e.querySelectorAll('td,th,[role=cell],[role=gridcell]');
    if (tds.length >= 3) {
      for (var k = 0; k < tds.length; k++) { var x = (tds[k].innerText || '').trim(); if (x) cells.push(x); }
    } else {
      for (var k2 = 0; k2 < e.children.length; k2++) { var ch = e.children[k2]; if (!wnShown(ch)) continue; var y = (ch.innerText || '').trim(); if (y) cells.push(y); }
      if (cells.length < 4) {
        cells = [];
        var tw = doc.createTreeWalker(e, 4, null), tn;
        while ((tn = tw.nextNode()) && cells.length < 30) {
          var tx = (tn.nodeValue || '').trim(), pe = tn.parentElement;
          if (tx && pe && wnShown(pe)) cells.push(tx);
        }
      }
    }
    var t = e.innerText || '';
    if (!wnIsRow(t) && !wnIsRow(cells.join('\t'))) continue;
    if (cells.length < 3) cells = [];
    var box = e, own = (e.textContent || '').trim();
    while (box.parentElement && box.parentElement !== doc.body && (box.parentElement.textContent || '').trim().length <= own.length + 15) box = box.parentElement;
    var cls = '';
    for (var up = box, n2 = 0; up && n2 < 8; up = up.parentElement, n2++) { cls += ' ' + (typeof up.className === 'string' ? up.className : ''); if (up === e) break; }
    cls += ' ' + Array.prototype.map.call(e.querySelectorAll('[class]'), function(n){ return typeof n.className === 'string' ? n.className : ''; }).join(' ');
    var fw = 400; try { fw = parseInt((w.getComputedStyle(e).fontWeight || '400'), 10); } catch (x2) { }
    var bold = fw >= 600 || !!e.querySelector('b,strong');
    if (!bold) { var s = e.querySelectorAll('td,span,a,div'); for (var m = 0; m < s.length && m < 30; m++) { try { if (parseInt(w.getComputedStyle(s[m]).fontWeight, 10) >= 600) { bold = true; break; } } catch (x3) { } } }
    out.push({ t: t, c: cells, u: bold || /unread|unseen|noread|not_?read|new_?mail|\bnew\b/i.test(cls), e: e });
  }
  if (depth < 4) for (var j = 0; j < w.frames.length; j++) wnScanRows(w.frames[j], depth + 1, out);
}

// 메일 목록이 섞인 글자인지: 날짜+시각, 날짜·시각 바로 뒤의 크기, 페이지 번호, 크기 표시 3개 이상.
// (메일함 목록 아래의 "메일 사용량 120.5MB / 1GB" 한 줄은 메일 목록으로 보지 않는다)
function wnListLike(t){
  if (/\d{4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}\s+\d{1,2}:\d{2}|처음\s*이전/.test(t)) return true;
  if (/(\d{1,2}:\d{2}|\d{1,2}[\/.\-]\d{1,2})\s*\d+(\.\d+)?\s?(B|KB|MB|GB)\b/i.test(t)) return true;
  var m = t.match(/\d+(\.\d+)?\s?(KB|MB)\b/gi);
  return !!m && m.length >= 3;
}

// 메일함 목록 영역(extract.js 의 findTree 와 같은 방식): '보낸메일함' 글자에서 위로 올라가되 메일 목록이 섞이기 직전까지.
function wnTree(w, depth){
  try {
    var d = w.document;
    var bad = wnListLike;
    var els = d.querySelectorAll('a,span,li,td,div,p,label,dt,dd'), anchor = null;
    for (var i = 0; i < els.length; i++) {
      if (/^보낸(메일|편지)함\d*$/.test(wnNorm(els[i].textContent))) { anchor = els[i]; break; }
    }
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
