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
