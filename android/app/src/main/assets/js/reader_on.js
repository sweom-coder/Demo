// 읽기 맞춤: 열어 둔 메일(읽기 화면)을 휴대폰 폭에 맞춰 보여 준다.
// 메일함 목록 등 옆의 것을 잠시 가리고(display:none), 메일이 든 영역을 화면 폭에 맞게 키운다(CSS zoom).
// 웹메일의 내용·버튼은 그대로이고 누르는 것도 없다. 본문을 앱으로 가져오지 않는다. reader_off 가 모두 되돌린다.
// target: 맞출 폭(CSS 픽셀, 휴대폰 화면 폭). 결과: 'ok' | 'nomail' | 'editing'
function main(target){
  if (wnEditing(window, 0)) return 'editing';
  var m = wnOpenMail(window, 0);
  if (!m) return 'nomail';
  var w = m.w, d = w.document, anchor = wnTreeAnchor(d);
  // 메일 영역: '보낸사람' 이름표에서 위로 올라가되, 메일함 목록을 품게 되기 직전까지
  var pane = m.from;
  while (pane.parentElement && pane.parentElement !== d.body && pane.parentElement !== d.documentElement &&
         !(anchor && pane.parentElement.contains(anchor))) pane = pane.parentElement;
  if (pane === m.from || !pane.contains(m.to)) return 'nomail';

  wnReaderClear(d);
  var docW = d.documentElement.clientWidth || w.innerWidth || 0, t = parseFloat(target) || 0;
  var k = t > 100 && docW > t * 1.15 ? Math.min(docW / t, 4) : 1;
  var st = d.createElement('style');
  st.id = 'wn-reader-style';
  st.textContent =
    '.wn-rd-hide{display:none!important}' +
    '.wn-rd-chain,.wn-rd-pane{position:static!important;float:none!important;min-width:0!important;max-width:none!important;height:auto!important;' +
      'min-height:0!important;max-height:none!important;margin:0!important;border:0!important;overflow:visible!important;transform:none!important;display:block!important}' +
    '.wn-rd-chain{width:auto!important;padding:0!important}' +
    'html.wn-rd-root,html.wn-rd-root>body{width:auto!important;min-width:0!important;height:auto!important;min-height:0!important;overflow:auto!important;margin:0!important;padding:0!important}' +
    '.wn-rd-pane{zoom:' + k.toFixed(3) + '!important;width:' + Math.floor(docW / k) + 'px!important;box-sizing:border-box!important;padding:0 6px 24px!important}' +
    '.wn-rd-pane img{max-width:100%!important}' +
    '.wn-rd-fit{height:auto!important}' +
    '.wn-rd-open{height:auto!important;max-height:none!important;overflow:visible!important}' +
    '.wn-rd-wide{width:100%!important;min-width:0!important;max-width:100%!important;box-sizing:border-box!important}';
  (d.head || d.documentElement).appendChild(st);
  d.documentElement.classList.add('wn-rd-root');
  // 메일 영역에서 body 까지 올라가며, 지금 보이는 옆 요소를 가린다(숨어 있던 창·메뉴는 건드리지 않는다)
  pane.classList.add('wn-rd-pane');
  for (var cur = pane; cur.parentElement && cur !== d.body; cur = cur.parentElement) {
    var sib = cur.parentElement.children;
    for (var i = 0; i < sib.length; i++) {
      var s = sib[i];
      if (s === cur || /^(SCRIPT|STYLE|LINK|META|TITLE|HEAD)$/.test(s.tagName) || !wnShown(s)) continue;
      s.classList.add('wn-rd-hide');
    }
    if (cur.parentElement !== d.body) cur.parentElement.classList.add('wn-rd-chain');
  }
  wnReaderFit(pane, w);
  try { w.scrollTo(0, 0); window.scrollTo(0, 0); } catch (x) { }
  return 'ok';
}
