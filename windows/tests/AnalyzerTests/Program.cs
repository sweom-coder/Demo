using WebmailNotifier;

int fail = 0, pass = 0;
void Check(string name, bool ok, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"  OK   {name}"); }
    else { fail++; Console.WriteLine($"  FAIL {name} {detail}"); }
}
PageSnapshot P(string title, string text, bool pv = false, bool pa = false, string url = "https://mail.example.or.kr/mail/list")
    => new(url, title, text, pv, pa);

// 1. 후보 찾기 — 그룹웨어 좌측 메뉴 형태
var inbox = P("웹메일 - 받은편지함", "메일쓰기\n받은편지함\n12\n보낸편지함\n임시보관함 3\n스팸메일함\n안읽은 메일 12\n2026.12.01 회의자료 송부");
var cands = MailAnalyzer.FindCandidates(inbox);
foreach (var c in cands) Console.WriteLine($"     후보: {c.Label} | {c.Pattern} | idx {c.Index} | {c.Count}");
Check("후보: 받은편지함 12 발견", cands.Any(c => c.Label.StartsWith("받은편지함") && c.Count == 12));
Check("후보: 안읽은 메일 12 발견", cands.Any(c => c.Label.StartsWith("안읽은 메일") && c.Count == 12));
Check("후보: 먼 줄 숫자는 안 잡음", !cands.Any(c => c.Label.Contains("메일쓰기")), string.Join(" / ", cands.Select(c => c.Label)));
Check("후보: 같은 줄 '받은편지함(5)'", MailAnalyzer.FindCandidates(P("x", "받은편지함(5)")).Any(c => c.Count == 5));
Check("후보: 날짜 같은 먼 숫자 제외", !MailAnalyzer.FindCandidates(P("x", "받은편지함\n메일 목록입니다\n2026")).Any());

// 2. 고른 후보로 다시 세기 (다른 숫자로 바뀐 화면)
var pick = cands.First(c => c.Label.StartsWith("받은편지함"));
var s = new AppSettings { CountRegex = pick.Pattern, CountIndex = pick.Index };
var later = P("웹메일 - 받은편지함", "메일쓰기\n받은편지함\n15\n보낸편지함\n임시보관함 3\n안읽은 메일 15");
var r = MailAnalyzer.Analyze(later, s);
Check("재확인: 15통", r.Status == CheckStatus.Ok && r.Count == 15, r.ToString());

// 3. 창 제목 (N)
var titled = P("받은편지함 (7) - Mail", "목록");
var tc = MailAnalyzer.FindCandidates(titled);
Check("후보: 창 제목 (7)", tc.Count > 0 && tc[0].Count == 7 && tc[0].Label.StartsWith("창 제목"));
var s2 = new AppSettings { CountRegex = tc[0].Pattern, CountIndex = 0 };
Check("창 제목 패턴 재확인", MailAnalyzer.Analyze(P("받은편지함 (9) - Mail", "x"), s2).Count == 9);

// 4. 로그인 화면 감지
Check("로그인: 보이는 비밀번호칸", MailAnalyzer.Analyze(P("로그인", "아이디 비밀번호", pv: true), s).Status == CheckStatus.LoginRequired);
Check("로그인: URL 키워드", MailAnalyzer.Analyze(P("SSO", "인증", url: "https://sso.example.or.kr/login.do"),
    new AppSettings { CountRegex = s.CountRegex, LoginUrlKeyword = "login" }).Status == CheckStatus.LoginRequired);
Check("로그인: 숨은 비밀번호칸 + 숫자 없음", MailAnalyzer.Analyze(P("x", "OTP 입력", pa: true),
    new AppSettings { CountRegex = s.CountRegex, MissingAsZero = true }).Status == CheckStatus.LoginRequired);

// 5. 숫자 없음 → 0통 / NotFound
var zero = P("웹메일", "메일쓰기\n받은편지함\n보낸편지함");
Check("숫자 없음 → 0통", MailAnalyzer.Analyze(zero, new AppSettings { CountRegex = s.CountRegex, MissingAsZero = true }).Count == 0);
Check("숫자 없음 → NotFound", MailAnalyzer.Analyze(zero, new AppSettings { CountRegex = s.CountRegex, MissingAsZero = false }).Status == CheckStatus.NotFound);
Check("패턴 미설정 → NotFound", MailAnalyzer.Analyze(inbox, new AppSettings()).Status == CheckStatus.NotFound);

// 6. 순번(Index) — 같은 키워드 두 번째 위치
var two = P("x", "새 메일 1 알림설정\n폴더\n새 메일 4");
var tc2 = MailAnalyzer.FindCandidates(two).Where(c => c.Label.StartsWith("새 메일")).ToList();
Check("같은 키워드 2개 후보", tc2.Count == 2 && tc2[1].Index == 1 && tc2[1].Count == 4);
Check("순번 1 재확인", MailAnalyzer.ExtractCount(two, tc2[1].Pattern, 1) == 4);

// 7. 잘못된 정규식
Check("잘못된 정규식 검출", !MailAnalyzer.IsValidPattern("(\\d+", out _));
Check("잘못된 정규식 → null", MailAnalyzer.ExtractCount(inbox, "(\\d+", 0) is null);

// 8. JSON 파싱 (ExecuteScriptAsync 결과 형태)
var snap = MailAnalyzer.ParseScriptResult("{\"u\":\"https://m/x\",\"t\":\"받은편지함 (2)\",\"b\":\"본문\\n받은편지함 2\",\"pv\":false,\"pa\":true}");
Check("JSON 파싱", snap.Title == "받은편지함 (2)" && snap.PwAny && !snap.PwVisible && snap.Text.Contains('\n'));

// 8-1. 프레임형(frameset) 결과 → 숫자가 든 프레임 식별
var fjson = "{\"u\":\"https://webmail.kotsa.or.kr/\",\"t\":\"웹메일\",\"pv\":false,\"pa\":false,\"f\":[" +
    "{\"p\":\"\",\"u\":\"/\",\"x\":\"\"}," +
    "{\"p\":\"0\",\"u\":\"/top.do\",\"x\":\"이해충돌 신고 URL 로그아웃\"}," +
    "{\"p\":\"1\",\"u\":\"/left.do\",\"x\":\"메일쓰기\\n받은편지함 4\\n보낸편지함\"}," +
    "{\"p\":\"2\",\"u\":\"/list.do\",\"x\":\"메일제목 날짜 크기\\n2026/12/01 16:56 202.63KB\"}]}";
var fs = MailAnalyzer.ParseScriptResult(fjson);
var fc = MailAnalyzer.FindCandidates(fs);
foreach (var c in fc) Console.WriteLine($"     프레임 후보: {c.Label} | path={c.FramePath} url={c.FrameUrl}");
var inboxCand = fc.FirstOrDefault(c => c.Label.StartsWith("받은편지함 4"));
Check("프레임: 받은편지함 4 → 프레임 1(/left.do)", inboxCand is { FramePath: "1", FrameUrl: "/left.do", Count: 4 }, inboxCand?.ToString() ?? "null");
var fset = new AppSettings { CountRegex = inboxCand!.Pattern, CountIndex = inboxCand.Index };
Check("프레임: 재확인 4통", MailAnalyzer.Analyze(fs, fset).Count == 4);
var rjs = MailAnalyzer.BuildReloadFrameJs("1", "/left.do");
Check("새로고침 JS: 최상위 금지 가드 포함", rjs.Contains("if(!p)return false") && rjs.Contains("w===window") && rjs.EndsWith("(\"1\",\"/left.do\")"), rjs);
Check("새로고침 JS: 빈 경로", MailAnalyzer.BuildReloadFrameJs("", "").EndsWith("(\"\",\"\")"));

// 9. 시간대·세션 만료
var hs = new AppSettings { ActiveStartHour = 7, ActiveEndHour = 21 };
Check("시간대 안 (9시)", hs.InActiveHours(new DateTime(2026, 12, 1, 9, 0, 0)));
Check("시간대 밖 (22시)", !hs.InActiveHours(new DateTime(2026, 12, 1, 22, 0, 0)));
var night = new AppSettings { ActiveStartHour = 22, ActiveEndHour = 6 };
Check("야간 시간대 (23시)", night.InActiveHours(new DateTime(2026, 12, 1, 23, 0, 0)));
var ss = new AppSettings { MaxSessionHours = 10, LoginAt = new DateTime(2026, 12, 1, 8, 0, 0) };
Check("세션 유지 (17시)", !ss.SessionExpired(new DateTime(2026, 12, 1, 17, 0, 0)));
Check("세션 만료 (19시)", ss.SessionExpired(new DateTime(2026, 12, 1, 19, 0, 0)));

// 10. 도메인 비교는 WebViewSetup(WinForms 의존)에 있어 여기선 생략
Console.WriteLine($"\n결과: {pass} 통과, {fail} 실패");
return fail == 0 ? 0 : 1;
