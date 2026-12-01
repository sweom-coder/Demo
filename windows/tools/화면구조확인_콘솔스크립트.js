// 업무메일 알리미 - 웹메일 화면 구조 확인용 (크롬 F12 → Console 탭에 붙여넣고 Enter)
// 메일 제목·본문은 출력하지 않는다. 화면 제목, 프레임 구조(경로·주소), '안읽은 메일 수' 후보만 보여준다.
// 결과는 클립보드에도 복사되므로 채팅에 그대로 붙여넣으면 된다.
(() => {
  const kw = [/안\s*읽은\s*메일/, /안\s*읽은/, /읽지\s*않은/, /받은\s*편지함/, /받은\s*메일함/, /새\s*메일/, /미확인/, /unread/i, /inbox/i];
  const lines = ['제목: ' + document.title, '최상위 주소: ' + location.pathname];
  const found = [];
  (function scan(w, path, depth) {
    let d;
    try { d = w.document; } catch (e) { lines.push('프레임 [' + path + '] (다른 도메인)'); return; }
    const name = (w.name ? ' name=' + w.name : '');
    lines.push('프레임 [' + (path || '최상위') + ']' + name + ' ' + w.location.pathname + ' (하위 ' + w.frames.length + '개)');
    const text = d.body ? d.body.innerText : '';
    for (const k of kw) {
      const re = new RegExp(k.source + '[^\\d\\n]{0,10}?(?:\\n[^\\d\\n]{0,4}?)?(\\d{1,5})', k.flags + 'g');
      let m; while ((m = re.exec(text)) && found.length < 30) found.push('[' + (path || '최상위') + '] ' + m[0].replace(/\s+/g, ' '));
    }
    if (depth < 4) for (let i = 0; i < w.frames.length; i++) scan(w.frames[i], path === '' ? String(i) : path + '.' + i, depth + 1);
  })(window, '', 0);
  const tm = document.title.match(/\((\d{1,5})\)/);
  if (tm) found.unshift('[창 제목] (' + tm[1] + ')');
  lines.push('후보: ' + (found.length ? '\n  ' + found.join('\n  ') : '없음'));
  const result = lines.join('\n');
  console.log(result);
  try { copy(result); console.log('→ 클립보드에 복사됨'); } catch (e) { }
})();
