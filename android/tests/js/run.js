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

  await b.close();
  console.log(fail ? `실패 ${fail}` : '모두 통과'); process.exit(fail ? 1 : 0);
})();
