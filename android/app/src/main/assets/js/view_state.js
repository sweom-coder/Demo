// 지금 웹메일 화면이 무엇을 보여 주는지 알려 준다. 아무것도 누르거나 바꾸지 않는다.
// 결과: 'list' 메일 목록 표가 보임 | 'mail' 메일 한 통을 열어 둠 | 'other'
function main(){
  if (wnListTables(window, 0, []).length) return 'list';
  return wnMailView(window, 0) ? 'mail' : 'other';
}
