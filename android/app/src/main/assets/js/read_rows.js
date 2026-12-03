// 화면에 보이는 메일 목록 줄(칸별 글자·안읽음 표시)을 읽는다. 메일을 열거나 누르지 않는다.
// tableOnly '1': 이 웹메일의 목록 표 안에서만 읽는다(앱이 목록 표를 한 번 확인한 뒤).
// 결과: 줄 배열, 또는 목록이 아닌 화면(메일 한 통을 열어 둔 화면 등)이면 'mailview'
function main(tableOnly){
  var out = []; wnScanRows(window, 0, out, tableOnly === '1');
  if (out.mailview) return 'mailview';   // 메일 한 통을 열어 둔 화면: 목록이 아니다
  return out.slice(0, 60).map(function(r){ return { t: r.t, c: r.c, u: r.u }; });
}
