// 로그인 화면에서 사용자가 직접 넣은 아이디·비밀번호를 앱에 알려 준다(설정에서 '로그인 정보 저장'을 켠 경우에만 실행).
// 앱은 로그인에 성공한 뒤에만 그 값을 휴대폰 안에 암호화해 저장한다. 값을 바꾸거나 누르지 않는다.
// 결과: 'ok' 지켜보기 시작 | 'watching' 이미 지켜보는 중 | 'noform' 로그인 칸 없음
function main(){
  var f = wnLoginForm(window, 0);
  if (!f) return 'noform';
  var d = f.id.ownerDocument;
  function tell(){
    try { var g = wnLoginForm(window, 0); if (g && g.pw.value) WnLogin.note(String(g.id.value || ''), String(g.pw.value), g.sig); } catch (x) { }
  }
  if (d.__wnLoginWatch) { tell(); return 'watching'; }
  d.__wnLoginWatch = true;
  var types = ['input', 'change', 'keydown', 'keyup', 'click', 'submit', 'blur'];
  for (var i = 0; i < types.length; i++) d.addEventListener(types[i], tell, true);
  tell();
  return 'ok';
}
