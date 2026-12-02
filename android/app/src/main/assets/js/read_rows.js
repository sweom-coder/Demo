// 화면에 보이는 메일 목록 줄(칸별 글자·안읽음 표시)을 읽는다. 메일을 열거나 누르지 않는다.
function main(){
  var out = []; wnScanRows(window, 0, out);
  return out.slice(0, 40).map(function(r){ return { t: r.t, c: r.c, u: r.u }; });
}
