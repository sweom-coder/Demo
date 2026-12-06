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

// 메일함 목록에서 이름이 같은 메일함 요소를 찾는다(가장 안쪽 요소, 이름만 감싼 링크가 있으면 그 링크).
// names: 찾을 이름들. 메일함 목록 영역을 못 찾았으면 모든 프레임에서 '이름(+안읽은 수)'만 든 요소를 찾는다.
function wnFindFolder(names){
  var wants = []; for (var n = 0; n < names.length; n++) { var x0 = wnNorm(names[n]); if (x0) wants.push(x0); }
  if (!wants.length) return null;
  function matches(el){
    var x = wnNorm(el.textContent).replace(/^[\-·•▶▷+└├]+/, '');
    if (!x || x.length > 60) return false;
    var c = [x, x.replace(/\(?\d{1,5}\)?$/, '')];   // 뒤에 붙은 안읽은 수 제외
    for (var i = 0; i < c.length; i++) for (var k = 0; k < wants.length; k++) {
      if (c[i] === wants[k]) return true;
      var m = /^\d{1,2}[.)]?(.+)$/.exec(c[i]);       // "1 국토부" 처럼 앞에 번호가 붙은 이름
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
    var a = hit.closest ? hit.closest('a') : null;   // 이름만 감싼 링크면 그 링크를 누른다
    if (a && root.contains(a) && matches(a)) hit = a;
    return hit;
  }
  var tree = wnTree(window, 0);
  if (tree) return inRoot(tree);
  function walk(w, depth){
    try {
      var d = w.document; if (d && d.body) { var h = inRoot(d.body); if (h) return h; }
      if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r = walk(w.frames[j], depth + 1); if (r) return r; }
    } catch (e) { }
    return null;
  }
  return walk(window, 0);
}

// 로그인 화면의 아이디·비밀번호 칸을 찾는다: 보이는 비밀번호 칸이 하나뿐이고, 같은 form(없으면 같은 문서)에서
// 그 앞에 보이는 글자 입력 칸(아이디)이 있을 때만. 비밀번호 변경 화면(칸 여러 개)이나 인증번호 칸은 대상이 아니다.
function wnLoginForm(w, depth){
  try {
    var d = w.document;
    function vis(e){
      var r = e.getBoundingClientRect(), s = w.getComputedStyle(e);
      return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
    }
    var pws = d.querySelectorAll('input[type=password]'), shown = [];
    for (var i = 0; i < pws.length; i++) if (vis(pws[i])) shown.push(pws[i]);
    if (shown.length === 1) {
      var pw = shown[0];
      if (!/otp|token|code|auth|cert|pin|sms|인증/i.test((pw.name || '') + ' ' + (pw.id || ''))) {
        var ins = (pw.form || d).querySelectorAll('input'), id = null;
        for (var k = 0; k < ins.length; k++) {
          var e = ins[k];
          if (e === pw) break;
          var t = (e.getAttribute('type') || 'text').toLowerCase();
          if ((t === 'text' || t === 'email' || t === 'tel') && !e.readOnly && !e.disabled && vis(e)) id = e;
        }
        if (id) return { id: id, pw: pw, sig: w.location.pathname + '|' + (id.name || id.id || '') + '|' + (pw.name || pw.id || '') };
      }
    }
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r2 = wnLoginForm(w.frames[j], depth + 1); if (r2) return r2; }
  } catch (x) { }
  return null;
}

// ── 읽기 맞춤(reader_on·reader_off·reader_state 공용) ──
// reader_on 이 붙인 표시와 style 을 그 문서에서 지운다. 지운 것이 있으면 true.
function wnReaderClear(d){
  var any = false, names = ['wn-rd-hide', 'wn-rd-chain', 'wn-rd-pane', 'wn-rd-open', 'wn-rd-wide', 'wn-rd-fit', 'wn-rd-root'];
  for (var n = 0; n < names.length; n++) {
    var els = d.querySelectorAll('.' + names[n]);
    for (var i = 0; i < els.length; i++) { els[i].classList.remove(names[n]); any = true; }
  }
  var st = d.getElementById('wn-reader-style');
  if (st && st.parentNode) { st.parentNode.removeChild(st); any = true; }
  return any;
}
// 메일 영역 안에서: 따로 스크롤되는 칸은 펼치고, 영역보다 넓은 칸·그림은 폭에 맞춘다(메일 영역의 겉 틀 몇 단계만).
function wnReaderFit(pane, w){
  try {
    var pw = pane.clientWidth, all = pane.getElementsByTagName('*');
    for (var i = 0; i < all.length && i < 4000; i++) {
      var e = all[i], tag = e.tagName;
      if (tag === 'IMG') { if (e.naturalWidth > pw && !e.classList.contains('wn-rd-fit')) e.classList.add('wn-rd-fit'); continue; }
      if (e.classList.contains('wn-rd-open') || e.classList.contains('wn-rd-wide')) continue;
      var depth = 0; for (var a = e; a && a !== pane && depth < 9; a = a.parentElement) depth++;
      if (depth > 8) continue;
      var cs = w.getComputedStyle(e);
      if (/(auto|scroll)/.test(cs.overflowY) && e.clientHeight > 80 && e.scrollHeight > e.clientHeight + 10) e.classList.add('wn-rd-open');
      if (e.offsetWidth > pw + 2 && tag !== 'TR' && tag !== 'TBODY' && tag !== 'TD' && tag !== 'TH') e.classList.add('wn-rd-wide');
    }
  } catch (x) { }
}

// ── 열어 둔 메일 한 통(extract_mail·mail_action·reader_on·diagnose 공용) ──
// 메일 영역: 그 요소에서 위로 올라가되, 메일함 목록을 품게 되기 직전까지.
function wnPaneOf(el, d){
  var anchor = wnTreeAnchor(d), pane = el;
  while (pane.parentElement && pane.parentElement !== d.body && pane.parentElement !== d.documentElement &&
         !(anchor && pane.parentElement.contains(anchor))) pane = pane.parentElement;
  return pane;
}
// 이름표(보낸사람·받는사람)로 찾은 메일의 영역. 두 이름표를 함께 품지 못하면 null.
function wnMailPane(m){
  var pane = wnPaneOf(m.from, m.w.document);
  return (pane === m.from || !pane.contains(m.to)) ? null : pane;
}
// 이름표를 못 찾았을 때: 제목 글자가 든 가장 작은 보이는 요소(메일함 목록·메일 목록 표 밖)를 찾는다.
function wnMailBySubject(w, depth, ws){
  try {
    var d = w.document, tree = wnTree(w, 0), els = d.body ? d.body.getElementsByTagName('*') : [], hit = null;
    for (var i = 0; i < els.length; i++) {
      var e = els[i], t = e.textContent || '';
      if (t.length > ws.length + 400 || /^(SCRIPT|STYLE|OPTION|TITLE)$/.test(e.tagName)) continue;
      t = wnNorm(t);
      if (t.indexOf(ws) < 0 || t.length > ws.length + 60 || !wnShown(e)) continue;
      if ((tree && tree.contains(e)) || (e.closest && e.closest('table[id^=mailList]'))) continue;
      if (hit && !hit.contains(e)) break;            // 처음 찾은 곳 안에서만 더 작은 요소로 좁힌다
      hit = e;
      if (!e.children.length) break;
    }
    if (hit) return { w: w, el: hit };
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r = wnMailBySubject(w.frames[j], depth + 1, ws); if (r) return r; }
  } catch (x) { }
  return null;
}

var wnHeadRe = /^(보낸사람|보낸이|보낸분|보내는사람|받는사람|받는이|받는분|참조|참조인|숨은참조|보낸날짜|보낸시간|받은날짜|받은시간|날짜|일시|보낸사람IP)$/;
function wnHeadKind(t){
  if (/IP$/.test(t)) return 'ip';
  if (/^보[낸내]/.test(t)) return /날짜|시간/.test(t) ? 'date' : 'from';
  if (/^받는/.test(t)) return 'to';
  if (/^참조/.test(t)) return 'cc';
  if (/^숨은/.test(t)) return 'bcc';
  return 'date';
}
// 머리 부분의 값에서 빼는 단추 글자(주소 옆의 "주소록에 등록" 등)
var wnActRe = /^((보낸사람|받는사람|참조)?(열기\/닫기|펼치기|접기|더보기|상세보기)|주소록에?(등록|추가)|주소록일괄등록|수신거부(목록에?)?(등록)?|수신확인|차단|스팸신고)$/;
// 값 칸의 글자를 모은다: 보이는 것만, 단추 글자는 빼고(뺀 자리는 \u0001 로 표시해 두었다가 쉼표로 바꾼다)
function wnValText(n, w){
  if (n.nodeType === 3) return n.nodeValue || '';
  if (n.nodeType !== 1 || !wnShown(n) || wnHiddenEl(n, w)) return '';
  if (/^(SCRIPT|STYLE|SELECT|TEXTAREA)$/.test(n.tagName)) return '';
  if (/^(BUTTON|INPUT)$/.test(n.tagName)) return '\u0001';
  var t = wnNorm(n.textContent);
  if (!t) return '';
  if (t.length <= 16 && wnActRe.test(t)) return '\u0001';
  var s = '';
  for (var c = n.firstChild; c; c = c.nextSibling) s += wnValText(c, w) + (c.nodeType === 1 ? ' ' : '');
  return s;
}
function wnValClean(s){
  s = s.replace(/\s+/g, ' ').replace(/(\s*\u0001\s*)+/g, '\u0001').replace(/^\u0001|\u0001$/g, '').replace(/\s*[,;]?\u0001[,;]?\s*/g, ', ');
  s = s.replace(/([^\s<>,;"]+@[^\s<>,;"]+)\s*<\1>/g, '$1');          // "a@b.kr <a@b.kr>" → "a@b.kr"
  s = s.replace(/\|[^<>|,@]{1,12}>/g, '>');                           // 주소 뒤의 나라 표시("…|미국>")
  return s.replace(/\s+([,>])/g, '$1').trim().substring(0, 3000);
}
// 메일 머리 부분(보낸사람·받는사람·참조…)의 값과, 머리 부분이 끝나는 곳을 찾는다.
// 본문 안의 "보낸 사람:" 같은 글자를 머리로 잘못 보지 않게, 첫 이름표와 나란히(같은 줄이거나 이웃한 줄) 놓인 이름표까지만 본다.
// 실제 화면(화면 캡처로 확인): dl 안에 dt(이름표)·dd(값)가 번갈아 놓이고, '보낸사람' dt 에는 접기 단추 글자가 함께 들어 있다.
function wnMailHead(m, pane){
  var w = m.w;
  function unit(e){                                   // 이름표만 감싼 겉 요소까지
    var t = wnLabelText(e.textContent);
    while (e.parentElement && e.parentElement !== pane && wnLabelText(e.parentElement.textContent) === t) e = e.parentElement;
    return e;
  }
  var u0 = unit(m.from), labs = [{ k: 'from', u: u0 }], seen = false;
  var els = pane.querySelectorAll('th,td,dt,dd,span,label,div,strong,b,em,li,p');
  for (var i = 0; i < els.length && labs.length < 12; i++) {
    var e = els[i];
    if (!seen) { if (e === m.from) seen = true; continue; }
    if (u0.contains(e) || e.children.length > 3) continue;
    var t = e.textContent || '';
    if (t.length > 30) continue;
    t = wnLabelText(t);
    if (!wnHeadRe.test(t) || !wnShown(e) || wnHiddenEl(e, w)) continue;
    var u = unit(e), p = labs[labs.length - 1].u;
    if (u === p || p.contains(e)) continue;
    var r1 = u.parentElement, r0 = p.parentElement;
    if (r1 === r0 || (r1 && r0 && r1.parentElement === r0.parentElement)) { labs.push({ k: wnHeadKind(t), u: u }); continue; }
    // 나란하지 않은 이름표: 머리 부분의 값 칸 안에 든 것이면 건너뛰고, 그 밖(본문)이면 여기서 끝낸다
    var f0 = labs[0].u.parentElement, grp = labs.length > 1 && labs[1].u.parentElement === f0 ? f0 : (f0 ? f0.parentElement : null);
    if (grp && grp !== pane && grp.contains(e)) continue;
    break;
  }
  function isLab(n){ for (var j = 0; j < labs.length; j++) if (labs[j].u === n) return true; return false; }
  var R = { from: '', to: '', cc: '', date: '', last: null, lastUnit: null, labels: labs.length };
  for (var k = 0; k < labs.length; k++) {
    var lu = labs[k].u, row = lu.parentElement, others = false, parts = [], c, end = row;
    for (var j = 0; j < labs.length; j++) if (j !== k && row.contains(labs[j].u)) { others = true; break; }
    if (!others && row !== pane) { for (c = row.firstChild; c; c = c.nextSibling) if (c !== lu) parts.push(wnValText(c, w)); }
    else {
      end = lu;                                        // 이름표와 값이 번갈아 놓인 꼴(dt·dd): 다음 이름표(같은 종류의 요소) 앞까지가 값
      for (c = lu.nextSibling; c; c = c.nextSibling) {
        if (isLab(c) || (c.nodeType === 1 && c.tagName === lu.tagName)) break;
        parts.push(wnValText(c, w)); end = c;
      }
    }
    var kind = labs[k].k;
    if ((kind === 'from' || kind === 'to' || kind === 'cc' || kind === 'date') && !R[kind]) R[kind] = wnValClean(parts.join(' '));
    R.last = end; R.lastUnit = lu;
  }
  return R;
}

// 본문을 앱의 읽기 화면에 넘길 HTML 로 옮긴다. 보이는 것만 옮기고, 스크립트·입력 칸·끼워 넣는 개체는 버린다.
// 같은 사이트의 틀(iframe) 안에 든 본문은 그 자리에 풀어 넣는다. 속성은 정해 둔 것만 남기고 주소는 http(s)·mailto 만 남긴다.
var wnSerDrop = /^(SCRIPT|NOSCRIPT|OBJECT|EMBED|APPLET|LINK|META|BASE|TITLE|HEAD|INPUT|BUTTON|SELECT|OPTION|TEXTAREA|AUDIO|VIDEO|SOURCE|TRACK|CANVAS|SVG|MATH|TEMPLATE|MAP|AREA|DIALOG|PARAM)$/;
var wnSerAttr = /^(href|src|alt|title|colspan|rowspan|width|height|align|valign|bgcolor|color|face|size|border|cellpadding|cellspacing|style|dir|lang|class|id|start|span|nowrap)$/;
var wnSerVoid = /^(BR|HR|IMG|COL|WBR)$/;
var wnSerBadCss = /expression\s*\(|javascript\s*:|vbscript\s*:|behavior\s*:|-moz-binding|@import|position\s*:\s*fixed/i;
function wnEsc(s){ return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;'); }
function wnEscA(s){ return wnEsc(s).replace(/"/g, '&quot;'); }
function wnSerStyle(n, out){
  var css = (n.textContent || '').replace(/@import[^;]*;?/gi, '').replace(/<\/?style/gi, '');
  if (!css.trim() || wnSerBadCss.test(css) || css.length > 200000) return;
  out.s.push('<style>' + css + '</style>'); out.n += css.length;
}
function wnSer(n, w, out, pre){
  if (out.cut) return;
  if (n.nodeType === 3) {
    var tx = n.nodeValue || '';
    if (tx) { out.s.push(wnEsc(tx)); out.n += tx.length; out.text += wnNorm(tx).length; }
    return;
  }
  if (n.nodeType !== 1) return;
  var tag = String(n.tagName).toUpperCase();
  if (wnSerDrop.test(tag)) return;
  if (out.n > 1500000) { out.cut = true; return; }
  if (tag === 'STYLE') { wnSerStyle(n, out); return; }
  var cs = null;
  try { cs = w.getComputedStyle(n); } catch (x) { }
  if (wnHiddenCs(cs, n)) return;
  var c;
  if (tag === 'IFRAME' || tag === 'FRAME') {
    try {
      var fd = n.contentDocument, fw = n.contentWindow;
      if (fd && fd.body) {
        if (fd.readyState !== 'complete') out.pending = true;
        out.frames++;
        var bs = fd.body.getAttribute('style') || '';
        out.s.push('<div class="wn-frame"' + (bs && !wnSerBadCss.test(bs) ? ' style="' + wnEscA(bs) + '"' : '') + '>');
        var hs = fd.head ? fd.head.getElementsByTagName('style') : [];
        for (var h = 0; h < hs.length; h++) wnSerStyle(hs[h], out);
        for (c = fd.body.firstChild; c; c = c.nextSibling) wnSer(c, fw, out, '');
        out.s.push('</div>');
      }
    } catch (x2) { }
    return;
  }
  if (tag === 'FORM' || tag === 'BODY' || tag === 'HTML') { for (c = n.firstChild; c; c = c.nextSibling) wnSer(c, w, out, pre); return; }
  var name = tag.toLowerCase(), s = '<' + name, style = '';
  if (!/^[a-z][a-z0-9]*$/.test(name)) { for (c = n.firstChild; c; c = c.nextSibling) wnSer(c, w, out, pre); return; }
  for (var i = 0; i < n.attributes.length; i++) {
    var a = n.attributes[i], an = a.name.toLowerCase(), av = a.value;
    if (!wnSerAttr.test(an)) continue;
    if (an === 'href') {
      if (tag !== 'A') continue;
      try { av = n.href; } catch (x3) { continue; }
      if (!/^(https?:|mailto:)/i.test(av)) continue;
    } else if (an === 'src') {
      if (tag !== 'IMG') continue;
      try { av = n.currentSrc || n.src; } catch (x4) { continue; }
      if (!/^https?:/i.test(av) && !/^data:image\/(png|jpe?g|gif|webp|bmp);base64,/i.test(av)) continue;
    } else if (an === 'style') {
      if (wnSerBadCss.test(av)) continue;
      style = av; continue;
    }
    s += ' ' + an + '="' + wnEscA(av) + '"';
  }
  // 웹메일의 글꼴 서식(줄바꿈 유지)은 따라오지 않으므로, 줄바꿈을 그대로 보여 주던 곳은 표시해 둔다(일반 글 메일)
  var keep = cs && /^pre/.test(cs.whiteSpace) ? 'pre' : '';
  if (keep !== (pre || '') && tag !== 'PRE') style = (style ? style.replace(/;\s*$/, '') + ';' : '') + 'white-space:' + (keep ? 'pre-wrap' : 'normal');
  if (tag === 'PRE') keep = 'pre';
  if (style) s += ' style="' + wnEscA(style) + '"';
  out.s.push(s + '>'); out.n += s.length;
  if (tag === 'IMG') out.imgs++;
  if (wnSerVoid.test(tag)) return;
  for (c = n.firstChild; c; c = c.nextSibling) wnSer(c, w, out, keep);
  out.s.push('</' + name + '>');
}
// 본문 아래에 한 번 더 붙는 도구 줄(답장·삭제 … 글자뿐인 묶음)인지. 본문으로 옮기지 않는다.
var wnBarWords = /전체답장|답장|전달|완전삭제|삭제|수신거부|스팸신고|스팸차단|이동\/복사|이동|복사|추가기능|인쇄|목록|이전|다음|맨위로|위로|새로고침|[|▲▼△▽·]/g;
function wnIsBar(n){
  if (n.nodeType !== 1) return false;
  var t = wnNorm(n.textContent);
  return t.length > 1 && t.length < 80 && t.replace(wnBarWords, '') === '' && !n.querySelector('img,iframe,table');
}
// start 뒤에 오는 것을 pane 끝까지 문서 순서대로 옮긴다(표의 줄 사이에서 시작하면 표 꼴을 지켜 준다).
function wnSerAfter(start, pane, w, out){
  for (var cur = start; cur && cur !== pane; cur = cur.parentNode) {
    var par = cur.parentNode, pt = par && par.tagName ? String(par.tagName).toUpperCase() : '';
    var open = '', close = '';
    if (/^(TBODY|THEAD|TFOOT|TABLE)$/.test(pt)) { open = '<table>'; close = '</table>'; }
    else if (pt === 'TR') { open = '<table><tr>'; close = '</tr></table>'; }
    else if (pt === 'DL') { open = '<dl>'; close = '</dl>'; }
    var mark = out.s.length;
    for (var nx = cur.nextSibling; nx; nx = nx.nextSibling) if (!wnIsBar(nx)) wnSer(nx, w, out, '');
    if (open && out.s.length > mark) { out.s.splice(mark, 0, open); out.s.push(close); }
  }
}
// 열어 둔 메일 한 통을 읽는다. 아무것도 누르거나 바꾸지 않는다.
// 결과 st: 'ok' | 'list'(메일 목록이 보임 — 아직 열리지 않음) | 'nomail'(메일 읽기 화면을 못 찾음) | 'nobody'(본문이 비어 있음)
function wnReadMail(subject){
  var R = { st: 'nomail' };
  if (wnListTables(window, 0, []).length) { R.st = 'list'; return R; }
  var ws = wnNorm(subject), m = wnMailView(window, 0), pane = m ? wnMailPane(m) : null, w, start = null, alt = null;
  if (pane) { R.mode = 'label'; w = m.w; }
  else {
    var sj = ws.length >= 2 ? wnMailBySubject(window, 0, ws) : null;
    if (!sj) return R;
    w = sj.w; pane = wnPaneOf(sj.el, w.document);
    if (pane === sj.el) return R;
    R.mode = 'subject'; start = sj.el;
  }
  R.match = !ws || wnNorm(pane.innerText || pane.textContent).indexOf(ws.substring(0, 12)) >= 0;
  R.from = ''; R.to = ''; R.cc = ''; R.date = '';
  if (R.mode === 'label') {
    var h = wnMailHead(m, pane);
    R.from = h.from; R.to = h.to; R.cc = h.cc; R.date = h.date; R.labels = h.labels;
    start = h.last; alt = h.lastUnit;
  }
  function run(from){
    var out = { s: [], n: 0, text: 0, imgs: 0, frames: 0, cut: false, pending: false };
    if (from) wnSerAfter(from, pane, w, out);
    return out;
  }
  var out = run(start);
  if (!out.text && !out.imgs && alt) { out = run(alt); R.mode = 'label2'; }
  R.pending = out.pending || w.document.readyState !== 'complete';
  R.textLen = out.text; R.imgs = out.imgs; R.frames = out.frames; R.cut = out.cut;
  if (!out.text && !out.imgs) { R.st = 'nobody'; return R; }
  R.st = 'ok';
  R.html = out.s.join('');
  R.base = '';
  try { R.base = w.location.protocol + '//' + w.location.host + '/'; } catch (x) { }
  return R;
}
