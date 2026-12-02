// 지정한 하위 프레임만 새로고침한다. 최상위 문서는 절대 새로고침하지 않으며(강제 로그아웃 방지),
// 프레임이 그 사이 다른 화면으로 바뀌었거나 메일 작성 편집기가 열려 있으면 건드리지 않는다.
// path: frames 번호 경로("0", "0.1"), pathname: 그 프레임에 있어야 할 주소 경로. 결과: true | false | 'editing'
function main(path, pathname){
  if (!path) return false;
  var w = window, parts = path.split('.');
  for (var i = 0; i < parts.length; i++) { w = w.frames[+parts[i]]; if (!w) return false; }
  if (w === window) return false;
  try {
    if (pathname && w.location.pathname !== pathname) return false;
    if (wnEditing(w, 0)) return 'editing';
    w.location.reload();
    return true;
  } catch (e) { return false; }
}
