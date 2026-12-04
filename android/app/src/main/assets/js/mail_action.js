// 열어 둔 메일의 [답장]·[전달] 버튼을 누른다(사용자가 앱의 읽기 화면에서 그 버튼을 눌렀을 때만 실행).
// 'check' 는 누르지 않고 그 메일이 열려 있는지만 본다. 삭제·수신거부 등 다른 버튼은 이 스크립트로 누를 수 없다.
// 글자가 정확히 '답장'·'전달'인 보이는 버튼만, 그것도 '보낸사람' 이름표(없으면 제목 줄)보다 앞(위쪽 도구 줄)에 있는 것을 먼저 고른다.
// 결과: 'ok' | 'editing' | 'nomail' | 'other'(다른 메일이 열려 있음) | 'nobutton' | 'unsafe'
function main(kind, subject){
  if (kind !== '답장' && kind !== '전달' && kind !== 'check') return 'unsafe';
  if (wnEditing(window, 0)) return 'editing';
  var ws = wnNorm(subject), m = wnOpenMail(window, 0), pane = m ? wnMailPane(m) : null, w = m ? m.w : null, ref = m ? m.from : null;
  if (!pane && ws.length >= 2 && !wnListTables(window, 0, []).length) {     // 이름표를 못 찾는 화면: 제목 줄로 대신 찾는다
    var sj = wnMailBySubject(window, 0, ws);
    if (sj) { pane = wnPaneOf(sj.el, sj.w.document); if (pane === sj.el) pane = null; w = sj.w; ref = sj.el; }
  }
  if (!pane) return 'nomail';
  if (ws && wnNorm(pane.innerText || pane.textContent).indexOf(ws.substring(0, 12)) < 0) return 'other';
  if (kind === 'check') return 'ok';
  var d = w.document, tree = wnTree(w, 0);
  var els = d.querySelectorAll('a,button,input[type=button],span,li,td,div,em,strong,b,p,img'), before = null, after = null;
  for (var i = 0; i < els.length; i++) {
    var e = els[i];
    if (!wnShown(e) || (tree && tree.contains(e))) continue;
    var t = e.tagName === 'INPUT' ? e.value : (e.tagName === 'IMG' ? (e.alt || e.title) : e.textContent);
    if (wnNorm(t) !== kind) continue;
    if (e.compareDocumentPosition(ref) & 4) before = e;           // 이름표(없으면 제목 줄)가 이 요소 뒤에 온다 = 위쪽 도구 줄
    else if (!after && pane.contains(e)) after = e;
  }
  // 같은 글자를 품은 요소들 가운데 문서 순서로 마지막(가장 안쪽)을 누른다 — 누름은 겉의 링크로 전달된다
  var hit = before || after;
  if (!hit) return 'nobutton';
  wnClick(hit);
  return 'ok';
}
