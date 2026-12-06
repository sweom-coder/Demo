// 저장해 둔 아이디·비밀번호를 로그인 화면의 칸에 채운다. 로그인 버튼은 누르지 않는다(누르는 것은 사용자).
// 비밀번호 칸에 이미 글자가 있거나, 아이디 칸에 다른 아이디가 들어 있으면 건드리지 않는다.
// 결과: 'ok' | 'hasvalue' | 'otherid' | 'noform'
function main(id, pw){
  var f = wnLoginForm(window, 0);
  if (!f) return 'noform';
  if (f.pw.value) return 'hasvalue';
  if (f.id.value && f.id.value !== id) return 'otherid';
  function set(el, v){
    var p = null;
    try { p = Object.getOwnPropertyDescriptor(el.ownerDocument.defaultView.HTMLInputElement.prototype, 'value'); } catch (x) { }
    if (p && p.set) p.set.call(el, v); else el.value = v;
    var types = ['input', 'change'];
    for (var i = 0; i < types.length; i++) { try { el.dispatchEvent(new (el.ownerDocument.defaultView.Event)(types[i], { bubbles: true })); } catch (x2) { } }
  }
  if (f.id.value !== id) set(f.id, id);
  set(f.pw, pw);
  return 'ok';
}
