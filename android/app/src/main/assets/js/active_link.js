// 방금 누른 링크(첨부파일 이름)의 글자. 클릭한 링크는 포커스를 받으므로, 프레임 안쪽까지 따라 들어가 찾는다.
(function(){
  try {
    var d = document, el = d.activeElement, depth = 0;
    while (el && depth < 6 && (el.tagName === 'IFRAME' || el.tagName === 'FRAME')) {
      try { d = el.contentDocument; el = d.activeElement; } catch (e) { break; }
      depth++;
    }
    if (!el || el === d.body || el === d.documentElement) return '';
    var a = (el.closest && el.closest('a,button')) || el;
    return ((a.innerText || a.title || a.getAttribute('download') || '') + '').trim().substring(0, 300);
  } catch (e) { return ''; }
})()
