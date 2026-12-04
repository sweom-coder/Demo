// 화면에서 가장 큰 글 입력 칸(메일 본문 편집기)의 위치를 찾는다. 아무것도 누르거나 바꾸지 않는다.
// 결과: { x, y, w, h, vw } (문서 기준 CSS 픽셀, vw 는 화면 폭) 또는 null
function main(){
  var best = null;
  function consider(r, ox, oy){
    var a = r.width * r.height;
    if (r.width > 60 && r.height > 30 && (!best || a > best.a)) best = { a: a, x: r.left + ox, y: r.top + oy, w: r.width, h: r.height };
  }
  function walk(w, ox, oy, depth){
    var d; try { d = w.document; if (!d || !d.body) return; } catch (e) { return; }
    var els = d.querySelectorAll('textarea,[contenteditable=""],[contenteditable=true]');
    for (var i = 0; i < els.length; i++) if (wnShown(els[i])) consider(els[i].getBoundingClientRect(), ox, oy);
    var fr = d.querySelectorAll('iframe,frame');
    for (var j = 0; j < fr.length; j++) {
      var r = fr[j].getBoundingClientRect(), cw, cd;
      try { cw = fr[j].contentWindow; cd = cw.document; } catch (e2) { continue; }
      if (!cd || r.width <= 0 || r.height <= 0) continue;
      if (cd.designMode === 'on' || (cd.body && cd.body.isContentEditable)) consider(r, ox, oy);
      else if (depth < 4) walk(cw, ox + r.left, oy + r.top, depth + 1);
    }
  }
  walk(window, 0, 0, 0);
  if (!best) return null;
  return { x: best.x + (window.pageXOffset || 0), y: best.y + (window.pageYOffset || 0), w: best.w, h: best.h,
           vw: (document.documentElement && document.documentElement.clientWidth) || window.innerWidth || 0 };
}
