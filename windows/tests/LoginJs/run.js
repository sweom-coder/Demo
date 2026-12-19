// 로그인 정보 저장·자동 채움 스크립트(LoginAssist)를 크롬 엔진에서 시험한다(프레임 안 로그인 화면, http).
// 사용: cd windows/tests/LoginJs && node run.js   (Playwright·dotnet 필요)
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const http = require('http'), fs = require('fs'), path = require('path');
const proj = path.join(__dirname, '..', 'AnalyzerTests');
const dn = (...a) => execFileSync('dotnet', ['run', '--no-build', '--project', proj, '--', ...a], { encoding: 'utf8' });
let fail = 0;
const check = (name, ok, d = '') => { if (!ok) fail++; console.log(`${ok ? '  OK  ' : '  FAIL'} ${name} ${ok ? '' : d}`); };
(async () => {
  execFileSync('dotnet', ['build', proj, '-v', 'q', '-nologo'], { stdio: 'ignore' });
  const watch = dn('--login-watch-js'), take = dn('--login-take-js'), bio = dn('--login-bio-js'), state = dn('--login-state-js');
  const st = async () => JSON.parse(await ev(state));
  const srv = http.createServer((q, r) => {
    const f = path.join(__dirname, q.url.split('?')[0].replace(/^\/$/, '/index.html'));
    if (!fs.existsSync(f)) { r.writeHead(404); return r.end(); }
    r.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); r.end(fs.readFileSync(f));
  }).listen(0);
  const base = `http://127.0.0.1:${srv.address().port}/`;
  const b = await chromium.launch(); const p = await b.newPage();
  await p.goto(base); await p.waitForTimeout(300);
  const main = () => p.frame({ name: 'main' });
  const ev = js => p.evaluate(js);

  check('빈 화면이 아니라 로그인 칸을 찾음', await ev(watch) === 'ok');
  check('두 번째는 watching', await ev(watch) === 'watching');
  check('친 값이 없으면 꺼낼 것 없음', await ev(take) === null);
  await main().fill('#userId', 'sweom'); await main().fill('#userPw', 'Pa"ss\'1');
  await main().click('#btn'); await p.waitForTimeout(400);   // 사용자가 직접 누름 → OTP 화면으로
  check('OTP 화면은 로그인 칸이 아님', await ev(watch) === 'noform');
  await main().fill('#otp', '123456');
  const got = await ev(take);
  check('로그인 화면에서 친 값을 꺼냄(OTP 아님)', got && JSON.parse(got).id === 'sweom' && JSON.parse(got).pw === 'Pa"ss\'1', got);
  check('꺼낸 뒤엔 지워짐', await ev(take) === null);

  // 다시 로그인 화면: 저장값 채우기
  await main().goto(base + 'login.html'); await p.waitForTimeout(200);
  const fill = dn('--login-fill-js', 'sweom', 'Pa"ss\'1');
  check('채우기 ok', await ev(fill) === 'ok');
  check('칸에 들어감', await main().inputValue('#userId') === 'sweom' && await main().inputValue('#userPw') === 'Pa"ss\'1');
  check('버튼은 누르지 않음', await main().evaluate(() => !window.__clicked && !window.__submitted) && main().url().endsWith('login.html'));
  check('이미 값이 있으면 건드리지 않음', await ev(fill) === 'hasvalue');
  await main().goto(base + 'login.html'); await p.waitForTimeout(200);
  await main().fill('#userId', 'other');
  check('다른 아이디가 있으면 건드리지 않음', await ev(fill) === 'otherid' && await main().inputValue('#userPw') === '');
  await main().goto(base + 'mail.html'); await p.waitForTimeout(200);
  check('메일 화면은 noform', await ev(fill) === 'noform' && await ev(watch) === 'noform');

  check('메일 화면은 생체인증 고르기 안 함(noform)', await ev(bio) === 'noform');

  // v0.6.7: '모바일생체인증' 기본 선택
  await main().goto(base + 'login-bio.html'); await p.waitForTimeout(200);
  check('실제 화면 모양: 처음엔 OTP가 골라져 있음', await main().evaluate(() => document.querySelector('input[value=O]').checked));
  check('생체인증 고르기 ok', await ev(bio) === 'ok');
  check('생체인증이 골라짐·OTP 풀림', await main().evaluate(() => document.querySelector('input[value=M]').checked && !document.querySelector('input[value=O]').checked));
  check('화면 스크립트가 돎(OTP 줄 숨김)', await main().evaluate(() => window.__auth === 'M' && document.getElementById('otpRow').style.display === 'none'));
  check('로그인 버튼은 누르지 않음', await main().evaluate(() => !window.__clicked) && main().url().endsWith('login-bio.html'));
  check('두 번째는 already', await ev(bio) === 'already');
  check('생체인증 화면에서도 저장값 채우기 ok', await ev(fill) === 'ok' && await main().inputValue('#userPw') === 'Pa"ss\'1');
  check('OTP 칸은 비어 있음', await main().inputValue('#otpNo') === '');
  await main().click('input[value=O]');
  check('사용자가 OTP로 바꾸면 그대로(앱은 같은 화면에서 다시 고르지 않음)', await main().evaluate(() => document.querySelector('input[value=O]').checked));
  await main().goto(base + 'login-bio-label.html'); await p.waitForTimeout(200);
  check('label for 모양도 찾음', await ev(bio) === 'ok' && await main().evaluate(() => document.getElementById('r2').checked));
  await main().goto(base + 'login.html'); await p.waitForTimeout(200);
  check('생체인증 버튼이 없는 로그인 화면은 none', await ev(bio) === 'none');

  // v0.6.8: 로그인 화면 상태 읽기(점검 창·생체인증 진행 알림)
  await main().goto(base + 'login-bio.html'); await p.waitForTimeout(200);
  let s1 = await st();
  check('상태: 실제 화면 모양 — 로그인 칸·생체 안 골라짐·OTP 칸 보임', s1.form && s1.bio === 'unchecked' && s1.otp === 'visible' && !s1.webmail, JSON.stringify(s1));
  check('상태: 라디오 글자', s1.radios.length === 2 && s1.radios[0].includes('모바일생체인증') && s1.radios[1].startsWith('◉'), JSON.stringify(s1.radios));
  await ev(bio);
  s1 = await st();
  check('상태: 생체 고른 뒤 — checked·OTP 숨김', s1.bio === 'checked' && s1.otp === 'hidden', JSON.stringify(s1));
  check('상태 읽기는 아무것도 바꾸지 않음', await main().evaluate(() => !window.__clicked && document.getElementById('userPw').value === ''));
  await main().goto(base + 'bio-wait.html'); await p.waitForTimeout(200);
  s1 = await st();
  check('상태: 대기 화면 — 로그인 칸 없음·대기 안내 글자', !s1.form && s1.wait.includes('인증') && !s1.fail, JSON.stringify(s1));
  await main().goto(base + 'bio-fail.html'); await p.waitForTimeout(200);
  s1 = await st();
  check('상태: 실패 안내 글자', s1.form && s1.bio === 'checked' && s1.fail.includes('시간이 초과'), JSON.stringify(s1));
  await main().goto(base + 'mail.html'); await p.waitForTimeout(200);
  s1 = await st();
  check('상태: 메일 화면', !s1.form && s1.bio === 'none', JSON.stringify(s1));

  await b.close(); srv.close();
  console.log(fail ? `실패 ${fail}` : '모두 통과'); process.exit(fail ? 1 : 0);
})();
