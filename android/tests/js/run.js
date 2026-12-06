// 화면 읽기·조작 스크립트(assets/js)를 크롬 엔진에서 시험한다. 앱(Js.call)과 같은 방식으로 스크립트를 조립한다.
// 사용: cd android/tests/js && node run.js   (Playwright 필요)
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const dir = path.join(__dirname, '..', '..', 'app', 'src', 'main', 'assets', 'js');
const read = n => fs.readFileSync(path.join(dir, n + '.js'), 'utf8');
const call = (name, ...args) => '(function(){' + read('rows_lib') + '\n' + read(name) + '\nreturn main(' + args.map(a => JSON.stringify(a)).join(',') + ');})()';
let fail = 0;
const check = (name, ok, detail) => { if (!ok) fail++; console.log(`${ok ? '  OK  ' : '  FAIL'} ${name}${ok ? '' : '\n         ' + JSON.stringify(detail)}`); };
const eq = (name, got, want) => check(name, JSON.stringify(got) === JSON.stringify(want), { got, want });

(async () => {
  const b = await chromium.launch(); const p = await b.newPage({ viewport: { width: 1000, height: 800 } });
  const open = f => p.goto('file://' + path.join(__dirname, f));
  const log = () => p.evaluate(() => { const l = window.log.slice(); window.log.length = 0; return l; });
  const flog = () => p.frames()[1].evaluate(() => { const l = window.log.slice(); window.log.length = 0; return l; });

  // ── 목록 읽기(Windows v0.6.1 과 같은 화면) ──
  const cellsOf = async f => { await open(f); return (await p.evaluate(call('read_rows'))).map(r => (r.u ? 'U ' : 'R ') + r.c.join(' | ')); };
  eq('read_rows: 표, 오늘 메일은 시각만', await cellsOf('table-today.html'),
    ['U ☆ | 홍길동<hong@molit.go.kr> | [첨부] 고시 개정(안) 검토 요청 삭제 | 09:35 | 12.3KB', 'R ☆ | 김정기<jkkim@kotsa.or.kr> | 4차 정기회의 안내 삭제 | 2026/12/01 15:07 | 328.75KB']);
  eq('read_rows: div·span 한 줄', (await cellsOf('div-inline.html')).length, 2);
  const hidden = await cellsOf('div-hidden.html');
  check('read_rows: 숨은 글자 제외', hidden.length === 2 && !hidden.join().includes('숨김'), hidden);

  // ── 실제 화면 구조(읽기 진단으로 확인): table#mailList_b > tr.list_hover > td.td_cont1(보낸 사람·제목) + td.td_cont2(날짜·크기) ──
  eq('read_rows: 날짜·크기 칸(td)이 아니라 그 줄(tr)을 읽음', await cellsOf('crd.html'),
    ["U 홍길동 | '26년 자동차 사이버보안 회의 (12/10 수) | 삭제 | 2026/12/03 06:03 | 50.56KB",
     'R 김정기 | [국토부] 11/23~11/26 출장 결과 보고 | 삭제 | 2026/12/02 18:08 | 243.44KB',
     'R 이영희 | [회신]의견조회 회신 | 삭제 | 2026/12/02 17:43 | 599.81KB']);
  eq('read_rows: 메일이 한 통뿐이어도 그 줄만', await cellsOf('crd-one.html'), ['R 홍길동 | 고시 개정(안) 검토 요청 | 삭제 | 2026/12/01 09:12 | 1.2MB']);
  eq('read_rows: 날짜·크기만 든 묶음(div)에서 줄로 올라감', await cellsOf('div-meta.html'),
    ['R 홍길동 | 첫 번째 제목 | 12/02 18:08 | 12KB', 'R 김정기 | 두 번째 제목 | 12/01 09:00 | 3.5MB']);
  await open('crd.html');
  eq('open_mail: 실제 구조에서 제목 누름', [await p.evaluate(call('open_mail', '김정기', '[국토부] 11/23~11/26 출장 결과 보고', '2026/12/02 18:08')), await log()], ['ok', ['mail2']]);
  eq('open_mail: 굵은 제목(안읽음)도 제목만 누름', [await p.evaluate(call('open_mail', '홍길동', "'26년 자동차 사이버보안 회의 (12/10 수)", '2026/12/03 06:03')), await log()], ['ok', ['mail1']]);
  eq('open_folder: 실제 구조의 메일함 목록', [await p.evaluate(call('open_folder', '국토부')), await log()], ['ok', ['molit']]);
  eq('open_inbox: 실제 구조', [await p.evaluate(call('open_inbox')), await log()], ['ok', ['inbox']]);
  const crdTree = (await p.evaluate(read('extract'))).tree;
  check('extract: 실제 구조에서 메일함 목록만', crdTree && crdTree.x.includes('국토부') && !crdTree.x.includes('김정기'), crdTree);

  // ── 메일 한 통을 열어 둔 화면(읽기 화면): 목록으로 읽지 않는다 / 읽기 맞춤 ──
  await open('crd.html');
  eq('view_state: 목록', await p.evaluate(call('view_state')), 'list');
  eq('reader_on: 목록 화면에서는 아무것도 하지 않음', [await p.evaluate(call('reader_on', '411')), await p.evaluate(() => document.querySelectorAll('[class*=wn-rd]').length)], ['nomail', 0]);
  await open('crd-mail.html');
  eq('view_state: 메일 읽기 화면', await p.evaluate(call('view_state')), 'mail');
  eq('read_rows: 열어 둔 메일의 본문을 목록 줄로 읽지 않음', await p.evaluate(call('read_rows')), 'mailview');
  await open('table-today.html');
  eq('read_rows: 목록 표를 확인한 뒤에는 표가 없는 화면을 목록으로 읽지 않음', await p.evaluate(call('read_rows', '1')), 'mailview');
  await open('crd.html');
  eq('read_rows: 목록 표 안에서만 읽기', (await p.evaluate(call('read_rows', '1'))).length, 3);
  await open('crd-mail.html');
  eq('open_mail: 읽기 화면에서는 줄을 찾지 않음', await p.evaluate(call('open_mail', '수요일', '오후', '3:05')), 'notfound');
  eq('reader_state: 켜기 전', await p.evaluate(call('reader_state')), 'stale');
  const before = await p.evaluate(() => document.body.innerHTML.length);
  eq('reader_on: 읽기 맞춤 켜기', await p.evaluate(call('reader_on', '411')), 'ok');
  const rd = await p.evaluate(() => { const q = s => document.querySelector(s), r = e => e.getBoundingClientRect();
    return { side: q('#sidebar').getClientRects().length, top: q('#top_menu').getClientRects().length, paneLeft: Math.round(r(q('.bx_outview')).left),
      paneW: Math.round(r(q('.bx_outview')).width), docW: document.documentElement.clientWidth, scrollW: document.documentElement.scrollWidth,
      open: getComputedStyle(q('.mail_scroll')).overflowY, bodyW: Math.round(r(q('.mail_body')).width), font: Math.round(r(q('.mail_body p')).height),
      tool: q('.toolbar').getClientRects().length, head: q('.mail_head').getClientRects().length }; });
  check('reader_on: 메일함 목록·위 메뉴는 가리고 메일 영역이 화면 폭에 참', rd.side === 0 && rd.top === 0 && rd.paneLeft === 0 && Math.abs(rd.paneW - rd.docW) <= 3 && rd.tool === 1 && rd.head === 1, rd);
  check('reader_on: 따로 스크롤되던 칸을 펼치고 넓은 본문을 폭에 맞춤(옆으로 넘치지 않음)', rd.open === 'visible' && rd.bodyW <= rd.docW && rd.scrollW <= rd.docW + 3, rd);
  eq('reader_state: 켜짐', await p.evaluate(call('reader_state')), 'on');
  eq('reader_on: 켜진 채로 답장 버튼은 그대로 눌림', [await p.evaluate(() => { document.querySelector('.toolbar a').click(); return 1; }), await log()], [1, ['reply']]);
  eq('reader_off: 끄기', await p.evaluate(call('reader_off')), true);
  const after = await p.evaluate(() => ({ len: document.body.innerHTML.length, cls: document.querySelectorAll('[class*=wn-rd]').length, st: !!document.getElementById('wn-reader-style'),
    side: document.querySelector('#sidebar').getClientRects().length, left: Math.round(document.querySelector('.bx_outview').getBoundingClientRect().left) }));
  check('reader_off: 원래 화면으로 되돌아감', after.cls === 0 && !after.st && after.side === 1 && after.left === 210, { before, after });
  const dgm = await p.evaluate(call('diagnose', '국토부')), dm = JSON.stringify(dgm);
  check('diagnose: 메일 읽기 화면의 영역과 틀 모양', dgm.mail && /bx_outview/.test(dgm.mail.pane) && dgm.mail.shape.some(l => l.includes('div.mail_scroll') && l.includes('스크롤')) && !dgm.mail.on, dgm.mail);
  check('diagnose: 메일 읽기 화면에서도 보낸 사람·본문은 남지 않음', !/Wootaek|임우택|김지성|엄성욱|example|안녕하세요|TARA|陈子凡/.test(dm), dm.substring(0, 1200));
  eq('reader_off: 꺼진 뒤 한 번 더는 할 일 없음', await p.evaluate(call('reader_off')), false);

  // ── 앱 읽기 화면(0.4.3): 열어 둔 메일에서 보낸 사람·받는 사람·본문을 가져온다 ──
  await open('crd.html');
  eq('extract_mail: 메일 목록 화면에서는 읽지 않음', (await p.evaluate(call('extract_mail', '아무 제목'))).st, 'list');
  eq('mail_action: 메일 목록 화면에서는 누르지 않음', [await p.evaluate(call('mail_action', '답장', '')), await log()], ['nomail', []]);
  await open('crd-mail-rich.html');
  const em = await p.evaluate(call('extract_mail', 'FW: 자료 문제 회신 심사'));
  check('extract_mail: 보낸 사람·받는 사람·참조', em.st === 'ok' && em.mode === 'label' && em.match && em.from === 'LIM Wootaek/임우택 <w.lim@example.com>' &&
    em.to === '김지성 <j@example.or.kr>, 박하나 <h@example.or.kr>' && em.cc === '엄성욱 <s@example.or.kr>' && em.labels === 4, { ...em, html: undefined });
  check('extract_mail: 본문만 가져옴(도구 줄·머리 부분·메일함 목록은 빼고)', em.html.includes('안녕하세요.') && em.html.includes('표 안의 글') && em.html.includes('report.pdf') &&
    !/전체답장|완전삭제|수신거부|보낸사람 IP|23\.90|ico_star|받은메일함|국토부|w\.lim|답장|삭제/.test(em.html), em.html);
  check('extract_mail: 본문 속의 "보낸 사람:" 글자는 머리로 보지 않고 본문에 남김', em.html.includes('<b>보낸 사람:</b>') && em.html.includes('陈子凡') && em.html.includes('转发'), em.html);
  check('extract_mail: 스크립트·입력 칸·숨긴 글·끼워 넣는 개체는 버림', !/<script|hacked|<input|<button|<form|<iframe|<object|숨긴글|입력칸|evil\.example/i.test(em.html), em.html);
  check('extract_mail: on… 속성·javascript 주소·위험한 서식은 버림', !/onclick|onerror|steal|javascript:|expression|target=/i.test(em.html) && em.html.includes('스크립트 링크') && em.html.includes('나쁜 서식') && em.html.includes('<p style="color:#333">'), em.html);
  check('extract_mail: 링크·그림 주소는 http(s)·data 그림만', em.html.includes('<a href="https://www.example.com/doc?a=1&amp;b=2">문서 보기</a>') && em.html.includes('src="https://mail.example.or.kr/img/cid1.png"') &&
    em.html.includes('data:image/png;base64,') && !em.html.includes('rel.png') && em.imgs === 3, em.html);
  check('extract_mail: 글자는 그대로(꺾쇠는 글자로)·줄바꿈 유지 표시·표 속성', em.html.includes('&lt;TARA&gt;') && /<div class="plain" style="white-space:pre-wrap">첫째 줄\n둘째 줄<\/div>/.test(em.html) && em.html.includes('<table width="700">') && em.html.includes('bgcolor="#eeeeee"'), em.html);
  check('extract_mail: 화면을 바꾸지 않고 아무것도 누르지 않음', await p.evaluate(() => !document.querySelector('[class*=wn-]') && log.length === 0), em.st);
  eq('extract_mail: 제목이 다르면 알려 줌(match)', (await p.evaluate(call('extract_mail', '전혀 다른 제목의 메일'))).match, false);
  eq('mail_action: 그 메일이 열려 있는지 확인(누르지 않음)', [await p.evaluate(call('mail_action', 'check', 'FW: 자료 문제 회신 심사')), await p.evaluate(call('mail_action', 'check', '전혀 다른 제목의 메일')), await log()], ['ok', 'other', []]);
  eq('mail_action: 삭제 등 다른 버튼은 누를 수 없음', [await p.evaluate(call('mail_action', '삭제', '')), await p.evaluate(call('mail_action', '완전삭제', '')), await p.evaluate(call('mail_action', '전체답장', '')), await log()], ['unsafe', 'unsafe', 'unsafe', []]);
  eq('mail_action: 답장(위쪽 도구 줄의 버튼 하나만)', [await p.evaluate(call('mail_action', '답장', 'FW: 자료 문제 회신 심사')), await log()], ['ok', ['reply']]);
  eq('mail_action: 전달', [await p.evaluate(call('mail_action', '전달', 'FW: 자료 문제 회신 심사')), await log()], ['ok', ['forward']]);
  eq('mail_action: 다른 메일이 열려 있으면 누르지 않음', [await p.evaluate(call('mail_action', '답장', '전혀 다른 제목의 메일')), await log()], ['other', []]);
  const dgr = await p.evaluate(call('diagnose', '국토부')), dr = JSON.stringify(dgr);
  check('diagnose: 앱 읽기 결과는 길이만, 이름표·버튼 낱말의 위치', dgr.read && dgr.read.st === 'ok' && dgr.read.labels === 4 && dgr.read.text > 50 && dgr.read.imgs === 3 &&
    dgr.words.some(l => l.startsWith('보낸사람 @')) && dgr.words.some(l => l.startsWith('답장 @')), [dgr.read, dgr.words]);
  check('diagnose: 본문·보낸 사람은 남지 않음', !/Wootaek|임우택|김지성|박하나|엄성욱|example|안녕하세요|TARA|陈子凡|report/.test(dr), dr.substring(0, 1500));
  await open('crd-mail.html');
  const em0 = await p.evaluate(call('extract_mail', 'FW: 자료 문제 회신 심사'));
  check('extract_mail: 0.4.2 시험 화면', em0.st === 'ok' && em0.from.startsWith('LIM Wootaek') && em0.cc.startsWith('엄성욱') && em0.html.includes('긴 본문') && !em0.html.includes('23.90'), { ...em0, html: undefined });
  // ── 실제 화면(0.4.3 화면 캡처로 확인): dl 안에 dt·dd, '보낸사람' dt 에 접기 단추 글자, 주소 옆에 '주소록에 등록' 등 ──
  await open('crd-mail-dl.html');
  eq('view_state: dl 꼴 메일 읽기 화면', await p.evaluate(call('view_state')), 'mail');
  const dl1 = await p.evaluate(call('extract_mail', '[GRL Korea] EU CRA 대응 관련하여 연락드립니다.'));
  check('extract_mail(dl): 이름표로 읽고 단추 글자·나라 표시는 뺌', dl1.st === 'ok' && dl1.mode === 'label' && dl1.labels === 4 && dl1.from === 'Eunwoo Lim <eunwoo.lim@example.com>' &&
    dl1.to === 'sweom@example.or.kr, 김지성 <j@example.or.kr>' && dl1.cc === '"박하나" <h@example.or.kr>', { ...dl1, html: undefined });
  check('extract_mail(dl): 본문에 머리 정보가 섞이지 않음', dl1.html.includes('안녕하세요, Sungwook 님.') && !/2026\/12\/03|열기\/닫기|주소록|수신거부|52\.101|eunwoo|sweom|박하나|flag_us/.test(dl1.html), dl1.html);
  check('extract_mail(dl): 첨부파일 줄은 본문 위에 남기고, 눈에 안 보이게 해 둔 글자는 뺌', dl1.html.includes('첨부파일') && dl1.html.includes('CRA_안내.pdf') && dl1.html.startsWith('<dl>') &&
    !/숨긴 글자|대체 글자/.test(dl1.html) && dl1.html.includes('<b>보낸사람:</b> someone'), dl1.html);
  eq('extract_mail(dl): 아무것도 누르지 않음', await log(), []);
  await p.evaluate(() => { const dt = document.getElementById('dtfrom'); dt.innerHTML = '<strong>보낸사람</strong><a class="btn_tog"><span class="blind">받는사람 열기/닫기</span></a>'; });
  const dl2 = await p.evaluate(call('extract_mail', '[GRL Korea] EU CRA 대응 관련하여 연락드립니다.'));
  check('extract_mail(dl): 이름표가 한 겹 더 싸여 있어도 같음', dl2.st === 'ok' && dl2.labels === 4 && dl2.from === dl1.from && dl2.to === dl1.to && dl2.html === dl1.html, { ...dl2, html: undefined });
  await p.evaluate(() => { const dt = document.getElementById('dtfrom'); dt.innerHTML = '보낸사람 <a class="btn_tog">열기/닫기</a>'; });
  const dl3 = await p.evaluate(call('extract_mail', '[GRL Korea] EU CRA 대응 관련하여 연락드립니다.'));
  check('extract_mail(dl): 접기 단추 글자가 보이는 꼴이어도 같음', dl3.st === 'ok' && dl3.labels === 4 && dl3.from === dl1.from && dl3.html === dl1.html, { ...dl3, html: undefined });
  eq('mail_action(dl): 전달', [await p.evaluate(call('mail_action', '전달', '[GRL Korea] EU CRA 대응 관련하여 연락드립니다.')), await log()], ['ok', ['forward']]);
  eq('reader_on(dl): 읽기 맞춤도 그대로 동작', [await p.evaluate(call('reader_on', '411')), await p.evaluate(call('reader_off'))], ['ok', true]);
  await open('mail-frame.html'); await p.waitForTimeout(300);
  const ef = await p.evaluate(call('extract_mail', '12월 정기회의 안내'));
  check('extract_mail: 틀(iframe) 안의 본문을 풀어 넣음(dl 꼴 머리 부분)', ef.st === 'ok' && ef.frames === 1 && !ef.pending && ef.from === '홍길동 <hong@example.go.kr>' && ef.to === '엄성욱 <s@example.or.kr>' && ef.date === '2026-12-03 09:10' &&
    ef.html.includes('회의는 12월 10일') && ef.html.includes('<style>.t{color:#036}</style>') && ef.html.includes('font-family:Gulim') && ef.html.includes('보낸사람 : 본문 안의 글자') && !/<script|<iframe|parent\.log/.test(ef.html), ef);
  eq('mail_action: button 꼴 버튼', [await p.evaluate(call('mail_action', '전달', '12월 정기회의 안내')), await log()], ['ok', ['ran', 'forward']]);
  await open('mail-nolabel.html');
  const en = await p.evaluate(call('extract_mail', '12월 정기회의 안내'));
  check('extract_mail: 이름표를 못 찾으면 제목 줄 뒤를 본문으로(대신 읽기)', en.st === 'ok' && en.mode === 'subject' && en.from === '' && en.html.includes('회의는 12월 10일') && en.html.includes('홍길동') && !en.html.includes('삭제'), en);
  eq('extract_mail: 이름표도 제목도 못 찾으면 읽지 않음', [(await p.evaluate(call('extract_mail', '없는 제목'))).st, (await p.evaluate(call('extract_mail', ''))).st], ['nomail', 'nomail']);

  // ── 메일함 열기 ──
  await open('actions.html');
  const tree = (await p.evaluate(read('extract'))).tree;
  check('extract: 사용량 표시가 있어도 메일함 목록 전체를 잡고 메일 목록은 빼기', tree && tree.x.includes('국토부') && tree.x.includes('CSMS') && !tree.x.includes('정기회의'), tree);
  eq('editing: 편집기 없음', await p.evaluate(call('editing')), false);
  eq('open_folder: 번호 붙은 이름("국토부" → "- 1 국토부 2")', [await p.evaluate(call('open_folder', '국토부')), await log()], ['ok', ['folder:molit']]);
  eq('open_folder: 이름 그대로("1 국토부")', [await p.evaluate(call('open_folder', '1 국토부')), await log()], ['ok', ['folder:molit']]);
  eq('open_folder: 비슷한 이름과 구분("국토부 회신")', [await p.evaluate(call('open_folder', '국토부 회신')), await log()], ['ok', ['folder:molit-reply']]);
  eq('open_folder: 괄호 숫자("CSMS 심사(3)")', [await p.evaluate(call('open_folder', 'CSMS 심사')), await log()], ['ok', ['folder:csms']]);
  eq('open_folder: 받은메일함', [await p.evaluate(call('open_folder', '받은메일함')), await log()], ['ok', ['folder:inbox']]);
  eq('open_folder: 없는 메일함은 누르지 않음', [await p.evaluate(call('open_folder', '없는함')), await log()], ['notfound', []]);
  eq('open_folder: 메일 제목에 같은 글자가 있어도 메일함 목록 밖은 누르지 않음', [await p.evaluate(call('open_folder', '4차 정기회의 안내')), await log()], ['notfound', []]);

  // ── 메일 열기: 제목만 누르고 '삭제'는 절대 누르지 않는다 ──
  eq('open_mail: 제목 링크', [await p.evaluate(call('open_mail', '홍길동<hong@molit.go.kr>', '[첨부] 고시 개정(안) 검토 요청', '09:35')), await log()], ['ok', ['open:1']]);
  eq('open_mail: 줄 전체가 누르는 곳인 화면', [await p.evaluate(call('open_mail', '김정기<jkkim@kotsa.or.kr>', '4차 정기회의 안내', '2026/12/01 15:07')), await log()], ['ok', ['open:2']]);
  eq('open_mail: 같은 제목이면 날짜로 구분', [await p.evaluate(call('open_mail', '김정기<jkkim@kotsa.or.kr>', '4차 정기회의 안내', '2026/11/30 10:00')), await log()], ['ok', ['open:3']]);
  eq('open_mail: 목록에 없는 메일', [await p.evaluate(call('open_mail', '없는 사람', '없는 제목', '')), await log()], ['notfound', []]);
  eq('open_mail: 제목이 "삭제"인 메일은 누르지 않음', [await p.evaluate(call('open_mail', '관리자', '삭제', '2026/11/29 10:00')), await log()], ['unsafe', []]);

  // ── 작성 중이면 아무것도 누르지 않는다 ──
  await p.evaluate(() => { const t = document.createElement('textarea'); t.style.width = '300px'; t.style.height = '100px'; document.body.appendChild(t); });
  eq('editing: 편집기 열림', await p.evaluate(call('editing')), true);
  eq('open_folder: 작성 중에는 누르지 않음', [await p.evaluate(call('open_folder', '국토부')), await log()], ['editing', []]);
  eq('open_mail: 작성 중에는 누르지 않음', [await p.evaluate(call('open_mail', '홍길동<hong@molit.go.kr>', '[첨부] 고시 개정(안) 검토 요청', '09:35')), await log()], ['editing', []]);

  // ── 하위 프레임 안의 메일함·목록 ──
  await open('framed.html'); await p.waitForTimeout(200);
  eq('프레임: 목록 읽기', (await p.evaluate(call('read_rows'))).map(r => r.u + ':' + r.c.join('|')), ['true:이순신|회의 자료|26.12.01 14:05|1.1MB']);
  eq('프레임: 메일함 열기', [await p.evaluate(call('open_folder', '국토부')), await flog()], ['ok', ['folder:molit']]);
  eq('프레임: 메일 열기', [await p.evaluate(call('open_mail', '이순신', '회의 자료', '26.12.01 14:05')), await flog()], ['ok', ['open:1']]);

  // ── 입력 칸 찾기 ──
  await open('compose.html'); await p.waitForTimeout(200);
  const ed = await p.evaluate(call('find_editor'));
  check('find_editor: 본문 편집기 위치', ed && Math.round(ed.x) === 40 && Math.round(ed.y) === 300 && Math.round(ed.w) === 702 && ed.vw === 1000, ed);
  eq('editing: designMode 프레임', await p.evaluate(call('editing')), true);
  await open('table-today.html');
  eq('find_editor: 편집기 없음', await p.evaluate(call('find_editor')), null);

  // ── 머리글·크기 칸이 다른 화면: 날짜 칸 기준으로 줄을 찾는다 ──
  await open('loose.html'); await p.waitForTimeout(200);
  eq('read_rows: 크기 칸이 없는 목록', (await p.evaluate(call('read_rows'))).map(r => (r.u ? 'U ' : 'R ') + r.c.join(' | ')),
    ['U 홍길동 | 고시 개정(안) 검토 요청 | 오늘 09:35', 'R 김정기 | 4차 정기회의 안내 | 2026/12/01 15:07']);
  eq('editing: 1px 입력 칸·숨긴 편집기는 작성 중이 아님', await p.evaluate(call('editing')), false);
  eq('open_inbox: 이름 글자를 누름', [await p.evaluate(call('open_inbox')), await log()], ['ok', ['folder:inbox']]);
  eq('open_folder: 누르는 순간(mousedown)에 반응하는 메일함', [await p.evaluate(call('open_folder', '국토부')), await log()], ['ok', ['folder:molit']]);
  eq('open_mail: 크기 칸이 없는 목록', [await p.evaluate(call('open_mail', '김정기', '4차 정기회의 안내', '2026/12/01 15:07')), await log()], ['ok', ['open:2']]);
  await open('actions.html');
  eq('open_inbox: 링크', [await p.evaluate(call('open_inbox')), await log()], ['ok', ['folder:inbox']]);
  await p.evaluate(() => { const t = document.createElement('textarea'); t.style.width = '300px'; t.style.height = '100px'; document.body.appendChild(t); });
  eq('open_inbox: 작성 중에는 누르지 않음', [await p.evaluate(call('open_inbox')), await log()], ['editing', []]);

  // ── 하위 프레임만 새로고침 ──
  await open('framed.html'); await p.waitForTimeout(200);
  const fpath = await p.frames()[1].evaluate(() => { window.mark = 1; return location.pathname; });
  eq('reload_frame: 주소가 다르면 건드리지 않음', await p.evaluate(call('reload_frame', '0', '/other.html')), false);
  eq('reload_frame: 최상위는 새로고침하지 않음', await p.evaluate(call('reload_frame', '', '')), false);
  eq('reload_frame: 하위 프레임 새로고침', await p.evaluate(call('reload_frame', '0', fpath)), true);
  await p.waitForTimeout(300);
  eq('reload_frame: 프레임이 새로 그려짐', await p.frames()[1].evaluate(() => window.mark === undefined), true);

  // ── 읽기 진단: 구조만 남기고 글자는 가린다 ──
  await open('actions.html');
  const dg = await p.evaluate(call('diagnose', '국토부')), dtxt = JSON.stringify(dg);
  check('diagnose: 줄·메일함 목록을 찾음', dg.strict === 4 && dg.tree && dg.tree.lines.some(l => l.includes('국토부')) && dg.headers.some(h => h.includes('받은메일함 34 / 1077')), dg);
  check('diagnose: 보낸 사람·제목·주소는 남지 않음', !/홍길동|김정기|hong|molit|kotsa|고시|정기회의|관리자/.test(dtxt), dtxt.substring(0, 600));
  check('diagnose: 날짜·크기는 그대로', dtxt.includes('2026/12/01 15:07') && dtxt.includes('328.75KB') && dtxt.includes('09:35'), dg.rows);
  await open('loose.html'); await p.waitForTimeout(200);
  const dg2 = await p.evaluate(call('diagnose', ''));
  check('diagnose: 크기 칸이 없는 화면은 날짜 칸 방식과 주변 모양을 알려 줌', dg2.strict === 0 && dg2.loose === 2 && dg2.near.length > 0 && dg2.editing === '', dg2);
  await open('crd.html');
  const dg3 = await p.evaluate(call('diagnose', '국토부')), d3 = JSON.stringify(dg3);
  check('diagnose: 실제 구조에서 줄(tr)과 날짜·크기 칸을 알려 줌', dg3.strict === 3 && dg3.rows[0].n === 5 && /tr\.list_hover/.test(dg3.rows[0].at) && /td\.td_cont2/.test(dg3.rows[0].leaf), dg3.rows);
  check('diagnose: 줄 모양·줄 종류(안읽음 단서)', dg3.shape.some(l => l.includes('td.td_cont1')) && dg3.shape.some(l => l.includes('[ico_star_off.gif]')) && dg3.kinds.length === 3 && dg3.kinds[0].startsWith('1줄: tr.list_hover.unread'), [dg3.shape, dg3.kinds]);
  check('diagnose: 실제 구조에서도 보낸 사람·제목·주소는 남지 않음', !/홍길동|김정기|이영희|hong|molit|사이버보안|출장|의견조회/.test(d3), d3.substring(0, 900));

  // ── 로그인 정보: 채우기는 칸만, 버튼은 누르지 않는다 ──
  await open('login.html');
  eq('login_fill: 아이디·비밀번호 채우기', [await p.evaluate(call('login_fill', 'eom', 'P@ss"w0rd\\')), await p.evaluate(() => [userid.value, passwd.value])], ['ok', ['eom', 'P@ss"w0rd\\']]);
  eq('login_fill: 이미 글자가 있으면 덮어쓰지 않음', await p.evaluate(call('login_fill', 'eom', 'other')), 'hasvalue');
  await p.evaluate(() => { passwd.value = ''; userid.value = 'someone'; });
  eq('login_fill: 다른 아이디가 들어 있으면 채우지 않음', [await p.evaluate(call('login_fill', 'eom', 'pw')), await p.evaluate(() => passwd.value)], ['otherid', '']);
  await open('login.html');
  eq('login_watch: 지켜보기 시작(빈 칸은 알리지 않음)', [await p.evaluate(call('login_watch')), await log()], ['ok', []]);
  await p.fill('#userid', 'eom'); await p.fill('#passwd', 'secret1'); await p.click('#go');
  const notes = await log();
  check('login_watch: 사용자가 넣은 값을 알려 줌', notes.length > 0 && notes[notes.length - 1] === 'eom/secret1/userid|passwd', notes);
  eq('login_watch: 두 번 달지 않음', await p.evaluate(call('login_watch')), 'watching');
  await open('login-otp.html');
  eq('login_watch: 인증번호 칸·비밀번호 변경 화면은 대상이 아님', [await p.evaluate(call('login_watch')), await p.evaluate(call('login_fill', 'eom', 'pw')), await log()], ['noform', 'noform', []]);

  await b.close();
  console.log(fail ? `실패 ${fail}` : '모두 통과'); process.exit(fail ? 1 : 0);
})();
