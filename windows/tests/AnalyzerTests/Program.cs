using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WebmailNotifier;

// 도구 모드: 브라우저 시험용으로 새로고침 스크립트 출력
if (args.Length == 1 && args[0] == "--rows-js") { Console.Write(MailList.ReadRowsJs); return 0; }
if (args.Length == 2 && args[0] == "--parse-rows")
{
    foreach (var m in MailList.Parse(File.ReadAllText(args[1]))) Console.WriteLine($"{(m.Unread ? "[안읽음]" : "[읽음]  ")} {m.Date} | {m.Sender} | {m.Subject}");
    return 0;
}
if (args.Length == 1 && args[0] == "--extract-js") { Console.Write(MailAnalyzer.ExtractJs); return 0; }
if (args.Length == 2 && args[0] == "--list-folders")
{
    var snapF = MailAnalyzer.ParseScriptResult(File.ReadAllText(args[1]));
    Console.WriteLine("TREE_LEN=" + snapF.FolderTree.Length);
    foreach (var f in MailAnalyzer.ListFolders(snapF)) Console.WriteLine($"{f.Name}\t{f.Count}");
    Console.WriteLine("국토부=" + MailAnalyzer.ExtractFolderCount(snapF, "1 국토부", ""));
    return 0;
}
if (args.Length == 2 && args[0] == "--force-reload-js") { Console.Write(MailAnalyzer.BuildForceReloadFrameJs(args[1])); return 0; }
if (args.Length >= 2 && args[0] == "--open-folder-js") { Console.Write(MailList.BuildOpenFolderJs(args[1..])); return 0; }
if (args.Length == 1 && args[0] == "--open-inbox-js") { Console.Write(MailList.OpenInboxJs); return 0; }
if (args.Length == 3 && args[0] == "--folder-shown")
{
    var snapS = MailAnalyzer.ParseScriptResult(File.ReadAllText(args[1]));
    Console.Write($"inbox={MailAnalyzer.InboxListShown(snapS)} folder={MailAnalyzer.FolderListShown(snapS, args[2])?.ToString() ?? "null"}");
    return 0;
}
if (args.Length == 1 && args[0] == "--login-watch-js") { Console.Write(LoginAssist.WatchJs); return 0; }
if (args.Length == 1 && args[0] == "--login-take-js") { Console.Write(LoginAssist.TakeJs); return 0; }
if (args.Length == 1 && args[0] == "--login-bio-js") { Console.Write(LoginAssist.PickBioJs); return 0; }
if (args.Length == 1 && args[0] == "--login-state-js") { Console.Write(LoginAssist.LoginStateJs); return 0; }
if (args.Length == 3 && args[0] == "--login-fill-js") { Console.Write(LoginAssist.BuildFillJs(args[1], args[2])); return 0; }
if (args.Length == 1 && args[0] == "--keepalive-js") { Console.Write(MailAnalyzer.KeepAliveJs); return 0; }
if (args.Length == 3 && args[0] == "--reload-js") { Console.Write(MailAnalyzer.BuildReloadFrameJs(args[1], args[2])); return 0; }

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

// 8-2. 실제 공단 웹메일 화면 형태 (2026-12-01 스크린샷 기준)
string Esc(string t) => System.Text.Json.JsonSerializer.Serialize(t);
string Kotsa(string folders, string header) =>
    "{\"u\":\"https://webmail.kotsa.or.kr/\",\"t\":\"한국교통안전공단\",\"pv\":false,\"pa\":false,\"f\":[" +
    "{\"p\":\"\",\"u\":\"/\",\"x\":\"\"}," +
    "{\"p\":\"0\",\"u\":\"/top.do\",\"x\":" + Esc("웹메일 33 주소록 웹폴더") + "}," +
    "{\"p\":\"1\",\"u\":\"/left.do\",\"x\":" + Esc(folders) + "}," +
    "{\"p\":\"2\",\"u\":\"/list.do\",\"x\":" + Esc(header) + "}]}";
const string tree0 = "메일쓰기 내게쓰기\n받은메일함 33\n보낸메일함\n✔수신확인\n임시(예약)보관함\n청구서함\n스팸메일함 28\n휴지통\n내 메일함\n- 1 KATRI 커넥 19\n- 1 국토부\n- 2 KAIA KADIF\n- 3 업체\n- 4 복지 사내안내 2\n- 7 CSMS 심사 관련 55\n- 스팸 126";
const string list0 = "받은메일함 33/1077통 안 읽은 메일 삭제 새로고침\n보낸사람 제목 날짜 크기\n국토부 협의 요청 3건 2026/12/01 16:56 202.63KB\nRE: 국토부 2026/11/30 13:45";
var k0 = MailAnalyzer.ParseScriptResult(Kotsa(tree0, list0));
var kc = MailAnalyzer.FindCandidates(k0);
foreach (var c in kc) Console.WriteLine($"     공단 후보: {c.Count}통 ← {c.Label}");
var kInbox = kc.FirstOrDefault(c => c.Label.StartsWith("받은메일함 33") && c.FramePath == "1");
Check("공단: 받은메일함 33 (왼쪽 프레임)", kInbox is not null);
Check("공단: 머리글 '33/1077통'은 후보 아님", !kc.Any(c => c.Label.Contains("1077")));
Check("공단: 국토부 0통 (다음 줄 '- 2' 안 잡음)", MailAnalyzer.ExtractFolderCount(k0, "국토부", "1") == 0);
Check("공단: 국토부 프레임 미지정 → 목록프레임 자동, 제목의 '3건' 안 잡음", MailAnalyzer.ExtractFolderCount(k0, "국토부", "") == 0);
Check("공단: KATRI 커넥 19", MailAnalyzer.ExtractFolderCount(k0, "KATRI 커넥", "1") == 19);
Check("공단: CSMS 심사관련(띄어쓰기 달라도) 55", MailAnalyzer.ExtractFolderCount(k0, "CSMS 심사관련", "1") == 55);
Check("공단: 없는 메일함 → null", MailAnalyzer.ExtractFolderCount(k0, "없는함", "1") is null);
var k1 = MailAnalyzer.ParseScriptResult(Kotsa(tree0.Replace("- 1 국토부", "- 1 국토부 2").Replace("받은메일함 33", "받은메일함 34"), list0));
Check("공단: 국토부 2통 도착", MailAnalyzer.ExtractFolderCount(k1, "국토부", "1") == 2);
Check("공단: 받은메일함 34", MailAnalyzer.Analyze(k1, new AppSettings { CountRegex = kInbox!.Pattern, CountIndex = kInbox.Index }).Count == 34);
var k2 = MailAnalyzer.ParseScriptResult(Kotsa(tree0.Replace("받은메일함 33", "받은메일함"), list0));
Check("공단: 받은메일함 0통(숫자 숨김) → 다음 줄 '보낸메일함' 안 잡음",
    MailAnalyzer.Analyze(k2, new AppSettings { CountRegex = kInbox.Pattern, CountIndex = kInbox.Index, MissingAsZero = true }).Count == 0);

// 8-2b. 메일함 목록 읽기 (알림 받을 메일함 선택 창)
var flist = MailAnalyzer.ListFolders(k0);
Console.WriteLine("     메일함 목록: " + string.Join(" | ", flist.Select(f => $"{f.Name}({f.Count})")));
Check("목록: 받은메일함 33", flist.Any(f => f.Name == "받은메일함" && f.Count == 33));
Check("목록: 1 국토부 0", flist.Any(f => f.Name == "1 국토부" && f.Count == 0));
Check("목록: 7 CSMS 심사 관련 55", flist.Any(f => f.Name == "7 CSMS 심사 관련" && f.Count == 55));
Check("목록: 메일쓰기·수신확인·내 메일함 제외", !flist.Any(f => f.Name.Contains("메일쓰기") || f.Name.Contains("수신확인") || f.Name == "내 메일함"));
Check("목록: 메일 제목(목록 프레임) 미포함", !flist.Any(f => f.Name.Contains("협의 요청")));
var badgeTree = MailAnalyzer.ParseScriptResult(Kotsa("받은메일함\n33\n보낸메일함\n- 1 국토부\n(2)\n- 2 KAIA KADIF", list0));
var bl = MailAnalyzer.ListFolders(badgeTree);
Check("목록: 다음 줄 배지 숫자 연결", bl.Any(f => f.Name == "받은메일함" && f.Count == 33) && bl.Any(f => f.Name == "1 국토부" && f.Count == 2));
Check("목록에서 고른 이름으로 수 읽기: '1 국토부' → 2", MailAnalyzer.ExtractFolderCount(k1, "1 국토부", "1") == 2);

// 8-2c. 같은 문서에 메일 목록·상단 메뉴가 섞여 있을 때(영역 추출 실패 대비) 잡음 제거
const string mixed = "기본메일 33\n뤼튼AI\n이해충돌 신고 URL\nTS적극행정 24\n엄성욱님\n새창쓰기\n중요 메일\n안 읽은 메일\n읽은 메일(내부)\n" +
    "받은메일함 33\n보낸메일함\n휴지통\n내 메일함\n메일함 관리 메일함 추가\n- 1 국토부\n- 7 CSMS 심사 관련 55\n" +
    "116.82KB\n사이버보안 이슈 발생 보고_테슬라코리아 삭제\n2026/11/12 15:\n29\n교보문고<noreply@kyobobook.com>\n처음이전12345678910다음마지막";
var mx = MailAnalyzer.ListFolders(new PageSnapshot("u", "t", "\n" + mixed, false, false));
Console.WriteLine("     잡음 제거 후: " + string.Join(" | ", mx.Select(f => $"{f.Name}({f.Count})")));
Check("잡음: 크기·날짜·주소·페이지·삭제·님 제거", !mx.Any(f => f.Name.Contains("KB") || f.Name.StartsWith("2026") || f.Name.Contains("@") || f.Name.Contains("처음") || f.Name.EndsWith("삭제") || f.Name.EndsWith("님")));
Check("잡음: 골라보기·메일함관리·새창쓰기·기본메일 제거", !mx.Any(f => f.Name.Contains("메일함 관리") || f.Name.Contains("중요 메일") || f.Name.Contains("안 읽은") || f.Name == "새창쓰기" || f.Name.StartsWith("기본메일")));
Check("잡음: 상단 메뉴(뤼튼AI·이해충돌·TS적극행정) 제외", !mx.Any(f => f.Name.Contains("뤼튼") || f.Name.Contains("이해충돌") || f.Name.Contains("TS적극행정")));
const string panel = "메일쓰기내게쓰기\n골라보기 중요 메일안 읽은 메일읽은 메일(내부)\n받은메일함 33\n보낸메일함 ✔수신확인\n임시(예약)보관함\n스팸메일함 28\n휴지통\n내 메일함 메일함 관리 메일함 추가\n- 1 KATRI 커넥 20\n- 1 국토부\n- 7 CSMS 심사 관련 55\n- 98 인증현황조사\n공유폴더\n사용자 검색\n메일용량 4.26GB / 5.0GB 85%";
var pl = MailAnalyzer.ListFolders(new PageSnapshot("u", "t", "", false, false, null, panel));
Console.WriteLine("     왼쪽 영역 목록: " + string.Join(" | ", pl.Select(f => $"{f.Name}({f.Count})")));
Check("왼쪽 영역: 메일함만 정확히", string.Join(",", pl.Select(f => f.Name)) ==
    "받은메일함,보낸메일함,임시(예약)보관함,스팸메일함,휴지통,1 KATRI 커넥,1 국토부,7 CSMS 심사 관련,98 인증현황조사");
Check("왼쪽 영역: 국토부 수 읽기", MailAnalyzer.ExtractFolderCount(new PageSnapshot("u", "t", "", false, false, null, panel), "1 국토부", "") == 0);
Check("잡음: 진짜 메일함은 유지", mx.Any(f => f.Name == "1 국토부") && mx.Any(f => f.Name == "7 CSMS 심사 관련" && f.Count == 55) && mx.Any(f => f.Name == "받은메일함" && f.Count == 33));

// 8-2d. 연결 오류 화면은 0통이 아니라 '확인 실패'
var errPage = new PageSnapshot("chrome-error://chromewebdata/", "webmail.kotsa.or.kr", "\n웹페이지를 사용할 수 없음\nwebmail.kotsa.or.kr 서버 IP 주소를 찾을 수 없습니다.\nERR_NAME_NOT_RESOLVED", false, false);
var er = MailAnalyzer.Analyze(errPage, new AppSettings { CountRegex = kInbox.Pattern, CountIndex = kInbox.Index, MissingAsZero = true });
Check("연결 오류 화면 → 확인 실패(0통 아님)", er.Status == CheckStatus.Error && er.Count == -1, er.ToString());
Check("정상 화면 숫자 없음 → 0통 유지", MailAnalyzer.Analyze(k2, new AppSettings { CountRegex = kInbox.Pattern, CountIndex = kInbox.Index, MissingAsZero = true }).Count == 0);

// 8-2e. 메일 줄(보낸 사람·제목) 읽기와 새 메일 판별
var r1 = MailList.ParseRow("", new List<string> { "김정기<jkkim@kotsa.or.kr>", "[첨부][자율주행차 포럼-SC 32] 4차 정기회의 안내 삭제", "2026/12/01 15:07", "328.75KB" }, true)!;
Check("메일 줄: 보낸 사람·제목·날짜", r1.Sender == "김정기<jkkim@kotsa.or.kr>" && r1.Subject == "[첨부][자율주행차 포럼-SC 32] 4차 정기회의 안내" && r1.Date == "2026/12/01 15:07", r1.ToString());
Check("메일 줄: 이름만 표시", MailList.NameOnly(r1.Sender) == "김정기" && MailList.NameOnly("s5109pjh@hyundai.com") == "s5109pjh" && MailList.NameOnly("교보문고<noreply@k…") == "교보문고");
var r2 = MailList.ParseRow("chang.jaesung@byd.com\tRE: BYD 코리아 변경신고 관련 정보\t2026/12/01 14:25\t1.12MB", new List<string>(), false)!;
var r3 = MailList.ParseRow("", new List<string> { "☆", "국토교통부 자동차정책과<a@molit.go.kr>", "자동차관리법 시행규칙 개정 의견조회", "2026/12/02 17:46", "45.1KB" }, true)!;
Check("메일 줄: 보낸 사람이 제목보다 길어도 정확히", r3.Sender.StartsWith("국토교통부") && r3.Subject.StartsWith("자동차관리법"), r3.ToString());
Check("메일 줄: 칸 없이 탭 구분", r2.Sender == "chang.jaesung@byd.com" && r2.Subject.StartsWith("RE: BYD"));
var oldRows = new List<MailRow> { r1, r2 };
var seen = MailList.Remember(new List<string>(), oldRows);
var newRow = new MailRow("국토교통부 자동차정책과<a@molit.go.kr>", "자동차관리법 시행규칙 개정 의견조회", "2026/12/02 17:46", true);
var found = MailList.FindNew(new List<MailRow> { newRow, r1, r2 }, new HashSet<string>(seen), 1);
Check("새 메일: 처음 보는 줄 1건", found.Count == 1 && found[0].Subject.Contains("시행규칙"));
Check("새 메일: 기록이 없으면(첫 실행) 상세 없음", MailList.FindNew(oldRows, new HashSet<string>(), 1).Count == 0);
Check("새 메일: 늘어난 수만큼만", MailList.FindNew(new List<MailRow> { newRow, r1, r2 }, new HashSet<string> { "x" }, 1).Count == 1);
// v0.6.1: 오늘 온 메일은 시각만("09:35"), 다른 날짜 형식, 칸이 합쳐진 화면
var t1 = MailList.ParseRow("", new List<string> { "☆", "홍길동<hong@molit.go.kr>", "자동차 사이버보안 고시 개정(안) 검토 요청 삭제", "09:35", "12.3KB" }, true);
Check("메일 줄: 시각만 있는 오늘 메일", t1 is not null && t1.Sender.StartsWith("홍길동") && t1.Subject == "자동차 사이버보안 고시 개정(안) 검토 요청" && t1.Date == "09:35", t1?.ToString());
var t2 = MailList.ParseRow("", new List<string> { "이순신", "회의 자료", "26.12.01 14:05", "1.1MB" }, false);
Check("메일 줄: 26.12.01 형식", t2 is not null && t2.Sender == "이순신" && t2.Subject == "회의 자료", t2?.ToString());
var t3 = MailList.ParseRow("", new List<string> { "김민수", "[긴급] 14:00 회의실 변경", "오후 3:05", "8KB" }, true);
Check("메일 줄: 제목 속 시각과 '오후 3:05' 구분", t3 is not null && t3.Subject == "[긴급] 14:00 회의실 변경" && t3.Date == "오후 3:05", t3?.ToString());
var t4 = MailList.ParseRow("", new List<string> { "박영희", "출장 결과 보고", "12/01 18:20", "20KB" }, false);
Check("메일 줄: 12/01 18:20 형식", t4 is not null && t4.Sender == "박영희" && t4.Subject == "출장 결과 보고", t4?.ToString());
var t5 = MailList.ParseRow("최현우<c@a.kr>\n보안점검 결과 회신\n2026/12/01 11:02\n3.2KB", new List<string> { "최현우<c@a.kr>" }, false);
Check("메일 줄: 칸이 부족하면 줄바꿈으로 나눠 읽음", t5 is not null && t5.Sender == "최현우<c@a.kr>" && t5.Subject == "보안점검 결과 회신", t5?.ToString());
var today = new MailRow("홍길동<hong@molit.go.kr>", "고시 개정 검토", "09:35", true);
var nextDay = today with { Date = "2026/12/02 09:35" };
Check("열쇠: 다음 날 날짜가 붙어도 같은 메일", today.Key == nextDay.Key);
Check("열쇠: 오후 3:05 = 15:05", new MailRow("a", "b", "오후 3:05", false).Key == new MailRow("a", "b", "2026/12/02 15:05", false).Key);
var seenToday = MailList.Remember(new List<string>(), new[] { today });
Check("새 메일: 날짜 표시만 바뀐 줄은 새 메일 아님", MailList.FindNew(new List<MailRow> { nextDay }, new HashSet<string>(seenToday), 1).Count == 0);
var m0 = WebmailNotifier.Telegram.NewMailMessage(Array.Empty<string>(), new[] { "받은메일함 +1" }, 34);
var m1 = PhoneMessage.Build(new[] { new PhoneMessage.Group("받은메일함", 1, found) }, 34, 1);
var m2 = PhoneMessage.Build(new[] { new PhoneMessage.Group("받은메일함", 1, found) }, 34, 2);
Console.WriteLine("     휴대폰[수만] " + m0.Replace("\n", " / "));
Console.WriteLine("     휴대폰[보낸사람] " + m1.Replace("\n", " / "));
Console.WriteLine("     휴대폰[+제목] " + m2.Replace("\n", " / "));
Check("휴대폰: 수만 → 이름·제목 없음", !m0.Contains("국토교통부") && !m0.Contains("시행규칙"));
Check("휴대폰: 보낸 사람까지 → 제목 없음", m1.Contains("국토교통부 자동차정책과") && !m1.Contains("시행규칙") && !m1.Contains("molit"));
Check("휴대폰: 보낸 사람 + 제목", m2.Contains("국토교통부 자동차정책과") && m2.Contains("시행규칙"));
Check("받은메일함 목록 표시 판별", MailAnalyzer.InboxListShown(k0) && !MailAnalyzer.InboxListShown(MailAnalyzer.ParseScriptResult(Kotsa(tree0, "1 국토부 0/12통\n보낸사람 제목"))));

// 8-3. 텔레그램 응답 해석·메시지 형식
var upd = "{\"ok\":true,\"result\":[{\"update_id\":1,\"message\":{\"chat\":{\"id\":-100123,\"type\":\"group\"}}}," +
          "{\"update_id\":2,\"message\":{\"chat\":{\"id\":987654321,\"first_name\":\"테스트\",\"type\":\"private\"},\"text\":\"/start\"}}]}";
Check("텔레그램: 개인대화 Chat ID 찾기", WebmailNotifier.Telegram.ParseChatIdFromUpdates(upd).chatId == "987654321");
Check("텔레그램: 메시지 없음 안내", WebmailNotifier.Telegram.ParseChatIdFromUpdates("{\"ok\":true,\"result\":[]}").chatId is null);
Check("텔레그램: 전송 성공 해석", WebmailNotifier.Telegram.ParseOk("{\"ok\":true,\"result\":{}}").Ok);
var bad = WebmailNotifier.Telegram.ParseOk("{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: chat not found\"}");
Check("텔레그램: chat not found → 안내문", !bad.Ok && bad.Error.Contains("/start"));
var msg = WebmailNotifier.Telegram.NewMailMessage(new[] { "국토부" }, new[] { "국토부 +1" }, 34);
Console.WriteLine("     메시지 예시: " + msg.Replace("\n", " / "));
Check("텔레그램: 메시지에 메일함·수만", msg.Contains("[국토부] 새 메일") && msg.Contains("34통"));

// 8-4. 최상위 인증서 재검증 (UntrustedRoot 대응)
{
    X509Certificate2 MakeCa(string cn, X509Certificate2? issuer = null)
    {
        var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=" + cn, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        return issuer is null
            ? req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5))
            : req.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2), RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key);
    }
    X509Certificate2 MakeLeaf(string cn, X509Certificate2 issuer, string eku = "1.3.6.1.5.5.7.3.1")
    {
        var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=" + cn, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(eku) }, false));
        return req.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), RandomNumberGenerator.GetBytes(8));
    }
    var publicRoot = MakeCa("Public Root");
    var inter = MakeCa("Public Intermediate", publicRoot);
    var leaf = MakeLeaf("api.example.org", inter);
    var interceptRoot = MakeCa("AntiVirus SSL Scan Root");
    var interceptLeaf = MakeLeaf("api.example.org", interceptRoot);
    var trusted = new X509Certificate2Collection { new X509Certificate2(publicRoot.RawData) };
    Check("인증서: 공인 루트 목록에 있으면 통과", RootTrust.ValidateWithRoots(leaf, new[] { new X509Certificate2(inter.RawData) }, trusted));
    Check("인증서: 가로채기(사설) 루트는 거부", !RootTrust.ValidateWithRoots(interceptLeaf, Array.Empty<X509Certificate2>(), trusted));
    Check("인증서: 서버용이 아닌 인증서 거부", !RootTrust.ValidateWithRoots(MakeLeaf("x", inter, "1.3.6.1.5.5.7.3.4"), new[] { new X509Certificate2(inter.RawData) }, trusted));
    Check("인증서: 빈 목록이면 거부", !RootTrust.ValidateWithRoots(leaf, new[] { new X509Certificate2(inter.RawData) }, new X509Certificate2Collection()));
    Console.WriteLine($"     내장 공인 CA 수: {RootTrust.BundledCount}");
    Check("인증서: 내장 Mozilla 목록 로드(110개 이상)", RootTrust.BundledCount > 110);
}

// 8-5. 설정 보존 (버전업·손상 대비) — 격리된 폴더에서만 실행
if (Environment.GetEnvironmentVariable("WMN_TEST_SETTINGS") == "1")
{
    var dir = AppSettings.Dir; Directory.CreateDirectory(dir);
    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
    var file = Path.Combine(dir, "settings.json");
    // 이전 버전이 저장한 설정(AppVersion 없음, 토큰·메일함 있음)
    File.WriteAllText(file, "{\"TelegramTokenProtected\":\"ENC_TOKEN\",\"TelegramChatId\":\"987\",\"TelegramEnabled\":true,\"Folders\":[{\"Name\":\"1 국토부\",\"LastCount\":0}],\"MaxSessionHours\":0}");
    var a = AppSettings.Load();
    Check("설정 보존: 토큰·Chat ID·메일함 유지", a.TelegramTokenProtected == "ENC_TOKEN" && a.TelegramChatId == "987" && a.Folders.Count == 1 && a.Folders[0].Name == "1 국토부" && a.MaxSessionHours == 0);
    Check("설정 보존: 새 항목은 기본값", a.KeepAliveAlways && a.InboxAlerts);
    Check("설정 보존: 버전 기록·이전 설정 백업", a.AppVersion == AppSettings.CurrentVersion && File.Exists(Path.Combine(dir, "settings.vold.json")));
    a.LastStatus = "x"; a.Save();
    Check("설정 보존: 저장 시 직전 상태 백업", File.Exists(Path.Combine(dir, "settings.bak.json")));
    File.WriteAllText(file, "{ 깨진 파일");
    var b = AppSettings.Load();
    Check("손상: 백업으로 복구(토큰 유지)", b.TelegramTokenProtected == "ENC_TOKEN" && b.LoadProblem.Contains("백업"));
    Check("손상: 원본 보관", Directory.GetFiles(dir, "settings.broken-*.json").Length == 1);
    File.Delete(Path.Combine(dir, "settings.bak.json")); File.WriteAllText(file, "{ 깨진 파일");
    var c = AppSettings.Load();
    Check("손상+백업없음: 기본값 + 안내", c.LoadProblem.Contains("기본값") && c.TelegramChatId == "");
    File.WriteAllText(file, "{\"AppVersion\":\"0.0.1\",\"LastCount\":0,\"Folders\":[{\"Name\":\"1 국토부\",\"LastCount\":0}]}");
    var d = AppSettings.Load();
    Check("버전업: 메일 수 기준 초기화(오알림 방지)", d.LastCount == -1 && d.Folders[0].LastCount == -1);
}

// 9. 시간대·세션 만료
var hs = new AppSettings { ActiveStartHour = 7, ActiveEndHour = 21 };
Check("시간대 안 (9시)", hs.InActiveHours(new DateTime(2026, 12, 1, 9, 0, 0)));
Check("시간대 밖 (22시)", !hs.InActiveHours(new DateTime(2026, 12, 1, 22, 0, 0)));
var night = new AppSettings { ActiveStartHour = 22, ActiveEndHour = 6 };
Check("야간 시간대 (23시)", night.InActiveHours(new DateTime(2026, 12, 1, 23, 0, 0)));
var ss = new AppSettings { MaxSessionHours = 10, LoginAt = new DateTime(2026, 12, 1, 8, 0, 0) };
Check("세션 유지 (17시)", !ss.SessionExpired(new DateTime(2026, 12, 1, 17, 0, 0)));
Check("세션 만료 (19시)", ss.SessionExpired(new DateTime(2026, 12, 1, 19, 0, 0)));

// 11. Claude 할 일 정리용 메일 기록 (v0.6.2)
{
    var dir = Path.Combine(Path.GetTempPath(), "wn-maillog-" + Guid.NewGuid().ToString("N"));
    var now = new DateTimeOffset(2026, 12, 14, 9, 37, 5, TimeSpan.FromHours(9));
    var a1 = new MailRow("김OO <kim@molit.go.kr|대한민국>", "[의견조회] 시행규칙 \"개정안\" 검토\n요청", "09:35", true, "45KB");
    var a2 = new MailRow("정보보안팀<sec@kotsa.or.kr>", "보안 점검 결과 안내", "09:20", false, "12KB");
    Check("기록: 끔이면 파일 없음(기록 호출 자체를 안 함)", !Directory.Exists(dir));
    var seenEmpty = new HashSet<string>();
    Check("기록: 기준 없음(첫 확인)이면 대상 없음", MailList.FindUnseen(new[] { a1, a2 }, seenEmpty).Count == 0);
    var seenA = new HashSet<string> { a2.Key };
    var unseen = MailList.FindUnseen(new[] { a1, a2, a1 }, seenA);
    Check("기록: 처음 보는 줄만(중복 줄 1개로)", unseen.Count == 1 && unseen[0] == a1);
    Check("기록: 1줄 적음", MailLog.Append(dir, unseen, now) == 1);
    var file = MailLog.FileFor(dir, new DateTime(2026, 12, 14));
    var lines = File.ReadAllLines(file);
    Check("기록: 날짜별 파일 이름", Path.GetFileName(file) == "mail-2026-12-14.jsonl" && lines.Length == 1);
    using (var jd = System.Text.Json.JsonDocument.Parse(lines[0]))
    {
        var e = jd.RootElement;
        Check("기록: 항목 값", e.GetProperty("v").GetInt32() == 1 && e.GetProperty("from").GetString() == "김OO" &&
            e.GetProperty("addr").GetString() == "@molit.go.kr" && e.GetProperty("date").GetString() == "09:35" &&
            e.GetProperty("unread").GetBoolean() && e.GetProperty("size").GetString() == "45KB" &&
            e.GetProperty("box").GetString() == "받은메일함" && e.GetProperty("seen").GetString() == "2026-12-14T09:37:05+09:00", lines[0]);
        Check("기록: 따옴표·줄바꿈 든 제목도 한 줄 JSON", e.GetProperty("subject").GetString() == "[의견조회] 시행규칙 \"개정안\" 검토 요청");
        Check("기록: 본문·첨부는 null", e.GetProperty("preview").ValueKind == System.Text.Json.JsonValueKind.Null && e.GetProperty("files").ValueKind == System.Text.Json.JsonValueKind.Null);
        Check("기록: 한글이 그대로(이스케이프 안 됨)", lines[0].Contains("김OO") && !lines[0].Contains("\\u"));
    }
    var banned = new[] { "password", "pw", "otp", "token", "cookie", "body" };
    Check("기록: 인증정보·본문 항목 없음", !banned.Any(b => lines[0].Contains($"\"{b}\"", StringComparison.OrdinalIgnoreCase)), lines[0]);
    Check("기록: 같은 메일 다시 적지 않음(껐다 켜도)", MailLog.Append(dir, new[] { a1 }, now.AddMinutes(5)) == 0 && File.ReadAllLines(file).Length == 1);
    var a1Tomorrow = a1 with { Date = "2026/12/14 09:35" };
    Check("기록: 다음 날 날짜 꼴이 바뀌어도 같은 번호", MailLog.IdOf(a1Tomorrow) == MailLog.IdOf(a1) &&
        MailLog.Append(dir, new[] { a1Tomorrow }, now.AddDays(1)) == 0);
    Check("기록: 주소 전체 옵션", MailLog.SplitSender("김OO <kim@molit.go.kr|대한민국>", false).Addr == "kim@molit.go.kr");
    Check("기록: 주소 없는 보낸 사람", MailLog.SplitSender("국토교통부", true) == ("국토교통부", ""));
    // 다른 프로그램(Claude)이 읽으려고 열어 둔 상태에서도 덧붙이기
    using (var reader = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        Check("기록: 읽는 중에도 덧붙이기", MailLog.Append(dir, new[] { a2 }, now) == 1);
    Check("기록: README 생성", File.Exists(Path.Combine(dir, "README.txt")));
    // 보관 기간
    foreach (var d in new[] { 1, 13, 14, 30 }) File.WriteAllText(MailLog.FileFor(dir, new DateTime(2026, 12, 14).AddDays(-d)), "{}\n");
    File.WriteAllText(Path.Combine(dir, "claude-정리상태.json"), "{}");
    File.WriteAllText(Path.Combine(dir, "메모.txt"), "x");
    var pruned = MailLog.Prune(dir, new DateTime(2026, 12, 14), 14);
    Check("보관: 14일 지난 파일만 삭제(2개)", pruned == 2 && File.Exists(file) &&
        File.Exists(MailLog.FileFor(dir, new DateTime(2026, 12, 1))) && !File.Exists(MailLog.FileFor(dir, new DateTime(2026, 11, 30))));
    Check("보관: 정리 표시·다른 파일은 그대로", File.Exists(Path.Combine(dir, "claude-정리상태.json")) && File.Exists(Path.Combine(dir, "메모.txt")));
    var deleted = MailLog.DeleteAll(dir);
    Check("모두 지우기: 기록·정리 표시만", deleted == 4 && File.Exists(Path.Combine(dir, "메모.txt")) && File.Exists(Path.Combine(dir, "README.txt")));
    Check("설정: 기록 기본 꺼짐·14일·도메인만", new AppSettings() is { MailLogEnabled: false, MailLogKeepDays: 14, MailLogAddrDomainOnly: true });
    Check("설정: 기본 폴더", new AppSettings().MailLogPath.EndsWith(Path.Combine("ClaudeAI", "200. 메일어플", "메일기록")));
    var parsed = MailList.ParseRow("", new List<string> { "☆", "김OO<kim@molit.go.kr>", "회의 안내", "2026/12/14 09:35", "45KB" }, true);
    Check("목록: 크기 칸 읽기", parsed?.Size == "45KB" && parsed.Subject == "회의 안내", parsed?.ToString() ?? "null");
    try { Directory.Delete(dir, true); } catch { }
}

// 12. Gmail 알림 (v0.6.3)
{
    var g1 = new MailRow("김OO <kim@molit.go.kr|대한민국>", "[의견조회] 시행규칙 개정안 검토 요청", "09:35", true, "45KB");
    var g2 = new MailRow("정보보안팀<sec@kotsa.or.kr>", "보안 점검 결과 안내", "09:20", false, "12KB");
    var pend = GmailAlert.AddPending(new List<GmailItem>(), new[] { g1, g2, g1 });
    Check("Gmail: 대기 목록 중복 제외", pend.Count == 2);
    var (gs, gb) = GmailAlert.Build(pend, 2, 11, new DateTime(2026, 12, 15, 9, 37, 0));
    Check("Gmail: 제목 고정 접두어", gs == "[WMN-ALERT] 새 업무메일 2통 · 12/15 09:37", gs);
    Check("Gmail: 사람용 줄", gb.Contains("• 09:35  김OO (@molit.go.kr) — [의견조회] 시행규칙 개정안 검토 요청") && gb.Contains("(받은메일함 안읽음 11통)"), gb);
    Check("Gmail: 주소 앞부분 없음", !gb.Contains("kim@") && !gb.Contains("sec@"), gb);
    var wl = gb.Split('\n').Where(l => l.StartsWith("WMN1 ")).ToList();
    Check("Gmail: 기계용 줄 2개", wl.Count == 2);
    using (var jd = System.Text.Json.JsonDocument.Parse(wl[0][5..]))
        Check("Gmail: 기계용 JSON 값", jd.RootElement.GetProperty("dom").GetString() == "@molit.go.kr" && jd.RootElement.GetProperty("subject").GetString() == "[의견조회] 시행규칙 개정안 검토 요청" &&
            jd.RootElement.GetProperty("id").GetString() == MailLog.IdOf(g1));
    var (_, gb1) = GmailAlert.Build(pend, 1, 11, DateTime.Now);
    Check("Gmail: '보낸 사람만'이면 제목 없음", !gb1.Contains("의견조회") && !gb1.Contains("보안 점검") && gb1.Contains("\"subject\":null"), gb1);
    var many = Enumerable.Range(0, 13).Select(i => new MailRow($"사람{i}", $"제목{i}", $"09:{i:00}", true)).ToList();
    var (ms, mb) = GmailAlert.Build(GmailAlert.AddPending(new(), many), 2, -1, DateTime.Now);
    Check("Gmail: 10통까지 적고 외 N통", ms.Contains("13통") && mb.Contains("외 3통") && mb.Split('\n').Count(l => l.StartsWith("WMN1 ")) == 10 && !mb.Contains("안읽음"), mb);
    var lots = Enumerable.Range(0, 70).Select(i => new MailRow($"p{i}", $"s{i}", $"{i / 60:00}:{i % 60:00}", true));
    Check("Gmail: 대기 최대 50", GmailAlert.AddPending(new(), lots).Count == 50);
    Check("Gmail: 평일 7~20시 안", GmailAlert.InWindow(new DateTime(2026, 12, 15, 9, 0, 0), 7, 20, true));
    Check("Gmail: 20시는 밖", !GmailAlert.InWindow(new DateTime(2026, 12, 15, 20, 0, 0), 7, 20, true));
    Check("Gmail: 토요일 밖", !GmailAlert.InWindow(new DateTime(2026, 12, 19, 10, 0, 0), 7, 20, true));
    Check("Gmail: 평일만 끄면 토요일 안", GmailAlert.InWindow(new DateTime(2026, 12, 19, 10, 0, 0), 7, 20, false));
    Check("Gmail: 주소 검사", GmailAlert.LooksLikeGmail("me@gmail.com") && !GmailAlert.LooksLikeGmail("me@kotsa.or.kr") && !GmailAlert.LooksLikeGmail("a b@gmail.com"));
    Check("Gmail: 잘못된 주소는 보내지 않음", GmailAlert.SendAsync("me@kotsa.or.kr", "x", "s", "b").Result.Contains("Gmail 주소"));
    Check("설정: Gmail 기본 꺼짐·제목 포함·7~20·평일·60", new AppSettings() is { GmailAlertEnabled: false, GmailDetail: 2, GmailStartHour: 7, GmailEndHour: 20, GmailWeekdaysOnly: true, GmailDailyMax: 60 });
    var gsSet = new AppSettings { GmailPending = pend };
    var round = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(gsSet))!;
    Check("설정: 대기 목록 저장·복원", round.GmailPending.Count == 2 && round.GmailPending[0].Subject == pend[0].Subject);
    // 실제 목록 구조(크기 'K'·'오늘' 날짜)
    var pr = MailList.ParseRow("", new List<string> { "홍길동", "고시 개정(안)", "삭제", "오늘 09:12", "12K" }, false);
    Check("목록: '오늘 09:12'·'12K'", pr is { Sender: "홍길동", Subject: "고시 개정(안)", Date: "오늘 09:12", Size: "12K" }, pr?.ToString() ?? "null");
}

// 13. 자동 복구·끊김 기록 (v0.6.4)
{
    Check("복구: 정상이면 없음", Recovery.Decide(0, false, false) == Recovery.Step.None);
    Check("복구: 1·2번째는 프레임 다시 불러오기", Recovery.Decide(1, false, false) == Recovery.Step.ReloadFrame && Recovery.Decide(2, false, false) == Recovery.Step.ReloadFrame);
    Check("복구: 3번째는 첫 화면 재접속", Recovery.Decide(3, false, false) == Recovery.Step.ReconnectHome);
    Check("복구: 4·5번째 프레임, 6번째 재접속", Recovery.Decide(4, false, false) == Recovery.Step.ReloadFrame && Recovery.Decide(6, false, false) == Recovery.Step.ReconnectHome);
    Check("복구: 수동은 재접속 안 함", Recovery.Decide(3, true, false) == Recovery.Step.ReloadFrame);
    Check("복구: 첫 화면 연결 오류는 기존 재접속에 맡김", Recovery.Decide(3, false, true) == Recovery.Step.None);
    Check("복구: 프레임 다시 불러온 뒤 1분 만에 확인", Recovery.NextCheckDelay(Recovery.Step.ReloadFrame, 5) == TimeSpan.FromMinutes(1) &&
        Recovery.NextCheckDelay(Recovery.Step.ReconnectHome, 5) == TimeSpan.FromMinutes(5));
    var lf = Path.Combine(Path.GetTempPath(), "wn-dlog-" + Guid.NewGuid().ToString("N") + ".txt");
    for (int i = 0; i < DisconnectLog.MaxLines + 20; i++) DisconnectLog.AddTo(lf, $"줄 {i}\n줄바꿈", new DateTime(2026, 12, 15, 13, 8, 0));
    var dl = File.ReadAllLines(lf);
    Check("끊김 기록: 최근 500줄만·한 줄로", dl.Length == DisconnectLog.MaxLines && dl[^1] == $"2026-12-15 13:08:00  줄 {DisconnectLog.MaxLines + 19} 줄바꿈" && dl[0].EndsWith("줄 20 줄바꿈"), dl[^1]);
    File.Delete(lf);
    var fr = MailAnalyzer.BuildForceReloadFrameJs("0");
    Check("복구 스크립트: 최상위를 건드리지 않음", !fr.Contains("top.location") && !fr.Contains("window.location.reload"));
}

// 14. 로그인 정보 저장·자동 채움 (v0.6.5)
{
    Check("로그인: 꺼낸 값 읽기", LoginAssist.ParseTaken(System.Text.Json.JsonSerializer.Serialize("{\"id\":\" hong \",\"pw\":\"p@ss\\\"w\",\"sig\":\"/login|id|pw\"}")) == new LoginAssist.Login("hong", "p@ss\"w"));
    Check("로그인: 빈 값·null은 저장 안 함", LoginAssist.ParseTaken("null") is null &&
        LoginAssist.ParseTaken(System.Text.Json.JsonSerializer.Serialize("{\"id\":\"hong\",\"pw\":\"\"}")) is null &&
        LoginAssist.ParseTaken(System.Text.Json.JsonSerializer.Serialize("{\"id\":\"  \",\"pw\":\"x\"}")) is null);
    Check("로그인: 너무 긴 값 거부", LoginAssist.ParseTaken(System.Text.Json.JsonSerializer.Serialize("{\"id\":\"a\",\"pw\":\"" + new string('x', 201) + "\"}")) is null);
    Func<string, string> prot = x => "ENC:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(x));
    Func<string, string> unprot = x => x.StartsWith("ENC:") ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(x[4..])) : "";
    var ls = new AppSettings();
    Check("로그인: 기본값 꺼짐(팀 배포본)·저장값 없음", !ls.SaveLogin && LoginAssist.Load(ls, unprot) is null);
    Check("로그인: 처음 저장", LoginAssist.Store(ls, new("sweom", "pw1"), prot, unprot) && ls.LoginIdHint == "sw***" && !ls.LoginProtected.Contains("pw1"));
    Check("로그인: 같은 값은 다시 저장 안 함", !LoginAssist.Store(ls, new("sweom", "pw1"), prot, unprot));
    Check("로그인: 비밀번호 바뀌면 새로 저장", LoginAssist.Store(ls, new("sweom", "pw2"), prot, unprot) && LoginAssist.Load(ls, unprot)!.Pw == "pw2");
    Check("로그인: 다른 PC(풀 수 없음)면 없음", LoginAssist.Load(ls, _ => "") is null);
    var lr = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(ls))!;
    Check("로그인: 설정 파일 저장·복원", LoginAssist.Load(lr, unprot) == new LoginAssist.Login("sweom", "pw2"));
    var old = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"IntervalMin\":5}")!;
    Check("로그인: 저장해 둔 켜짐은 유지", System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"SaveLogin\":true}")!.SaveLogin && !old.SaveLogin);
    LoginAssist.Clear(ls);
    Check("로그인: 지우기", ls.LoginProtected == "" && ls.LoginIdHint == "" && LoginAssist.Load(ls, unprot) is null);
    var fj = LoginAssist.BuildFillJs("a'b", "x\"</script>\n");
    Check("로그인: 채우기 스크립트 값 이스케이프", fj.Contains("\"a\\u0027b\"") && !fj.Contains("</script>"));
    Check("로그인: 버튼을 누르지 않음", !fj.Contains(".click(") && !fj.Contains(".submit(") && !LoginAssist.WatchJs.Contains(".click(") && !LoginAssist.WatchJs.Contains(".submit("));
}

// 15. 다른 메일함 목록 읽기 (v0.6.6)
{
    PageSnapshot Pg(string text) => P("웹메일", text);
    Check("메일함 머리글: '업체 2 / 120통'", MailAnalyzer.FolderListShown(Pg("메일함\n업체 2 / 120통| 안 읽음"), "업체") == true);
    Check("메일함 머리글: 번호 붙은 이름 '3 업체'", MailAnalyzer.FolderListShown(Pg("업체 2/120통"), "3 업체") == true);
    Check("메일함 머리글: 받은메일함이면 false", MailAnalyzer.FolderListShown(Pg("받은메일함 1/1081통"), "업체") == false);
    Check("메일함 머리글: 머리글 없으면 null", MailAnalyzer.FolderListShown(Pg("목록"), "업체") is null);
    var fr = new List<MailRow> { new("홍길동", "견적 회신", "12/16 09:00", true), new("김철수", "지난 메일", "12/15 10:00", false), new("이영희", "검토 요청", "12/16 08:00", true) };
    var fn = MailList.FindNewInFolder(fr, new HashSet<string>(), 1);
    Check("메일함 새 메일: 처음이면 안읽음 위에서 늘어난 수만", fn.Count == 1 && fn[0].Sender == "홍길동");
    var fn2 = MailList.FindNewInFolder(fr, new HashSet<string> { fr[0].Key, fr[1].Key }, 1);
    Check("메일함 새 메일: 본 기록이 있으면 처음 보는 줄", fn2.Count == 1 && fn2[0].Sender == "이영희");
    Check("메일함 새 메일: 늘지 않았으면 없음", MailList.FindNewInFolder(fr, new HashSet<string>(), 0).Count == 0);
    var oj = MailList.BuildOpenFolderJs("업체");
    Check("메일함 열기 스크립트: 최상위 이동 없음·이름 전달", !oj.Contains("top.location") && !oj.Contains("location.href =") && oj.EndsWith("})(" + System.Text.Json.JsonSerializer.Serialize(new[] { "업체" }) + ")"));
    var tg = PhoneMessage.Build(new[] { new PhoneMessage.Group("업체", 1, new List<MailRow> { new("홍길동<h@x.com>", "견적 회신", "", true) }) }, 7, 2);
    Check("텔레그램: 다른 메일함 메일도 보낸 사람·제목", tg.Contains("홍길동") && tg.Contains("견적 회신") && tg.Contains("<b>업체</b> 1통"), tg);
    var fw = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"Folders\":[{\"Name\":\"업체\",\"LastCount\":3}]}")!;
    Check("설정: 예전 메일함 설정도 읽힘(본 기록 빈 목록)", fw.Folders[0].SeenKeys.Count == 0 && fw.Folders[0].LastCount == 3);
}

// 20. 팀 배포 업데이트 (v0.7.0)
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var q = key.ExportParameters(false).Q;
    string kx = Convert.ToHexString(q.X!).ToLowerInvariant(), ky = Convert.ToHexString(q.Y!).ToLowerInvariant();
    var exe = System.Text.Encoding.UTF8.GetBytes("pretend exe bytes");
    var sha = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant();
    var mj = System.Text.Encoding.UTF8.GetBytes($"{{\"v\":1,\"version\":\"0.7.1\",\"file\":\"WebmailNotifier-0.7.1.exe\",\"sha256\":\"{sha}\",\"size\":{exe.Length},\"notes\":\"고침\",\"date\":\"2026-12-19\"}}");
    var sig = Convert.ToBase64String(key.SignData(mj, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    Check("업데이트: 서명 맞음", Updater.VerifySignature(mj, sig, kx, ky));
    var badM = (byte[])mj.Clone(); badM[^3] ^= 1;
    Check("업데이트: 내용 바뀌면 서명 거부", !Updater.VerifySignature(badM, sig, kx, ky));
    Check("업데이트: 다른 열쇠(내장 공개키)로는 거부", !Updater.VerifySignature(mj, sig));
    Check("업데이트: 빈·깨진 서명 거부", !Updater.VerifySignature(mj, "", kx, ky) && !Updater.VerifySignature(mj, "@@", kx, ky) && !Updater.VerifySignature(mj, Convert.ToBase64String(new byte[10]), kx, ky));
    var man = Updater.ParseManifest(mj);
    Check("업데이트: 배포 정보 읽기", man is { Version: "0.7.1", File: "WebmailNotifier-0.7.1.exe", Notes: "고침" } && man.Size == exe.Length, man?.ToString() ?? "null");
    Check("업데이트: 파일 크기·해시 확인", man is not null && Updater.CheckFile(exe, man) && !Updater.CheckFile(System.Text.Encoding.UTF8.GetBytes("other"), man));
    Check("업데이트: 위험한 파일 이름 거부", Updater.ParseManifest(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(mj).Replace("WebmailNotifier-0.7.1.exe", "..\\\\evil.exe"))) is null);
    Check("업데이트: 버전 비교", Updater.IsNewer("0.7.1", "0.7.0") && Updater.IsNewer("0.10.0", "0.9.9") && !Updater.IsNewer("0.7.0", "0.7.0") && !Updater.IsNewer("0.6.9", "0.7.0") && !Updater.IsNewer("x", "0.7.0") && !Updater.IsNewer("0.7.0.0", "0.7.0"));
    Check("업데이트: 공개 빌드(시험)에는 열쇠 없음", Updater.Token is null);
    Check("업데이트: 내장 공개키 형식", Updater.PublicKeyX.Length == 64 && Updater.PublicKeyY.Length == 64);
    Check("설정: 배포본에 기관 주소 없음", AppSettings.DefaultHomeUrl == "" && new AppSettings().HomeUrl == "");
}


// 16. v0.6.8 세션 끊김 주기
{
    var t0 = new DateTime(2026, 12, 18, 9, 0, 0);
    SessionEnd E(int day, double alive, string kind = SessionStats.Server, double idle = 0) =>
        new() { At = t0.AddDays(day).AddMinutes(alive + 3), Kind = kind, LoginAt = t0.AddDays(day), AliveMin = alive, DetectMin = alive + 3, IdleMin = idle };
    var few = new List<SessionEnd> { E(-2, 180), E(-1, 185) };
    var a0 = SessionStats.Analyze(few, t0);
    Check("세션: 2번이면 주기 계산 안 함", !a0.Regular && a0.WarnAtMin is null && a0.Summary.Contains("2번"), a0.Summary);
    var reg = new List<SessionEnd> { E(-4, 180), E(-3, 190), E(-2, 185), E(-1, 182, SessionStats.Stuck) , E(0, 178) };
    var a1 = SessionStats.Analyze(reg, t0.AddHours(12));
    Check("세션: 일정(178~190분) → 일정함", a1.Regular && a1.ServerCount == 4 && a1.StuckCount == 1, a1.Summary);
    Check("세션: 미리 알림은 가장 이른 값 10분 전", a1.WarnAtMin == 168, a1.WarnAtMin?.ToString());
    Check("세션: 요약 글자", a1.Summary.Contains("3시간") && a1.Summary.Contains("화면이 멈춰"), a1.Summary);
    var login = t0.AddDays(1);
    Check("세션: 167분째엔 알림 안 함", !SessionStats.ShouldWarn(a1, login, null, login.AddMinutes(167)));
    Check("세션: 168분째 알림", SessionStats.ShouldWarn(a1, login, null, login.AddMinutes(168)));
    Check("세션: 같은 로그인엔 한 번만", !SessionStats.ShouldWarn(a1, login, login, login.AddMinutes(170)));
    Check("세션: 예상보다 한참 지나면 알림 안 함", !SessionStats.ShouldWarn(a1, login, null, login.AddMinutes(200)));
    Check("세션: 새로 고침 창(175~179분)", SessionStats.InRefreshWindow(a1, login, login.AddMinutes(176)) && !SessionStats.InRefreshWindow(a1, login, login.AddMinutes(170)));
    var irr = new List<SessionEnd> { E(-4, 30, idle: 25), E(-3, 200), E(-2, 95), E(-1, 400) };
    var a2 = SessionStats.Analyze(irr, t0);
    Check("세션: 들쭉날쭉 → 미리 알림 없음", !a2.Regular && a2.WarnAtMin is null && a2.IdleDrops == 1 && a2.Summary.Contains("들쭉날쭉"), a2.Summary);
    var old = new List<SessionEnd> { E(-60, 180), E(-59, 180), E(-58, 180) };
    Check("세션: 30일 지난 기록은 안 셈", SessionStats.Analyze(old, t0).ServerCount == 0);
    var many = new List<SessionEnd>();
    for (int i = 0; i < 50; i++) many = SessionStats.Add(many, E(-i % 20, 100));
    Check("세션: 기록은 40개까지", many.Count == SessionStats.MaxHistory);
    Check("세션: 시간 글자", SessionStats.Hm(185) == "3시간 5분" && SessionStats.Hm(45) == "45분");
    var js = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"AppVersion\":\"0.6.7\"}")!;
    Check("설정: 예전 설정에 새 값 기본(켜짐)", js.BioLoginAlerts && js.SessionWarnEnabled && js.ImportantEnabled && js.ImportantPopup && js.SessionHistory.Count == 0 && js.ImportantKeywords.Contains("국회"));
}

// 17. v0.6.8 생체인증 진행
{
    var b = new BioWatch { TimeoutSec = 180 };
    var t = new DateTime(2026, 12, 19, 9, 0, 0);
    BioWatch.Snap S(bool form, bool bio, string wait = "", string fail = "", bool mail = false) => new(form, bio, wait, fail, mail);
    Check("생체: 로그인 화면 + 생체 → 준비", b.Step(S(true, true), t) == BioWatch.Event.None && b.Current == BioWatch.State.Ready);
    Check("생체: 대기 안내 → 대기 시작 알림", b.Step(S(true, true, "휴대폰에서 인증을 진행해 주세요"), t.AddSeconds(3)) == BioWatch.Event.WaitStarted);
    Check("생체: 대기 중엔 조용", b.Step(S(true, true, "휴대폰에서 인증을 진행해 주세요"), t.AddSeconds(60)) == BioWatch.Event.None);
    Check("생체: 180초 → 시간 초과", b.Step(S(true, true, "휴대폰에서 인증을 진행해 주세요"), t.AddSeconds(184)) == BioWatch.Event.TimedOut);
    Check("생체: 시간 초과 한 번만", b.Step(S(true, true, "휴대폰에서 인증을 진행해 주세요"), t.AddSeconds(200)) == BioWatch.Event.None);
    Check("생체: 그 뒤 메일함 → 성공", b.Step(S(false, false, mail: true), t.AddSeconds(230)) == BioWatch.Event.Succeeded && !b.Active);

    var c = new BioWatch();
    c.Step(S(true, true), t);
    Check("생체: 로그인 칸이 사라지면 대기 시작", c.Step(S(false, false), t.AddSeconds(2)) == BioWatch.Event.WaitStarted);
    Check("생체: 실패 안내 → 실패", c.Step(S(true, true, fail: "인증 시간이 초과되었습니다"), t.AddSeconds(40)) == BioWatch.Event.Failed);
    Check("생체: 같은 실패 글자는 다시 안 알림", c.Step(S(true, true, fail: "인증 시간이 초과되었습니다"), t.AddSeconds(45)) == BioWatch.Event.None);
    Check("생체: 다시 로그인 누름 → 새 대기", c.Step(S(false, false), t.AddSeconds(50)) == BioWatch.Event.WaitStarted);
    Check("생체: 성공", c.Step(S(false, false, mail: true), t.AddSeconds(60)) == BioWatch.Event.Succeeded);

    var d = new BioWatch();
    d.Step(S(true, true), t);
    d.Step(S(false, false), t.AddSeconds(2));
    Check("생체: 안내 없이 로그인 화면 복귀(5초 뒤) → 실패", d.Step(S(true, true), t.AddSeconds(9)) == BioWatch.Event.Failed);
    var e2 = new BioWatch();
    e2.Step(S(true, true), t);
    Check("생체: OTP로 바꾸면 지켜보기 멈춤", e2.Step(S(true, false), t.AddSeconds(3)) == BioWatch.Event.None && e2.Current == BioWatch.State.Idle && !e2.Active);
    var f2 = new BioWatch();
    Check("생체: OTP 로그인 화면은 아무것도 안 함", f2.Step(S(true, false), t) == BioWatch.Event.None && f2.Current == BioWatch.State.Idle);
    Check("생체: 바로 메일함(이미 로그인) → 알림 없음", f2.Step(S(false, false, mail: true), t.AddSeconds(2)) == BioWatch.Event.None);
    var st = LoginAssist.ParseState(System.Text.Json.JsonSerializer.Serialize("{\"form\":true,\"bio\":\"checked\",\"otp\":\"hidden\",\"radios\":[\"◉모바일생체인증\",\"○OTP\"],\"wait\":\"\",\"fail\":\"\",\"webmail\":false}"));
    Check("로그인 상태 읽기", st is { Form: true, Bio: "checked", Otp: "hidden", Webmail: false } && st.Radios.Count == 2, st?.ToString());
    Check("로그인 상태 읽기: 이상한 값 → null", LoginAssist.ParseState("null") is null && LoginAssist.ParseState("\"{oops\"") is null);
    Check("로그인 상태 스크립트: 누르거나 바꾸지 않음", !LoginAssist.LoginStateJs.Contains(".click(") && !LoginAssist.LoginStateJs.Contains(".value =") && !LoginAssist.LoginStateJs.Contains("submit("));
}

// 18. v0.6.8 PC 알림·중요 메일
{
    var kws = MailAlert.ParseKeywords(MailAlert.DefaultKeywords + ", 긴급 ,; ");
    Check("중요 낱말 읽기", kws.Contains("국회") && kws.Contains("molit.go.kr") && kws.Count(k => k == "긴급") == 1, string.Join("|", kws));
    var im1 = new MailRow("김의원실<abc@assembly.go.kr>", "자료 요청", "09:10", true);
    var im2 = new MailRow("홍길동<h@x.com>", "점심 메뉴", "09:11", true);
    var im3 = new MailRow("박주무관<p@molit.go.kr>", "회의 안내", "09:12", true);
    var im4 = new MailRow("이영희<l@x.com>", "[긴 급] 오늘 회신", "09:13", true);
    Check("중요: 주소 도메인", MailAlert.Classify(im1, "받은메일함", kws, true).Hit is "의원실" or "assembly.go.kr");
    Check("중요: 아님", MailAlert.Classify(im2, "받은메일함", kws, true).Hit is null);
    Check("중요: 국토부 주소", MailAlert.Classify(im3, "받은메일함", kws, true).Hit == "molit.go.kr");
    Check("중요: 띄어쓰기 무시(긴 급)", MailAlert.Classify(im4, "받은메일함", kws, true).Hit == "긴급");
    Check("중요: 메일함 이름('1 국토부')", MailAlert.FolderHit("1 국토부", kws, true) == "국토부" && MailAlert.FolderHit("3 업체", kws, true) is null);
    Check("중요: 꺼짐이면 없음", MailAlert.Classify(im1, "받은메일함", kws, false).Hit is null);
    var items = new List<MailAlert.Item> { MailAlert.Classify(im2, "받은메일함", kws, true), MailAlert.Classify(im1, "받은메일함", kws, true), MailAlert.Classify(im3, "1 국토부", kws, true) };
    var (title, text, imp) = MailAlert.BuildPc(items, new[] { "받은메일함 +2", "1 국토부 +1" }, new[] { "1 국토부" }, new[] { "국토부" }, 12, true, 3);
    Check("PC 알림: 중요 제목", imp && title.StartsWith("⚠ 중요 메일") && title.Contains("새 메일 3통") && title.Length <= 63, title);
    var lines = text.Split('\n');
    Check("PC 알림: 중요 메일이 위로·★·메일함 표시", lines[0].StartsWith("★ 김의원실") && lines[0].EndsWith("[받은메일함]") && lines[1].Contains("[국토부]") && lines[2].StartsWith("· 홍길동"), text);
    Check("PC 알림: 끝에 메일함별 수·안읽음", text.Contains("받은메일함 +2, 1 국토부 +1") && text.Contains("안읽음 12통") && text.Length <= 251, text);
    var (it2, x2, i2) = MailAlert.BuildPc(new List<MailAlert.Item> { MailAlert.Classify(im2, "3 업체", kws, true) }, new[] { "3 업체 +1" }, new[] { "3 업체" }, Array.Empty<string>(), 5, true, 1);
    Check("PC 알림: 보통 메일은 [메일함] 새 메일", !i2 && it2 == "[업체] 새 메일 1통" && x2.Contains("홍길동 — 점심 메뉴 [업체]"), it2 + " / " + x2);
    var (it3, x3, i3) = MailAlert.BuildPc(new List<MailAlert.Item>(), new[] { "1 국토부 +1" }, new[] { "1 국토부" }, new[] { "국토부" }, 5, true, 1);
    Check("PC 알림: 줄을 못 읽어도 국토부 메일함이면 중요", i3 && it3.Contains("국토부") && x3.Contains("1 국토부 +1"), it3 + " / " + x3);
    var (_, x4, _) = MailAlert.BuildPc(items, new[] { "받은메일함 +3" }, Array.Empty<string>(), Array.Empty<string>(), 9, false, 3);
    Check("PC 알림: 보낸 사람·제목 끄면 수만", !x4.Contains("김의원실") && x4.Contains("받은메일함 +3"), x4);
    var many = Enumerable.Range(0, 9).Select(i => MailAlert.Classify(new MailRow($"사람{i}", new string('가', 80), "", true), "받은메일함", kws, true)).ToList();
    var (_, x5, _) = MailAlert.BuildPc(many, new[] { "받은메일함 +9" }, Array.Empty<string>(), Array.Empty<string>(), 9, true, 9);
    Check("PC 알림: 길면 250자에서 자름", x5.Length <= 251, x5.Length.ToString());
    var ipl = MailAlert.PopupLines(items, new List<(string, string, int)> { ("1 국토부", "국토부", 1), ("9 국회", "국회", 2) }, true);
    Check("알림창 줄: 중요 메일만 + 줄 못 읽은 중요 메일함", ipl.Count == 3 && ipl[0].StartsWith("김의원실") && ipl[2].Contains("[국회] 새 메일 +2"), string.Join(" / ", ipl));
    var tg = Telegram.NewMailMessage(new[] { "1 국토부" }, new[] { "1 국토부 +1" }, 7);
    Check("텔레그램: 기본(메일 수만)은 그대로 제목·이름 없음", !tg.Contains("회의 안내") && !tg.Contains("박주무관") && !tg.Contains("중요"), tg);
}

// 19. v0.6.8 점검 결과 글자
{
    Check("가리기: 이름", DiagReport.MaskName("홍길동<hong@molit.go.kr>") == "홍** <@molit.go.kr>", DiagReport.MaskName("홍길동<hong@molit.go.kr>"));
    Check("가리기: 제목", DiagReport.MaskSubject("[업체] 견적서 회신 부탁드립니다") == "[업체] 견적○○ (18자)", DiagReport.MaskSubject("[업체] 견적서 회신 부탁드립니다"));
    var dd = new DiagReport.Data
    {
        Version = "0.6.8", At = new DateTime(2026, 12, 19, 10, 0, 0), Status = "안읽은 메일 3통", Kind = CheckStatus.Ok,
        LooksWebmail = true, CriteriaSet = true, InboxHeader = true, FramePath = "0", FrameUrl = "/main.crd", FrameReload = "함",
        Rows = new() { new("홍길동<hong@molit.go.kr>", "국회 요구자료 제출 요청", "2026/12/19 09:10", true, "12KB") },
        Folders = new() { new("3 업체", 2, 1, "목록 4줄 읽음(안읽음 1줄, 머리글 맞음), 새 메일 1통"), new("1 국토부", null, 0, "화면에서 이 메일함을 못 찾음") },
        Login = new LoginAssist.LoginState(true, "checked", "hidden", new[] { "◉모바일생체인증", "○OTP" }, "", "", false),
        LoginSaved = true, LoginHint = "sw***", PreferBio = true, BioAlerts = true, Session = "웹메일 서버 로그아웃 기록 1번(30일)",
        RecentLog = new() { "2026-12-19 09:00:00  세션 끝(서버)" }, Phone = "켜짐(메일 수만)", Gmail = "꺼짐", MailLog = "꺼짐", Important = "켜짐",
    };
    var masked = DiagReport.Build(dd, true);
    Check("점검 글자: 가리면 이름·제목 안 보임", !masked.Contains("홍길동") && !masked.Contains("요구자료") && masked.Contains("홍** <@molit.go.kr>") && masked.Contains("2026/12/19 09:10"), masked);
    Check("점검 글자: 줄 수·메일함·로그인·세션", masked.Contains("읽은 줄: 1줄") && masked.Contains("3 업체: 지금 2통 (지난번 1통)") && masked.Contains("1 국토부: 지금 화면에서 못 찾음")
          && masked.Contains("생체인증 버튼 골라져 있음") && masked.Contains("◉모바일생체인증") && masked.Contains("세션 끝(서버)"), masked);
    var plain = DiagReport.Build(dd, false);
    Check("점검 글자: 가리기 끄면 보임 + 경고", plain.Contains("홍길동") && plain.Contains("가리기"), plain);
    var dsnap = new PageSnapshot("https://webmail.kotsa.or.kr/x", "", "세션이 만료되었습니다. 다시 로그인해 주십시오. 문의 admin@kotsa.or.kr", false, false);
    Check("세션 끝 안내 화면 알아봄", MailAnalyzer.LooksSessionEnded(dsnap));
    Check("세션 끝 화면 글자: 주소 가림", MailAnalyzer.ScreenSnippet(dsnap).Contains("(주소)") && !MailAnalyzer.ScreenSnippet(dsnap).Contains("admin@"), MailAnalyzer.ScreenSnippet(dsnap));
    var dup = new PageSnapshot("u", "", "다른 PC에서 로그인하여 접속이 종료되었습니다.", false, false);
    Check("중복 로그인 안내 알아봄", MailAnalyzer.LooksSessionEnded(dup));
    var mailScreen = new PageSnapshot("u", "", "받은메일함 3 / 100통\n홍길동 세션 만료 관련 회의", false, false);
    Check("메일 화면은 세션 끝으로 안 봄·글자 안 남김", !MailAnalyzer.LooksSessionEnded(mailScreen) && MailAnalyzer.ScreenSnippet(mailScreen) == "");
    Check("연결 오류 화면은 세션 끝 아님", !MailAnalyzer.LooksSessionEnded(new PageSnapshot("u", "", "이 사이트에 연결할 수 없음 ERR_CONNECTION_RESET", false, false)));
    Check("메일함 잡음: '휴지통 비우기'·'메일함별 사용량 보기'", MailAnalyzer.IsNoiseLine("휴지통 비우기") && MailAnalyzer.IsNoiseLine("메일함별 사용량 보기") && !MailAnalyzer.IsNoiseLine("휴지통"));
}


// 20. v0.6.9 창 크기·위치
{
    var wa = new System.Drawing.Rectangle(0, 0, 2560, 1600);
    var d0 = WindowPlacement.Default(wa);
    Check("창: 큰 화면이면 1950×1450 가운데", d0.Width == 1950 && d0.Height == 1450 && d0.X == 305 && d0.Y == 75, d0.ToString());
    var d1 = WindowPlacement.Default(new System.Drawing.Rectangle(0, 0, 1920, 1032));
    Check("창: 작은 화면이면 95% 안", d1.Width == 1824 && d1.Height == 980 && d1.X >= 0 && d1.Bottom <= 1032, d1.ToString());
    var works = new List<System.Drawing.Rectangle> { wa, new(2560, 0, 1920, 1040) };
    Check("창: 저장값 없으면 null", WindowPlacement.Restore(null, works) is null);
    Check("창: 저장값 그대로", WindowPlacement.Restore(new[] { 100, 50, 1900, 1400 }, works) == new System.Drawing.Rectangle(100, 50, 1900, 1400));
    Check("창: 둘째 모니터 자리도 그대로", WindowPlacement.Restore(new[] { 2600, 10, 1500, 900 }, works)?.X == 2600);
    Check("창: 떼어 낸 모니터 자리면 null", WindowPlacement.Restore(new[] { 5000, 0, 1500, 900 }, works) is null);
    Check("창: 너무 작으면 null", WindowPlacement.Restore(new[] { 0, 0, 300, 200 }, works) is null);
    var pulled = WindowPlacement.Restore(new[] { 1000, 400, 1900, 1400 }, works);
    Check("창: 화면 밖으로 삐져나가면 안으로 끌어옴", pulled is { } pr && pr.Right <= 2560 && pr.Bottom <= 1600 && pr.Width == 1900, pulled?.ToString());
}

// 21. v0.7.3 처음 메일함 기본 체크
{
    var names = new[] { "나에게 보낸 메일", "받은메일함", "보낸메일함", "임시(예약)보관함", "청구서함", "스팸메일함", "휴지통", "휴지통 비우기", "1 국토부", "3 업체" };
    var defPick = AppSettings.DefaultFolderPick(names);
    Check("메일함 기본: 스팸·휴지통·보낸·임시 제외", !defPick.Contains("스팸메일함") && !defPick.Contains("휴지통") && !defPick.Contains("휴지통 비우기") && !defPick.Contains("보낸메일함") && !defPick.Contains("임시(예약)보관함"), string.Join("|", defPick));
    Check("메일함 기본: 나머지는 체크", defPick.Contains("받은메일함") && defPick.Contains("1 국토부") && defPick.Contains("3 업체") && defPick.Contains("나에게 보낸 메일") && defPick.Contains("청구서함"));
    Check("메일함: 새 설정은 처음 상태", new AppSettings().FoldersNeverPicked);
    var oldS = new AppSettings { Folders = new() { new FolderWatch { Name = "스팸메일함" }, new FolderWatch { Name = "3 업체" } } };
    Check("메일함: 예전에 고른 선택은 그대로(처음 아님)", !oldS.FoldersNeverPicked);
    Check("메일함: 한 번 저장하면 처음 아님", !new AppSettings { FoldersPicked = true }.FoldersNeverPicked);
}

// 22. v0.7.4 텔레그램: 메일마다 보낸 사람·제목, 목록 못 읽으면 잠깐 미뤘다 보냄
{
    var t0 = new DateTime(2026, 12, 21, 10, 15, 0);
    var kRow = new MailRow("김연구<kim@katri.re.kr>", "R155 개정안 검토 의견 요청", "10:14", true);
    var iRow = new MailRow("이주무관<lee@molit.go.kr>", "SW 업데이트 고시 회의 안내", "14:00", true);
    PhoneHold.Folder F(string n, int inc, bool read = false, bool tried = false, params MailRow[] rows) => new(n, inc, read, tried, rows);

    // 메일 수만(0): 예전처럼 바로, 이름·제목 없음
    var ph0 = new PhoneHold();
    var pr0 = ph0.Build(t0, 0, true, 6, 0, false, new List<MailRow>(), new[] { F("1 KATRI 커넥", 1) });
    Check("v0.7.4 메일 수만: 바로 보냄·제목 없음", pr0.Message is { } pm0 && pm0.Contains("1 KATRI 커넥 +1") && !pm0.Contains("R155") && !pr0.Html && !pm0.Contains("<b>") && pr0.NewlyHeld.Count == 0, pr0.Message);

    // 보낸 사람+제목(2): 메일함 목록을 읽었으면 바로 이름·제목
    var ph1 = new PhoneHold();
    var pr1 = ph1.Build(t0, 2, true, 6, 0, false, new List<MailRow>(), new[] { F("1 KATRI 커넥", 1, read: true, rows: kRow) });
    Console.WriteLine("     휴대폰[읽음] " + pr1.Message?.Replace("\n", " / "));
    Check("v0.7.4 읽었으면 보낸 사람·제목", pr1.Message is { } pm1 && pm1.Contains("김연구") && pm1.Contains("<b>1 KATRI 커넥</b> 1통") && pm1.Contains("R155 개정안") && pr1.Html && !pm1.Contains("읽지 못함"), pr1.Message);

    // 창을 쓰는 중이라 목록을 안 열었으면 미루고, 다음 확인에서 읽으면 이름·제목과 함께
    var ph2 = new PhoneHold();
    var pr2a = ph2.Build(t0, 2, true, 6, 0, false, new List<MailRow>(), new[] { F("1 KATRI 커넥", 1) });
    Check("v0.7.4 목록 못 열면 미룸", pr2a.Message is null && pr2a.NewlyHeld.SequenceEqual(new[] { "1 KATRI 커넥" }) && ph2.Held("1 KATRI 커넥") == 1);
    var pr2b = ph2.Build(t0.AddMinutes(5), 2, true, 6, 0, false, new List<MailRow>(), new[] { F("1 KATRI 커넥", 0, read: true, rows: kRow) });
    Check("v0.7.4 다음 확인에서 읽어 보냄", pr2b.Message is { } pm2 && pm2.Contains("<b>1 KATRI 커넥</b> 1통") && pm2.Contains("R155 개정안") && ph2.Held("1 KATRI 커넥") == 0, pr2b.Message);

    // 15분 넘게 못 읽으면 수만 보내고 까닭 표시
    var ph3 = new PhoneHold();
    ph3.Build(t0, 2, true, 6, 0, false, new List<MailRow>(), new[] { F("3 업체", 1) });
    var pr3b = ph3.Build(t0.AddMinutes(5), 2, true, 6, 0, false, new List<MailRow>(), new[] { F("3 업체", 1) });
    Check("v0.7.4 미룬 사이 또 오면 합쳐서 계속 미룸", pr3b.Message is null && ph3.Held("3 업체") == 2);
    var pr3c = ph3.Build(t0.AddMinutes(16), 2, true, 6, 0, false, new List<MailRow>(), new[] { F("3 업체", 0) });
    Console.WriteLine("     휴대폰[15분 초과] " + pr3c.Message?.Replace("\n", " / "));
    Check("v0.7.4 15분 지나면 수와 까닭", pr3c.Message is { } pm3 && pm3.Contains("<b>3 업체</b> 2통") && pm3.Contains("2통은 보낸 사람·제목을 읽지 못함") && pm3.Contains("창을 쓰는 중"), pr3c.Message);

    // 읽으려 했지만 실패했으면 미루지 않고 까닭과 함께
    var ph4 = new PhoneHold();
    var pr4 = ph4.Build(t0, 2, true, 6, 0, false, new List<MailRow>(), new[] { F("9 차단메일 안내", 1, tried: true) });
    Check("v0.7.4 읽기 실패는 바로 보냄", pr4.Message is { } pm4 && pm4.Contains("<b>9 차단메일 안내</b> 1통") && pm4.Contains("목록에서 찾지 못함"), pr4.Message);

    // 받은메일함: 목록이 아닌 화면이면 미뤘다가 목록에서 찾으면 함께
    var ph5 = new PhoneHold();
    var pr5a = ph5.Build(t0, 2, true, 7, 1, false, new List<MailRow>(), Array.Empty<PhoneHold.Folder>());
    Check("v0.7.4 받은메일함 목록 아니면 미룸", pr5a.Message is null && ph5.Held(PhoneHold.InboxKey) == 1);
    var pr5b = ph5.Build(t0.AddMinutes(5), 2, true, 7, 0, true, new List<MailRow> { iRow }, Array.Empty<PhoneHold.Folder>());
    Console.WriteLine("     휴대폰[받은메일함] " + pr5b.Message?.Replace("\n", " / "));
    Check("v0.7.4 받은메일함 보낸 사람·제목", pr5b.Message is { } pm5 && pm5.StartsWith("📬 <b>새 메일 1통</b> · 받은메일함 안읽음 7통") && pm5.Contains("이주무관") && pm5.Contains("SW 업데이트 고시") && pm5.Contains("<b>받은메일함</b> 1통"), pr5b.Message);

    // 텔레그램이 꺼져 있으면 미루지 않음, 감시에서 빠진 메일함 기록은 버림
    var ph6 = new PhoneHold();
    Check("v0.7.4 텔레그램 꺼짐이면 미루지 않음", ph6.Build(t0, 2, false, 6, 0, false, new List<MailRow>(), new[] { F("3 업체", 1) }).NewlyHeld.Count == 0);
    var ph7 = new PhoneHold();
    ph7.Build(t0, 2, true, 6, 0, false, new List<MailRow>(), new[] { F("3 업체", 1) });
    ph7.Build(t0.AddMinutes(1), 2, true, 6, 0, false, new List<MailRow>(), Array.Empty<PhoneHold.Folder>());
    Check("v0.7.4 감시에서 빠진 메일함은 버림", ph7.Held("3 업체") == 0);

    // 여러 통: 한 통씩 목록으로
    var ph8 = new PhoneHold();
    var pr8 = ph8.Build(t0, 2, true, 8, 2, true, new List<MailRow> { iRow, kRow }, new[] { F("3 업체", 1, read: true, rows: new MailRow("박대리<park@corp.com>", "견적서 송부", "10:10", true)) });
    Console.WriteLine("     휴대폰[여러 통] " + pr8.Message?.Replace("\n", " / "));
    Check("v0.7.4 여러 통은 한 통씩", pr8.Message is { } pm8 && pm8.Split("\n– ").Length - 1 == 3 && pm8.Contains("<b>3 업체</b> 1통\n<blockquote>견적서 송부\n– 박대리</blockquote>"), pr8.Message);
}

// 23. v0.7.5 긴 설정 창을 화면 안으로
{
    var work = new System.Drawing.Rectangle(0, 0, 1512, 2110);   // 박사님 화면(작업 표시줄 뺀 높이 가정)
    var ownerR = new System.Drawing.Rectangle(100, 50, 1300, 2000);
    var big = WindowPlacement.FitDialog(new System.Drawing.Size(1100, 2600), new System.Drawing.Size(16, 39), 17, work, ownerR);
    Check("v0.7.5 설정 창: 화면 95% 안 높이", big.Height <= (int)(work.Height * 0.95) && big.Bottom <= work.Bottom && big.Top >= work.Top, big.ToString());
    Check("v0.7.5 설정 창: 줄이면 스크롤 막대 폭만큼 넓힘", big.Width == 1100 + 16 + 17, big.ToString());
    var small = WindowPlacement.FitDialog(new System.Drawing.Size(600, 400), new System.Drawing.Size(16, 39), 17, work, ownerR);
    Check("v0.7.5 설정 창: 작으면 그대로·기준 창 가운데", small.Width == 616 && small.Height == 439 && Math.Abs(small.Left + small.Width / 2 - 750) <= 1, small.ToString());
    var edge = WindowPlacement.FitDialog(new System.Drawing.Size(600, 400), new System.Drawing.Size(16, 39), 17, work, new System.Drawing.Rectangle(1400, 1900, 200, 200));
    Check("v0.7.5 설정 창: 화면 밖으로 안 나감", edge.Right <= work.Right && edge.Bottom <= work.Bottom, edge.ToString());
}

// 24. v0.7.6 휴대폰 알림 가독성: ’26.12.26 실제 알림 모양을 본뜬 여섯 통
{
    MailRow Q(string from, string subject, string time) => new(from, subject, time, true);
    const string nst = "[과기정통부] NST 소관 출연연 우수 연구성과 온라인 참여 안내(재발송)";
    var qInbox = new List<MailRow>
    {
        Q("범부처통합연구지원시스템<no@iris.go.kr>", nst, "07:10"),
        Q("범부처통합연구지원시스템<no@iris.go.kr>", nst, "07:11"),
        Q("범부처통합연구지원시스템<no@iris.go.kr>", "대표연구성과 온라인 참여안내", "07:12"),
    };
    var qKaia = new[] { Q("국토교통과학기술진흥원<a@kaia.re.kr>", "[KAIA] 건설기계 무인화 시스템 및 방법, 2026.12.24.(목))", "07:13") };
    var qBlock = new[]
    {
        Q("차단메일알림<b@x.kr>", "[차단 메일 안내] 일일 스팸 및 해킹 의심 메일 현황 안내 (12월 24일자 12시)", "07:14"),
        Q("차단메일알림<b@x.kr>", "[차단 메일 안내] 일일 스팸 및 해킹 의심 메일 현황 안내 (12월 24일자 08시)", "07:15"),
    };
    var qNow = new DateTime(2026, 12, 26, 7, 20, 0);
    var qRes = new PhoneHold().Build(qNow, 2, true, 14, 3, true, qInbox, new[]
    {
        new PhoneHold.Folder("2 KAIA KADIF", 1, true, false, qKaia),
        new PhoneHold.Folder("9 차단메일 안내", 2, true, false, qBlock),
    });
    Console.WriteLine("----- 휴대폰 글(HTML) -----\n" + qRes.Message + "\n-----");
    var qExpect = "📬 <b>새 메일 6통</b> · 받은메일함 안읽음 14통\n\n" +
        "📁 <b>받은메일함</b> 3통\n<blockquote>" + nst + " <b>×2</b>\n– 범부처통합연구지원시스템\n\n대표연구성과 온라인 참여안내\n– 범부처통합연구지원시스템</blockquote>\n\n" +
        "📁 <b>2 KAIA KADIF</b> 1통\n<blockquote>[KAIA] 건설기계 무인화 시스템 및 방법, 2026.12.24.(목))\n– 국토교통과학기술진흥원</blockquote>\n\n" +
        "🛡 9 차단메일 안내 2통";
    Check("v0.7.6 실제 알림 여섯 통 전체 모양", qRes.Message == qExpect && qRes.Html);

    PhoneMessage.Group G(string f, int n, params MailRow[] rows) => new(f, n, rows, "목록에서 찾지 못함");
    bool TagsOk(string h) => System.Text.RegularExpressions.Regex.Matches(h, "<b>").Count == System.Text.RegularExpressions.Regex.Matches(h, "</b>").Count
        && System.Text.RegularExpressions.Regex.Matches(h, "<blockquote>").Count == System.Text.RegularExpressions.Regex.Matches(h, "</blockquote>").Count
        && !System.Text.RegularExpressions.Regex.IsMatch(h.Replace("<b>", "").Replace("</b>", "").Replace("<blockquote>", "").Replace("</blockquote>", ""), "[<>]|&(?!amp;|lt;|gt;)");

    // 특수문자
    var qs = PhoneMessage.Build(new[] { G("R&D <공용>", 1, Q("AT&T <Kim><k@x.com>", "<b>굵게</b> R&D 1<2 &amp; \"인용\" _별_*표* [링크](x)", "08:00")) }, 1, 2);
    Check("v0.7.6 특수문자: 서식으로 새지 않음", TagsOk(qs) && qs.Contains("&lt;b&gt;굵게&lt;/b&gt; R&amp;D 1&lt;2 &amp;amp; \"인용\""), qs);
    Check("v0.7.6 서식 뺀 글: 원래 글자 그대로", PhoneMessage.ToPlain(qs).Contains("\n<b>굵게</b> R&D 1<2 &amp; \"인용\" _별_*표* [링크](x)\n– AT&T") && !PhoneMessage.ToPlain(qs).Contains("blockquote"), PhoneMessage.ToPlain(qs));

    // 글자 수 제한: 가장 긴 경우(메일함 40개, 긴 제목 = 전부 바뀌는 글자)
    var qLong = Enumerable.Range(0, 40).Select(i => G(new string('&', 60) + i, 5,
        Enumerable.Range(0, 5).Select(j => Q(new string('<', 90) + $"{i}-{j}", $"{i}-{j}" + new string('&', 300), "")).ToArray())).ToList();
    var qm = PhoneMessage.Build(qLong, 999, 2);
    var qmPlain = PhoneMessage.ToPlain(qm);
    Check("v0.7.6 글자 제한 4096자 안·태그 안 잘림", qmPlain.Length <= 4096 && TagsOk(qm), qmPlain.Length.ToString());

    var emoji = PhoneMessage.Build(new[] { G("받은메일함", 1, Q("가", new string('가', 79) + "😀끝", "")) }, 1, 2);
    Check("v0.7.6 이모지 가운데를 자르지 않음", emoji.Contains("<blockquote>" + new string('가', 79) + "…\n"), emoji);

    // 합치기·줄 수·못 읽은 메일
    var q10 = PhoneMessage.Build(new[] { G("받은메일함", 12, Enumerable.Range(1, 10).Select(i => Q("가", $"제목{i}", "")).ToArray()) }, 12, 2);
    Check("v0.7.6 여덟 줄까지, 나머지는 수로", q10.Contains("제목8\n") && !q10.Contains("제목9") && q10.Contains("그 밖 2통\n\n그 밖 2통은 보낸 사람·제목을 읽지 못함: 목록에서 찾지 못함"), q10);
    var qd1 = PhoneMessage.Build(new[] { G("받은메일함", 3, qInbox.ToArray()), G("9 차단메일 안내", 2, qBlock) }, 14, 1);
    Check("v0.7.6 보낸 사람까지: 제목 없음·같은 사람 합침", qd1.Contains("<blockquote>범부처통합연구지원시스템 <b>×3</b></blockquote>") && !qd1.Contains("NST") && !qd1.Contains("현황"), qd1);
    Check("v0.7.6 제목 비면 표시", PhoneMessage.Build(new[] { G("받은메일함", 1, Q("가", "", "")) }, 1, 2).Contains("(제목 없음)\n– 가"));

    // 차단메일 안내에 다른 메일이 섞이면 접지 않음
    var qMix = PhoneMessage.Build(new[] { G("9 차단메일 안내", 2, qBlock[0], Q("이주무관", "회의 자료 송부", "")) }, 1, 2);
    Check("v0.7.6 차단메일함에 다른 메일 섞이면 제목 표시", qMix.Contains("회의 자료 송부") && !qMix.Contains("🛡"), qMix);

    Check("v0.7.6 서식 거절만 다시 보냄", Telegram.IsFormatError(Telegram.ParseOk("{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: can't parse entities: Unsupported start tag\"}"))
        && !Telegram.IsFormatError(Telegram.ParseOk("{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: chat not found\"}")) && !Telegram.IsFormatError(new Telegram.SendResult(true, "")));
}

// ── v0.7.7: 알림 누락 막기 ──
{
    var d0 = new DateTime(2026, 12, 23, 11, 8, 0);   // 수요일
    // 전송 실패 종류
    Telegram.SendResult PR(string j) => Telegram.ParseOk(j);
    Check("v0.7.7 429는 다시 보냄·대기 시간 읽음", PR("{\"ok\":false,\"error_code\":429,\"description\":\"Too Many Requests\",\"parameters\":{\"retry_after\":90}}") is { Kind: Telegram.Fail.Network, RetryAfterSec: 90 });
    Check("v0.7.7 5xx·차단 안내 화면은 다시 보냄", PR("{\"ok\":false,\"error_code\":502,\"description\":\"Bad Gateway\"}").Kind == Telegram.Fail.Network && PR("<html>차단</html>").Kind == Telegram.Fail.Network);
    Check("v0.7.7 토큰·Chat ID·차단은 설정 문제", PR("{\"ok\":false,\"error_code\":401,\"description\":\"Unauthorized\"}").Kind == Telegram.Fail.Config
        && PR("{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: chat not found\"}").Kind == Telegram.Fail.Config
        && PR("{\"ok\":false,\"error_code\":403,\"description\":\"Forbidden: bot was blocked by the user\"}").Kind == Telegram.Fail.Config);
    Check("v0.7.7 글 자체 거절은 버림", PR("{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: message is too long\"}").Kind == Telegram.Fail.Rejected);

    // 보관함
    PhoneItem PI(DateTime at, string topic = PhoneOutbox.Mail, string text = "<b>새 메일</b>", bool html = true, int detail = 2) => new() { At = at, Topic = topic, Text = text, Html = html, Detail = detail, CountText = "📬 수만" };
    var box = new List<PhoneItem> { PI(d0.AddDays(-4)), PI(d0.AddHours(-13), PhoneOutbox.Login), PI(d0.AddHours(-13)), PI(d0) };
    Check("v0.7.7 기한: 새 메일 3일·상태 12시간, 버린 새 메일만 셈", PhoneOutbox.Prune(box, d0) == 1 && box.Count == 2 && box.All(i => i.Topic == PhoneOutbox.Mail));
    var many = Enumerable.Range(0, 53).Select(i => PI(d0.AddMinutes(i), i == 0 ? PhoneOutbox.Info : PhoneOutbox.Mail)).ToList();
    Check("v0.7.7 50건 넘으면 오래된 것부터", PhoneOutbox.Prune(many, d0.AddHours(1)) == 2 && many.Count == 50 && many[0].At == d0.AddMinutes(3));
    Check("v0.7.7 바로 보내면 그대로", PhoneOutbox.Render(PI(d0), d0.AddSeconds(5), 2) == ("<b>새 메일</b>", true));
    Check("v0.7.7 늦으면 원래 시각", PhoneOutbox.Render(PI(d0), d0.AddMinutes(40), 2).Text == "🕒 11:08 알림 (연결 문제로 늦게 보냄)\n<b>새 메일</b>" && PhoneOutbox.Render(PI(d0), d0.AddDays(1), 2).Text.StartsWith("🕒 12-23 11:08 "));
    Check("v0.7.7 그 사이 '메일 수만'으로 바꾸면 제목 안 보냄", PhoneOutbox.Render(PI(d0), d0, 0) == ("📬 수만", false) && PhoneOutbox.Render(PI(d0), d0, 1) == ("📬 수만", false));
    Check("v0.7.7 다시 보내는 간격", PhoneOutbox.Backoff(1, Telegram.Fail.Network).TotalSeconds == 30 && PhoneOutbox.Backoff(9, Telegram.Fail.Network).TotalMinutes == 5
        && PhoneOutbox.Backoff(1, Telegram.Fail.Network, 90).TotalSeconds == 90 && PhoneOutbox.Backoff(1, Telegram.Fail.Config).TotalMinutes == 30);
    var rt = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(new AppSettings { PhonePending = { PI(d0) }, OffUntold = true, LastAliveAt = d0 }))!;
    Check("v0.7.7 보관함은 설정에 저장돼 다시 켜도 남음", rt.PhonePending.Count == 1 && rt.PhonePending[0].Text == "<b>새 메일</b>" && rt.OffUntold && rt.LastAliveAt == d0);
    Check("v0.7.7 예전 설정에는 빈 보관함", System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"PhoneDetail\":2}")!.PhonePending.Count == 0);

    // 끊긴 까닭
    Check("v0.7.7 까닭: 12.23 실제 안내(중복 로그인)", PhoneStatus.ReasonFromText("다른 PC 또는 다른 웹브라우저에서 로그인하여 현재 접속은 강제 로그아웃 됩니다.") == PhoneStatus.Duplicate);
    Check("v0.7.7 까닭: 중복 접속·만료·장시간", PhoneStatus.ReasonFromText("중복 로그인이 감지되었습니다") == PhoneStatus.Duplicate && PhoneStatus.ReasonFromText("세션이 만료되었습니다.") == PhoneStatus.Expired
        && PhoneStatus.ReasonFromText("장시간 사용하지 않아 로그아웃되었습니다") == PhoneStatus.Expired);
    Check("v0.7.7 까닭 아닌 안내는 모름", PhoneStatus.ReasonFromText("메일을 보냈습니다.") is null && PhoneStatus.ReasonFromText("비밀번호가 일치하지 않습니다.") is null && PhoneStatus.ReasonFromText("") is null);
    Check("v0.7.7 로그인 알림에 까닭", PhoneStatus.LoginText(PhoneStatus.Duplicate).Contains("까닭: 다른 PC나 브라우저에서") && PhoneStatus.LoginText(PhoneStatus.Duplicate).Contains("비밀번호를 바꿔") && !PhoneStatus.LoginText(PhoneStatus.Unknown).Contains("비밀번호"));

    // 업무시간 재알림
    bool Rem(DateTime lost, DateTime now, bool done = false) => PhoneStatus.ShouldRemind(lost, done, now);
    Check("v0.7.7 재알림: 1시간 뒤 한 번", !Rem(d0, d0.AddMinutes(59)) && Rem(d0, d0.AddMinutes(60)) && !Rem(d0, d0.AddHours(2), true) && !PhoneStatus.ShouldRemind(null, false, d0));
    var n20 = new DateTime(2026, 12, 23, 20, 5, 0);
    Check("v0.7.7 재알림: 밤에 끊기면 다음 근무일 9시", !Rem(n20, n20.AddHours(2)) && !Rem(n20, new DateTime(2026, 12, 24, 8, 59, 0)) && Rem(n20, new DateTime(2026, 12, 24, 9, 0, 0)));
    var fri = new DateTime(2026, 12, 18, 17, 30, 0);
    Check("v0.7.7 재알림: 주말에는 안 보냄", !Rem(fri, new DateTime(2026, 12, 18, 18, 30, 0)) && !Rem(fri, new DateTime(2026, 12, 19, 10, 0, 0)) && Rem(fri, new DateTime(2026, 12, 21, 9, 0, 0)));

    // 절전
    var sw1 = new SleepWatch();
    Check("v0.7.7 절전: 들어갈 때 한 번", sw1.OnSuspend(d0)); sw1.Told(true);
    sw1.OnResume(d0.AddMinutes(20), false); 
    Check("v0.7.7 절전: 저절로 잠깐 깼다 다시 자면 안 알림", sw1.Tick(d0.AddMinutes(20.5), false) is null && !sw1.OnSuspend(d0.AddMinutes(21)));
    sw1.OnResume(d0.AddHours(3), false); sw1.OnResume(d0.AddHours(3), true);
    Check("v0.7.7 절전: 알렸으면 깨어난 뒤 조용", sw1.Tick(d0.AddHours(3).AddSeconds(30), true) is null);
    Check("v0.7.7 절전: 다음 절전은 다시 알림", sw1.OnSuspend(d0.AddHours(4)));
    var sw2 = new SleepWatch();
    sw2.Tick(d0, true); sw2.OnSuspend(d0.AddSeconds(10)); sw2.Told(false);
    sw2.OnResume(d0.AddHours(1), true);
    Check("v0.7.7 절전: 못 알렸으면 깨어난 뒤 멈춘 시간을 한 번", sw2.Tick(d0.AddHours(1), true) == (d0.AddSeconds(10), d0.AddHours(1)) && sw2.Tick(d0.AddHours(1).AddSeconds(30), true) is null);
    var sw3 = new SleepWatch();
    sw3.Tick(d0, true);
    Check("v0.7.7 절전: 신호를 못 받아도 빈 시간으로 알아챔(사용자가 돌아온 뒤)", sw3.Tick(d0.AddHours(2), false) is null && sw3.Tick(d0.AddHours(2).AddSeconds(30), true) == (d0, d0.AddHours(2)));
    var sw4 = new SleepWatch();
    sw4.Tick(d0, true); sw4.OnSuspend(d0.AddSeconds(5)); sw4.OnResume(d0.AddMinutes(3), true);
    Check("v0.7.7 절전: 10분 안 되는 절전은 깨어난 뒤 안 알림", sw4.Tick(d0.AddMinutes(3.5), true) is null && sw4.OnSuspend(d0.AddMinutes(5)));
    var sw5 = new SleepWatch();   // 깨어남 신호를 못 받은 짧은 절전 뒤에도 다음 절전을 알림
    sw5.OnSuspend(d0); sw5.Told(true); sw5.Tick(d0.AddMinutes(3), true); sw5.Tick(d0.AddMinutes(3.5), true);
    Check("v0.7.7 절전: 깨어남 신호가 없어도 멈추지 않음", sw5.OnSuspend(d0.AddMinutes(30)));

    // 휴대폰 중요 메일 ⚠
    var kw7 = MailAlert.ParseKeywords(MailAlert.DefaultKeywords);
    MailRow R7(string s, string t) => new(s, t, "2026-12-23 11:00", true);
    var inb7 = new PhoneMessage.Group("받은메일함", 2, new[] { R7("김대리<k@kotsa.or.kr>", "주간 회의 자료"), R7("박비서<p@assembly.go.kr>", "자료 요청 <드림>") });
    var mol7 = new PhoneMessage.Group("1 국토부", 1, new[] { R7("이주무관<l@korea.kr>", "협조 요청") });
    var oth7 = new PhoneMessage.Group("2 업체", 1, new[] { R7("홍길동<h@x.com>", "견적 회신") });
    var im2 = PhoneMessage.Build(new[] { oth7, inb7, mol7 }, 14, 2, kw7);
    Check("v0.7.7 휴대폰: 맨 위에 ⚠ 중요 메일 수와 낱말", im2.StartsWith("⚠️ <b>중요 메일 2통</b> (assembly.go.kr, 국토부)\n📬 <b>새 메일 4통</b>"), im2);
    Check("v0.7.7 휴대폰: 중요한 메일함·메일 먼저, 굵게", im2.IndexOf("자료 요청") < im2.IndexOf("주간 회의") && im2.IndexOf("1 국토부") < im2.IndexOf("2 업체") && im2.Contains("⚠️ <b>자료 요청 &lt;드림&gt;</b>\n– 박비서"), im2);
    Check("v0.7.7 휴대폰: 중요 메일 없으면 예전과 같음", PhoneMessage.Build(new[] { oth7 }, 3, 2, kw7) == PhoneMessage.Build(new[] { oth7 }, 3, 2));
    var urg7 = new PhoneMessage.Group("받은메일함", 1, new[] { R7("김대리<k@kotsa.or.kr>", "[긴급] 서버 점검") });
    var im1 = PhoneMessage.Build(new[] { urg7 }, 3, 1, kw7);
    Check("v0.7.7 '보낸 사람까지': 제목에서 걸린 낱말은 안 보냄", im1.StartsWith("⚠️ <b>중요 메일 1통</b>\n") && !im1.Contains("긴급") && !im1.Contains("서버"), im1);
    var many7 = new PhoneMessage.Group("받은메일함", 11, Enumerable.Range(1, 10).Select(i => R7("가", $"일반{i}")).Append(R7("나", "긴급 회신")).ToArray());
    var im8 = PhoneMessage.Build(new[] { many7, mol7 }, 20, 2, kw7);
    Check("v0.7.7 휴대폰: 여덟 줄 제한에도 중요 메일은 모두 나옴", im8.Contains("긴급 회신") && im8.Contains("협조 요청") && im8.Contains("일반6") && !im8.Contains("일반7") && im8.Contains("그 밖 4통"), im8);
    Check("v0.7.7 휴대폰: 못 읽어도 메일함 이름이 중요하면 표시", PhoneMessage.Build(new[] { new PhoneMessage.Group("1 국토부", 2, Array.Empty<MailRow>(), "못 읽음") }, 3, 2, kw7).StartsWith("⚠️ <b>중요 메일 2통</b> (국토부)"));
    Check("v0.7.7 휴대폰: 차단메일 안내는 중요로 안 봄", PhoneMessage.ImportantCount(new PhoneMessage.Group("9 차단메일 안내", 1, new[] { R7("국회", "[차단메일] 국회 안내") }), kw7) == 0);
    var cnt7 = new PhoneHold().Build(d0, 0, true, 14, 2, true, inb7.Mails, new[] { new PhoneHold.Folder("2 업체", 1, true, false, oth7.Mails) }, kw7);
    Check("v0.7.7 '메일 수만': ⚠ 통수만, 보낸 사람·제목·낱말 없음", cnt7.Message == "⚠️ 중요 메일 1통\n📬 [2 업체] 새 메일\n받은메일함 +2, 2 업체 +1\n받은메일함 안읽음 14통" && !cnt7.Html, cnt7.Message ?? "");
    var det7 = new PhoneHold().Build(d0, 2, true, 14, 2, true, inb7.Mails, Array.Empty<PhoneHold.Folder>(), kw7);
    Check("v0.7.7 보관용 '메일 수만' 글도 함께 만듦", det7.Html && det7.CountText.StartsWith("⚠️ 중요 메일 1통\n📬 새 업무메일\n") && !det7.CountText.Contains("박비서"));
    Check("v0.7.7 중요 메일 강조를 끄면 ⚠ 없음", !new PhoneHold().Build(d0, 2, true, 14, 2, true, inb7.Mails, Array.Empty<PhoneHold.Folder>()).Message!.Contains("⚠"));
}

// 10. 도메인 비교는 WebViewSetup(WinForms 의존)에 있어 여기선 생략
Console.WriteLine($"\n결과: {pass} 통과, {fail} 실패");
return fail == 0 ? 0 : 1;
