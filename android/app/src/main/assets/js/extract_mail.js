// 열어 둔 메일 한 통의 보낸 사람·받는 사람·본문을 읽어 앱의 읽기 화면에 넘긴다.
// 사용자가 앱 목록(또는 알림)에서 그 메일을 눌렀을 때만 실행한다. 아무것도 누르거나 바꾸지 않는다.
// 읽은 내용은 앱 화면에 보여 주는 데만 쓰며, 앱은 이를 저장하거나 밖으로 보내지 않는다.
// 결과: { st: 'ok', from, to, cc, date, html, base, cut, pending, … } | { st: 'list' | 'nomail' | 'nobody' }
function main(subject){
  try { return wnReadMail(subject); } catch (x) { return { st: 'error', err: String(x).substring(0, 120) }; }
}
