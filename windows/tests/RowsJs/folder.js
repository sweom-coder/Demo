// 다른 메일함 목록 읽기(v0.6.6): 메일함 이름만 눌러 목록을 읽고 받은메일함으로 돌아오는지, 메일을 열지(읽음 처리) 않는지.
// 사용: cd windows/tests/RowsJs && node folder.js   (Playwright·dotnet 필요)
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const fs = require('fs'), path = require('path'), os = require('os');
const proj = path.join(__dirname, '..', 'AnalyzerTests');
const dn = (...a) => execFileSync('dotnet', ['run', '--no-build', '--project', proj, '--', ...a], { encoding: 'utf8' });
let fail = 0;
const check = (name, ok, d = '') => { if (!ok) fail++; console.log(`${ok ? '  OK  ' : '  FAIL'} ${name} ${ok ? '' : JSON.stringify(d)}`); };
(async () => {
  execFileSync('dotnet', ['build', proj, '-v', 'q', '-nologo'], { stdio: 'ignore' });
  const rowsJs = dn('--rows-js'), extract = dn('--extract-js'), openV = dn('--open-folder-js', '업체'), inbox = dn('--open-inbox-js');
  const b = await chromium.launch(); const p = await b.newPage();
  const snap = async (name) => { const f = path.join(os.tmpdir(), 'wn-snap.json'); fs.writeFileSync(f, JSON.stringify(await p.evaluate(extract))); return dn('--folder-shown', f, name); };
  const rows = async () => { const f = path.join(os.tmpdir(), 'wn-rows.json'); fs.writeFileSync(f, JSON.stringify(await p.evaluate(rowsJs))); return dn('--parse-rows', f).trim().split('\n'); };
  await p.goto('file://' + path.join(__dirname, 'folder-flow.html'));
  check('처음엔 받은메일함', (await snap('업체')) === 'inbox=True folder=False');
  check('업체 누르기 ok', await p.evaluate(openV) === 'ok');
  check('업체 목록 머리글 인식', (await snap('3 업체')) === 'inbox=False folder=True', await snap('3 업체'));
  const r = await rows();
  check('업체 목록의 보낸 사람·제목', r[0].includes('박업체') && r[0].includes('[견적] 보안 점검 견적서 송부') && r[0].startsWith('[안읽음]') && r.length === 2, r);
  check('받은메일함으로 돌아가기 ok', await p.evaluate(inbox) === 'ok');
  check('다시 받은메일함', (await snap('업체')) === 'inbox=True folder=False');
  const log = await p.evaluate(() => window.log);
  check('메일은 열지 않음(누른 것은 메일함 이름 둘뿐)', JSON.stringify(log) === JSON.stringify(['folder:vendor', 'folder:inbox']), log);
  await p.evaluate(openV);
  check('안읽음 표시 그대로(읽음 처리 안 됨)', await p.evaluate(() => document.querySelectorAll('tr.unread').length) === 1);
  check('없는 메일함은 누르지 않음', await p.evaluate(dn('--open-folder-js', '없는함')) === 'notfound');
  await p.evaluate(() => { const t = document.createElement('textarea'); t.style.width = '400px'; t.style.height = '200px'; document.body.appendChild(t); window.log = []; });
  check('글 쓰는 중이면 누르지 않음', await p.evaluate(inbox) === 'editing' && (await p.evaluate(() => window.log)).length === 0);
  await b.close();
  console.log(fail ? `실패 ${fail}` : '모두 통과'); process.exit(fail ? 1 : 0);
})();
