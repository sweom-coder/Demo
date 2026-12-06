// 읽기 맞춤 상태를 알려 준다(앱이 1초마다 확인). 켜져 있으면 뒤늦게 뜬 그림·칸도 폭에 맞춘다.
// 결과: 'on' 켜져 있음 | 'stale' 메일은 열려 있는데 맞춤이 풀림(화면이 새로 그려짐) | 'gone' 메일 읽기 화면이 아님(목록·글 쓰는 화면 등)
function main(){
  var m = wnOpenMail(window, 0);
  if (!m || wnEditing(window, 0)) return 'gone';   // 답장·전달 등 글 쓰는 화면이 되면 원래 배치로 돌린다
  var d = m.w.document, pane = d.querySelector('.wn-rd-pane');
  if (!d.getElementById('wn-reader-style') || !pane || !pane.contains(m.from)) return 'stale';
  wnReaderFit(pane, m.w);
  return 'on';
}
