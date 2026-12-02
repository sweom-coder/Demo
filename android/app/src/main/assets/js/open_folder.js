// 메일함 목록에서 이름이 같은 메일함을 눌러 그 메일함의 목록을 띄운다(최상위 페이지는 이동하지 않음).
// 메일 작성 중이면 누르지 않는다. 결과: 'ok' | 'editing' | 'notree' | 'notfound'
function main(name){
  if (wnEditing(window, 0)) return 'editing';
  if (!wnTree(window, 0)) return 'notree';
  var hit = wnFindFolder([name]);
  if (!hit) return 'notfound';
  wnClick(hit);
  return 'ok';
}
