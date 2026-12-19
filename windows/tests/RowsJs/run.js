// 메일 목록 읽기 스크립트(MailList.ReadRowsJs)를 크롬 엔진에서 시험한다.
// 사용: cd windows/tests/RowsJs && node run.js   (Playwright·dotnet 필요)
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const fs = require('fs'), path = require('path'), os = require('os');
const proj = path.join(__dirname, '..', 'AnalyzerTests');
const dn = (...a) => execFileSync('dotnet', ['run', '--project', proj, '--', ...a], { encoding: 'utf8' });
const expected = {
  'table-today.html': ['[안읽음] 09:35 | 홍길동<hong@molit.go.kr> | [첨부] 고시 개정(안) 검토 요청',
                       '[읽음]   2026/12/01 15:07 | 김정기<jkkim@kotsa.or.kr> | 4차 정기회의 안내'],
  'div-inline.html':  ['[안읽음] 오후 3:05 | 국토교통부 자동차정책과<a@molit.go.kr> | 시행규칙 개정 의견조회',
                       '[읽음]   2026/12/01 14:25 | chang.jaesung@byd.com | RE: BYD 코리아 변경신고 관련 정보'],
  'div-hidden.html':  ['[안읽음] 09:35 | 홍길동<hong@molit.go.kr> | 고시 개정(안) 검토 요청',
                       '[읽음]   26.12.01 14:05 | 이순신 | 회의 자료'],
  'crd.html':        ["[안읽음] 2026/12/03 06:03 | 홍길동 | '26년 자동차 사이버보안 회의 (12/10 수)",
                       '[읽음]   2026/12/02 18:08 | 김정기 | [국토부] 11/23~11/26 출장 결과 보고',
                       '[읽음]   2026/12/02 17:43 | 이영희 | [회신]의견조회 회신'],
  'crd-one.html':    ['[읽음]   2026/12/01 09:12 | 홍길동 | 고시 개정(안) 검토 요청'],
  'div-meta.html':   ['[읽음]   12/02 18:08 | 홍길동 | 첫 번째 제목', '[읽음]   12/01 09:00 | 김정기 | 두 번째 제목'],
  'crd-mail.html':   [],
};
(async () => {
  const js = dn('--rows-js');
  const b = await chromium.launch(); const p = await b.newPage(); let fail = 0;
  for (const [f, want] of Object.entries(expected)) {
    await p.goto('file://' + path.join(__dirname, f));
    const tmp = path.join(os.tmpdir(), f + '.json');
    fs.writeFileSync(tmp, JSON.stringify(await p.evaluate(js)));
    const out = dn('--parse-rows', tmp).trim(); const got = out ? out.split('\n') : [];
    const ok = JSON.stringify(got) === JSON.stringify(want);
    if (!ok) fail++;
    console.log(`${ok ? '  OK  ' : '  FAIL'} ${f}\n${got.map(x => '         ' + x).join('\n')}`);
  }
  await b.close();
  console.log(fail ? `실패 ${fail}` : '모두 통과'); process.exit(fail ? 1 : 0);
})();
