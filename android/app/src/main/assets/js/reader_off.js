// 읽기 맞춤을 끈다: reader_on 이 붙인 표시(class)와 style 을 모든 프레임에서 지워 원래 화면으로 되돌린다.
// 결과: 되돌린 문서가 있으면 true
function main(){
  var any = false;
  (function walk(w, depth){
    try { if (wnReaderClear(w.document)) any = true; } catch (e) { }
    if (depth < 4) for (var j = 0; j < w.frames.length; j++) walk(w.frames[j], depth + 1);
  })(window, 0);
  return any;
}
