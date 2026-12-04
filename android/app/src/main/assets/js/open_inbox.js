// 메일함 목록에서 '받은메일함'을 눌러 목록을 받은메일함으로 돌려놓는다(최상위 페이지는 이동하지 않음).
// 메일 작성 중이면 누르지 않는다. 결과: 'ok' | 'editing' | 'notfound'
function main(){
  if (wnEditing(window, 0)) return 'editing';
  var hit = wnFindFolder(['받은메일함', '받은편지함']);
  if (!hit) return 'notfound';
  wnClick(hit);
  return 'ok';
}
