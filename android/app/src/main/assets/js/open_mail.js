// 지금 보이는 메일 목록에서 보낸 사람·제목이 같은 줄을 찾아 제목을 누른다(사용자가 앱 목록에서 그 메일을 눌렀을 때만 실행).
// 제목 글자가 들어 있는 가장 작은 요소 자신만 누른다 — 줄 안의 '삭제' 같은 다른 링크는 건드리지 않는다.
// 결과: 'ok' | 'editing' | 'notfound' | 'unsafe'
function main(sender, subject, date){
  if (wnEditing(window, 0)) return 'editing';
  var ws = wnNorm(subject), wf = wnNorm(sender), wd = wnNorm(date);
  if (!ws) return 'notfound';
  var rows = []; wnScanRows(window, 0, rows);
  var hit = null;
  for (var i = 0; i < rows.length; i++) {
    var x = wnNorm(rows[i].e.innerText || rows[i].e.textContent);
    if (x.indexOf(ws) < 0 || (wf && x.indexOf(wf) < 0)) continue;
    if (!hit) hit = rows[i].e;
    if (wd && x.indexOf(wd) >= 0) { hit = rows[i].e; break; }
  }
  if (!hit) return 'notfound';
  var el = hit, moved = true;
  while (moved) {
    moved = false;
    for (var c = 0; c < el.children.length; c++) {
      var ch = el.children[c];
      if (wnShown(ch) && wnNorm(ch.textContent).indexOf(ws) >= 0) { el = ch; moved = true; break; }
    }
  }
  if (/^(삭제|완전삭제|스팸신고|수신거부|차단)$/.test(wnNorm(el.textContent))) return 'unsafe';
  wnClick(el);
  return 'ok';
}
