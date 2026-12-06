// 화면 읽기 진단: 앱이 웹메일 화면을 어떻게 보고 있는지 '구조'만 뽑는다. 아무것도 누르거나 바꾸지 않는다.
// 글자는 가린다(한글 → 가, 영문 → a, 긴 숫자 → 0). 그대로 두는 것은 날짜·시각·크기·"N/M통"·짧은 숫자와,
// 읽기에 쓰는 낱말(받은메일함·삭제 등)·사용자가 고른 메일함 이름(keepCsv)뿐이다. 보낸 사람·제목·주소는 남지 않는다.
function main(keepCsv){
  var keep = ['받은메일함', '받은편지함', '보낸메일함', '보낸편지함', '임시보관함', '휴지통', '스팸메일함', '내게쓴메일함', '메일쓰기', '내게쓰기',
    '골라보기', '수신확인', '삭제', '처음', '이전', '다음', '마지막', '오늘', '어제', '오전', '오후', '보낸사람', '보낸 사람', '받는사람', '제목', '날짜',
    '받은날짜', '크기', '안읽음', '안읽은', '전체', '메일함', '통'].concat(keepCsv ? keepCsv.split(',') : []);
  var esc = [];
  for (var i = 0; i < keep.length; i++) { var k = keep[i].trim(); if (k) esc.push(k.replace(/[.*+?^${}()|[\]\\\/]/g, '\\$&')); }
  esc.sort(function(a, b){ return b.length - a.length; });
  var tok = new RegExp(
    '\\d{2,4}[\\/.\\-]\\d{1,2}[\\/.\\-]\\d{1,2}|\\d{1,2}[\\/.\\-]\\d{1,2}(?=\\s+\\d{1,2}:\\d{2})|\\d{1,2}:\\d{2}(?::\\d{2})?' +
    '|\\d+(?:\\.\\d+)?\\s?(?:bytes?|[KMG]B?|B)\\b|\\d[\\d,]*\\s*\\/\\s*[\\d,]+|(?<![\\d\\-.,])\\b\\d{1,4}\\b(?![\\-.,]?\\d)|' + esc.join('|'), 'gi');
  function plain(s){
    return s.replace(/[가-힣ㄱ-ㅎㅏ-ㅣ]/g, '가').replace(/[A-Za-z]/g, 'a').replace(/\d/g, '0').replace(/[㐀-鿿]/g, '漢')
            .replace(/(가{4})가+/g, '$1…').replace(/(a{4})a+/g, '$1…').replace(/(0{4})0+/g, '$1…');
  }
  function mask(s, max){
    s = String(s || '').replace(/\s+/g, ' ').trim();
    var out = '', last = 0, m; tok.lastIndex = 0;
    while ((m = tok.exec(s))) {
      if (m[0] === '') { tok.lastIndex++; continue; }
      out += plain(s.substring(last, m.index)) + m[0]; last = m.index + m[0].length;
    }
    out += plain(s.substring(last));
    return out.length > (max || 80) ? out.substring(0, max || 80) + '…' : out;
  }
  function path(e, stop){
    var p = [];
    for (var n = 0; e && e.tagName && n < 6; e = e.parentElement, n++) {
      var c = typeof e.className === 'string' && e.className.trim() ? '.' + e.className.trim().split(/\s+/).slice(0, 2).join('.') : '';
      p.unshift(e.tagName.toLowerCase() + (e.id ? '#' + String(e.id).substring(0, 20) : '') + c);
      if (e === stop) break;
    }
    return p.join('>');
  }
  var R = { ver: 5, top: location.pathname, vw: window.innerWidth, vh: window.innerHeight, vis: document.visibilityState,
            editing: wnEditingWhy(window, 0), frames: [], headers: [], tree: null, strict: 0, loose: 0, rows: [], near: [], text: [], login: null };

  var treeEl = wnTree(window, 0);
  (function walk(w, p, depth){
    var d; try { d = w.document; if (!d) return; } catch (x) { R.frames.push({ p: p, u: '(다른 도메인)' }); return; }
    try {
      var b = d.body, txt = b ? (b.innerText || '') : '', fr = { p: p, u: w.location.pathname, len: txt.length, els: b ? b.getElementsByTagName('*').length : 0,
        tr: d.getElementsByTagName('tr').length, li: d.getElementsByTagName('li').length, dm: d.designMode === 'on', ta: [] };
      var ta = d.querySelectorAll('textarea,[contenteditable=""],[contenteditable=true]');
      for (var i = 0; i < ta.length && fr.ta.length < 6; i++) { var r = ta[i].getBoundingClientRect(); fr.ta.push(ta[i].tagName.toLowerCase() + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) + (ta[i].readOnly ? ' ro' : '')); }
      try { var fe = w.frameElement; if (fe) { var fr2 = fe.getBoundingClientRect(); fr.box = fe.tagName.toLowerCase() + ' ' + Math.round(fr2.width) + 'x' + Math.round(fr2.height); } } catch (x1) { }
      fr.pw = d.querySelectorAll('input[type=password]').length;
      R.frames.push(fr);
      var lines = txt.split('\n');
      for (var l = 0; l < lines.length && R.headers.length < 10; l++) {
        var ln = lines[l].trim();
        if (ln.length < 120 && /\d\s*\/\s*[\d,]+/.test(ln) && !/\d{2,4}[\/.\-]\d{1,2}[\/.\-]\d{1,2}/.test(ln)) R.headers.push('[' + p + '] ' + mask(ln, 100));
      }
      if (treeEl && treeEl.ownerDocument === d) {
        var tl = (treeEl.innerText || '').split('\n'), tt = [];
        for (var a = 0; a < tl.length && tt.length < 30; a++) { var z = tl[a].trim(); if (z) tt.push(mask(z, 40)); }
        R.tree = { p: p, at: path(treeEl), len: (treeEl.innerText || '').length, lines: tt };
        // 메일함 목록 밖의 화면 글자(가린 것) 앞부분: 목록 머리글·줄 모양을 보기 위함
        var all = txt.split('\n'), skip = (treeEl.innerText || '');
        for (var q = 0; q < all.length && R.text.length < 45; q++) {
          var y = all[q].trim();
          if (!y || skip.indexOf(y) >= 0) continue;
          R.text.push(mask(all[q].replace(/\t/g, ' ¦ '), 110));
        }
      }
    } catch (x2) { R.frames.push({ p: p, u: '(읽기 오류) ' + x2 }); }
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) walk(w.frames[j], p === '' ? String(j) : p + '.' + j, depth + 1);
  })(window, '', 0);

  var strict = [], loose = [];
  try { wnScanStrict(window, 0, strict); } catch (x3) { R.strictErr = String(x3); }
  try { wnScanLoose(window, 0, loose, treeEl); } catch (x4) { R.looseErr = String(x4); }
  R.strict = strict.length; R.loose = loose.length;
  var use = strict.length ? strict : loose;
  for (var s = 0; s < use.length && s < 3; s++) {
    var cells = [];
    for (var c = 0; c < use[s].c.length && c < 12; c++) cells.push(mask(use[s].c[c], 40));
    R.rows.push({ at: path(use[s].e), n: use[s].c.length, c: cells, u: use[s].u, t: use[s].c.length ? '' : mask(use[s].t, 120),
                  leaf: use[s].leaf && use[s].leaf !== use[s].e ? path(use[s].leaf, use[s].e) : '' });
  }
  // 줄 안의 모양(요소 이름·class·그림 파일 이름·굵기)과, 줄마다 다른 표시(읽음·안읽음을 가려낼 단서)
  function cls(e){ return typeof e.className === 'string' && e.className.trim() ? '.' + e.className.trim().split(/\s+/).slice(0, 3).join('.') : ''; }
  function bold(e){ try { return parseInt(e.ownerDocument.defaultView.getComputedStyle(e).fontWeight, 10) >= 600; } catch (x) { return false; } }
  function img(e){ return String(e.getAttribute('src') || '').split(/[?#]/)[0].split('/').pop().substring(0, 30); }
  R.shape = []; R.kinds = [];
  if (use.length) try {
    (function dump(e, depth){
      if (R.shape.length >= 28 || depth > 7) return;
      var own = '';
      for (var n = e.firstChild; n; n = n.nextSibling) if (n.nodeType === 3 && (n.nodeValue || '').trim()) own += ' ' + n.nodeValue.trim();
      R.shape.push(new Array(depth + 1).join('  ') + e.tagName.toLowerCase() + cls(e) + (e.tagName === 'IMG' ? ' [' + img(e) + ']' : '') +
        (own ? ' "' + mask(own, 30) + '"' : '') + (own && bold(e) ? ' 굵게' : '') + (wnShown(e) ? '' : ' 숨김'));
      for (var c = 0; c < e.children.length; c++) dump(e.children[c], depth + 1);
    })(use[0].e, 0);
    var seen = {}, order = [];
    for (var q2 = 0; q2 < use.length; q2++) {
      var e2 = use[q2].e, imgs = [], bolds = 0, cl = [], all2 = e2.querySelectorAll('*');
      for (var z2 = 0; z2 < all2.length && z2 < 80; z2++) {
        var x2 = all2[z2];
        if (x2.tagName === 'IMG') { var nm = img(x2); if (nm && imgs.indexOf(nm) < 0) imgs.push(nm); }
        else if (x2.children.length === 0 && (x2.textContent || '').trim() && bold(x2)) bolds++;
        var c2 = cls(x2); if (c2 && cl.indexOf(c2) < 0 && cl.length < 14) cl.push(c2);
      }
      var sig = e2.tagName.toLowerCase() + cls(e2) + ' · 굵은 칸 ' + bolds + ' · 그림 [' + imgs.join(' ') + '] · class ' + cl.join(' ') + ' · 판정 ' + (use[q2].u ? '안읽음' : '읽음');
      if (!seen[sig]) { seen[sig] = 0; order.push(sig); }
      seen[sig]++;
    }
    for (var o2 = 0; o2 < order.length && o2 < 5; o2++) R.kinds.push(seen[order[o2]] + '줄: ' + order[o2]);
  } catch (x6) { R.shapeErr = String(x6); }
  // 줄을 하나도 못 찾았으면: 크기·날짜가 적힌 가장 작은 요소와 그 위쪽 요소들의 모양
  if (!strict.length) (function near(w, depth){
    try {
      var d = w.document, all = d.body ? d.body.getElementsByTagName('*') : [];
      for (var i = 0; i < all.length && R.near.length < 8; i++) {
        var e = all[i], t = (e.textContent || '').trim();
        if (e.children.length || t.length > 30 || !(wnSizeRe.test(t) || wnIsDateCell(t))) continue;
        if (treeEl && treeEl.contains(e)) continue;
        var up = [];
        for (var a = e.parentElement, n = 0; a && a !== d.body && n < 5; a = a.parentElement, n++)
          up.push(a.tagName.toLowerCase() + ' 글자' + (a.textContent || '').length + ' 자식' + a.children.length + (wnMaybeRow(a.textContent || '') ? ' 줄후보' : '') + (wnShown(a) ? '' : ' 숨김'));
        R.near.push({ at: path(e), t: mask(t, 30), shown: wnShown(e), up: up });
      }
      if (depth < 4) for (var j = 0; j < w.frames.length; j++) near(w.frames[j], depth + 1);
    } catch (x) { }
  })(window, 0);

  // 메일 한 통을 열어 둔 화면이면: 이름표 위치, 메일 영역, 그 안의 겉 틀 모양(읽기 맞춤을 맞추는 데 씀). 본문 글자는 가린다
  try {
    var mv = wnMailView(window, 0);
    if (mv) {
      var md = mv.w.document, pn = wnPaneOf(mv.from, md);
      R.mail = { from: path(mv.from), pane: path(pn), paneW: Math.round(pn.getBoundingClientRect().width), docW: md.documentElement.clientWidth,
                 on: !!md.getElementById('wn-reader-style'), shape: [] };
      (function dumpMail(e, depth){
        if (R.mail.shape.length >= 45 || depth > 6) return;
        var cs = mv.w.getComputedStyle(e), r = e.getBoundingClientRect(), own = '';
        for (var n = e.firstChild; n; n = n.nextSibling) if (n.nodeType === 3 && (n.nodeValue || '').trim()) own += ' ' + n.nodeValue.trim();
        if (r.width > 0 || depth === 0)
          R.mail.shape.push(new Array(depth + 1).join('  ') + e.tagName.toLowerCase() + (e.id ? '#' + String(e.id).substring(0, 20) : '') + cls(e) + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) +
            (cs.position !== 'static' ? ' ' + cs.position : '') + (cs.cssFloat !== 'none' ? ' float' : '') + (/(auto|scroll)/.test(cs.overflowY) ? ' 스크롤' : '') +
            (own ? ' "' + mask(own, 16) + '"' : ''));
        if (r.width > 0) for (var c = 0; c < e.children.length && c < 12; c++) dumpMail(e.children[c], depth + 1);
      })(pn, 0);
    }
  } catch (x7) { R.mailErr = String(x7); }

  // 앱 읽기 화면(본문 가져오기)이 이 화면에서 어떻게 되는지: 결과와 길이만 남긴다(본문 글자는 남기지 않는다)
  try {
    if (!wnListTables(window, 0, []).length) {
      var rm = wnReadMail('');
      R.read = { st: rm.st, mode: rm.mode || '', labels: rm.labels || 0, from: (rm.from || '').length, to: (rm.to || '').length, cc: (rm.cc || '').length,
                 text: rm.textLen || 0, html: (rm.html || '').length, imgs: rm.imgs || 0, frames: rm.frames || 0, cut: !!rm.cut, pending: !!rm.pending };
      // 읽기 화면의 이름표·버튼 낱말이 어디에 있는지(낱말 자체는 정해 둔 것뿐이라 메일 내용이 아니다)
      R.words = [];
      (function words(w, depth){
        try {
          var els = w.document.querySelectorAll('th,td,dt,dd,span,label,div,strong,b,em,li,p,a,button');
          for (var i = 0; i < els.length && R.words.length < 24; i++) {
            var e = els[i], t = e.textContent || '';
            if (t.length > 14 || !wnShown(e)) continue;
            t = wnNorm(t).replace(/[:：]$/, '');
            if (!/^(보낸사람|보낸이|보낸분|보내는사람|받는사람|받는이|받는분|참조|제목|답장|전체답장|전달|From|To|Cc|Subject)$/i.test(t)) continue;
            R.words.push(t + ' @ ' + path(e) + ' 자식' + e.children.length);
          }
          if (depth < 4) for (var j = 0; j < w.frames.length; j++) words(w.frames[j], depth + 1);
        } catch (x9) { }
      })(window, 0);
    }
  } catch (x8) { R.readErr = String(x8).substring(0, 120); }

  try { var lf = wnLoginForm(window, 0); if (lf) R.login = { idType: lf.id.type, idName: (lf.id.name || lf.id.id || '').substring(0, 20), pwName: (lf.pw.name || lf.pw.id || '').substring(0, 20) }; } catch (x5) { }
  return R;
}
