// 메일함 목록에서 이름이 같은 메일함을 눌러 그 메일함의 목록을 띄운다(최상위 페이지는 이동하지 않음).
// 메일 작성 중이면 누르지 않는다. 결과: 'ok' | 'editing' | 'notree' | 'notfound'
function main(name){
  if (wnEditing(window, 0)) return 'editing';
  var root = wnTree(window, 0);
  if (!root) return 'notree';
  var want = wnNorm(name);
  if (!want) return 'notfound';
  function matches(el){
    var x = wnNorm(el.textContent).replace(/^[\-·•▶▷+└├]+/, '');
    if (!x || x.length > want.length + 12) return false;
    var c = [x, x.replace(/\(?\d{1,5}\)?$/, '')];   // 뒤에 붙은 안읽은 수 제외
    for (var i = 0; i < c.length; i++) {
      if (c[i] === want) return true;
      var m = /^\d{1,2}[.)]?(.+)$/.exec(c[i]);       // "1 국토부" 처럼 앞에 번호가 붙은 이름
      if (m && m[1] === want) return true;
    }
    return false;
  }
  var els = root.querySelectorAll('*'), hit = null;
  for (var i = 0; i < els.length && !hit; i++) {
    var e = els[i];
    if (!wnShown(e) || !matches(e)) continue;
    var deeper = false;
    for (var c = 0; c < e.children.length; c++) if (matches(e.children[c])) { deeper = true; break; }
    if (!deeper) hit = e;
  }
  if (!hit && matches(root)) hit = root;
  if (!hit) return 'notfound';
  var a = hit.closest ? hit.closest('a') : null;   // 이름만 감싼 링크면 그 링크를 누른다
  if (a && root.contains(a) && matches(a)) hit = a;
  hit.click();
  return 'ok';
}
