// 업무메일 알리미 - 웹메일 화면 구조 확인용 (크롬 개발자도구 콘솔에 붙여넣기)
// 메일 본문·제목은 출력하지 않고, 화면 제목·주소 경로·프레임 구조·'안읽은 메일 수' 후보만 보여준다.
// 결과는 클립보드에도 복사되므로, 채팅에 그대로 붙여넣으면 된다.
(() => {
  const kw = [/안\s*읽은\s*메일/, /안\s*읽은/, /읽지\s*않은/, /받은\s*편지함/, /받은\s*메일함/, /새\s*메일/, /미확인/, /unread/i, /inbox/i];
  let title = document.title, body = '', frames = [], pw = false;
  (function scan(w, depth) {
    try {
      const d = w.document;
      body += '\n' + (d.body ? d.body.innerText : '');
      frames.push(w.location.pathname);
      if (d.querySelector('input[type=password]')) pw = true;
    } catch (e) { frames.push('(다른 도메인 프레임)'); }
    if (depth < 3) for (let i = 0; i < w.frames.length; i++) scan(w.frames[i], depth + 1);
  })(window, 0);
  const hay = title + '\n' + body, found = [];
  const tm = title.match(/\((\d{1,5})\)/);
  if (tm) found.push('창 제목 (' + tm[1] + ')');
  for (const k of kw) {
    const re = new RegExp(k.source + '[^\\d\\n]{0,10}?(?:\\n[^\\d\\n]{0,4}?)?(\\d{1,5})', k.flags + 'g');
    let m; while ((m = re.exec(hay)) && found.length < 20) found.push(m[0].replace(/\s+/g, ' '));
  }
  const result = [
    '제목: ' + title,
    '주소 경로: ' + location.pathname + (location.hash ? ' ' + location.hash.split('?')[0] : ''),
    '프레임: ' + frames.join(', '),
    '비밀번호칸: ' + (pw ? '있음' : '없음'),
    '후보: ' + (found.join(' | ') || '없음'),
  ].join('\n');
  console.log(result);
  try { copy(result); console.log('→ 클립보드에 복사됨'); } catch (e) { }
})();
