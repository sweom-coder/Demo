package app.webmailnotifier.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime

/** windows/tests/AnalyzerTests 의 검사 항목을 그대로 옮긴 것(텔레그램·인증서·설정파일 항목 제외). */
class CoreTest {

    private fun p(title: String, text: String, pv: Boolean = false, pa: Boolean = false, url: String = "https://mail.example.or.kr/mail/list") =
        PageSnapshot(url, title, text, pv, pa)

    private val inbox = p("웹메일 - 받은편지함", "메일쓰기\n받은편지함\n12\n보낸편지함\n임시보관함 3\n스팸메일함\n안읽은 메일 12\n2026.12.01 회의자료 송부")

    @Test fun candidates_basic() {
        val c = MailAnalyzer.findCandidates(inbox)
        assertTrue(c.any { it.label.startsWith("받은편지함") && it.count == 12 })
        assertTrue(c.any { it.label.startsWith("안읽은 메일") && it.count == 12 })
        assertFalse(c.any { it.label.contains("메일쓰기") })
        assertTrue(MailAnalyzer.findCandidates(p("x", "받은편지함(5)")).any { it.count == 5 })
        assertTrue(MailAnalyzer.findCandidates(p("x", "받은편지함\n메일 목록입니다\n2026")).isEmpty())
    }

    @Test fun recount_with_picked_candidate() {
        val pick = MailAnalyzer.findCandidates(inbox).first { it.label.startsWith("받은편지함") }
        val s = Criteria(pick.pattern, pick.index)
        val later = p("웹메일 - 받은편지함", "메일쓰기\n받은편지함\n15\n보낸편지함\n임시보관함 3\n안읽은 메일 15")
        val r = MailAnalyzer.analyze(later, s)
        assertEquals(CheckStatus.Ok, r.status); assertEquals(15, r.count)

        // 창 제목 (N)
        val tc = MailAnalyzer.findCandidates(p("받은편지함 (7) - Mail", "목록"))
        assertEquals(7, tc[0].count); assertTrue(tc[0].label.startsWith("창 제목"))
        assertEquals(9, MailAnalyzer.analyze(p("받은편지함 (9) - Mail", "x"), Criteria(tc[0].pattern, 0)).count)

        // 로그인 화면
        assertEquals(CheckStatus.LoginRequired, MailAnalyzer.analyze(p("로그인", "아이디 비밀번호", pv = true), s).status)
        assertEquals(CheckStatus.LoginRequired, MailAnalyzer.analyze(p("SSO", "인증", url = "https://sso.example.or.kr/login.do"),
            s.copy(loginUrlKeyword = "login")).status)
        assertEquals(CheckStatus.LoginRequired, MailAnalyzer.analyze(p("x", "OTP 입력", pa = true), s.copy(missingAsZero = true)).status)

        // 숫자 없음
        val zero = p("웹메일", "메일쓰기\n받은편지함\n보낸편지함")
        assertEquals(0, MailAnalyzer.analyze(zero, s.copy(missingAsZero = true)).count)
        assertEquals(CheckStatus.NotFound, MailAnalyzer.analyze(zero, s.copy(missingAsZero = false)).status)
        assertEquals(CheckStatus.NotFound, MailAnalyzer.analyze(inbox, Criteria()).status)
    }

    @Test fun index_and_invalid_regex() {
        val two = p("x", "새 메일 1 알림설정\n폴더\n새 메일 4")
        val tc2 = MailAnalyzer.findCandidates(two).filter { it.label.startsWith("새 메일") }
        assertEquals(2, tc2.size); assertEquals(1, tc2[1].index); assertEquals(4, tc2[1].count)
        assertEquals(4, MailAnalyzer.extractCount(two, tc2[1].pattern, 1))
        assertFalse(MailAnalyzer.isValidPattern("(\\d+"))
        assertNull(MailAnalyzer.extractCount(inbox, "(\\d+", 0))
    }

    @Test fun json_parse_and_frames() {
        val snap = MailAnalyzer.parseScriptResult("{\"u\":\"https://m/x\",\"t\":\"받은편지함 (2)\",\"b\":\"본문\\n받은편지함 2\",\"pv\":false,\"pa\":true}")
        assertTrue(snap.title == "받은편지함 (2)" && snap.pwAny && !snap.pwVisible && snap.text.contains('\n'))

        val fjson = "{\"u\":\"https://webmail.kotsa.or.kr/\",\"t\":\"웹메일\",\"pv\":false,\"pa\":false,\"f\":[" +
            "{\"p\":\"\",\"u\":\"/\",\"x\":\"\"}," +
            "{\"p\":\"0\",\"u\":\"/top.do\",\"x\":\"이해충돌 신고 URL 로그아웃\"}," +
            "{\"p\":\"1\",\"u\":\"/left.do\",\"x\":\"메일쓰기\\n받은편지함 4\\n보낸편지함\"}," +
            "{\"p\":\"2\",\"u\":\"/list.do\",\"x\":\"메일제목 날짜 크기\\n2026/12/01 16:56 202.63KB\"}]}"
        val fs = MailAnalyzer.parseScriptResult(fjson)
        val c = MailAnalyzer.findCandidates(fs).firstOrNull { it.label.startsWith("받은편지함 4") }
        assertNotNull(c); assertEquals("1", c!!.framePath); assertEquals("/left.do", c.frameUrl); assertEquals(4, c.count)
        assertEquals(4, MailAnalyzer.analyze(fs, Criteria(c.pattern, c.index)).count)
    }

    private fun kotsa(folders: String, header: String): PageSnapshot = MailAnalyzer.parseScriptResult(
        "{\"u\":\"https://webmail.kotsa.or.kr/\",\"t\":\"한국교통안전공단\",\"pv\":false,\"pa\":false,\"f\":[" +
            "{\"p\":\"\",\"u\":\"/\",\"x\":\"\"}," +
            "{\"p\":\"0\",\"u\":\"/top.do\",\"x\":" + JSONObject.quote("웹메일 33 주소록 웹폴더") + "}," +
            "{\"p\":\"1\",\"u\":\"/left.do\",\"x\":" + JSONObject.quote(folders) + "}," +
            "{\"p\":\"2\",\"u\":\"/list.do\",\"x\":" + JSONObject.quote(header) + "}]}")

    private val tree0 = "메일쓰기 내게쓰기\n받은메일함 33\n보낸메일함\n✔수신확인\n임시(예약)보관함\n청구서함\n스팸메일함 28\n휴지통\n내 메일함\n- 1 KATRI 커넥 19\n- 1 국토부\n- 2 KAIA KADIF\n- 3 업체\n- 4 복지 사내안내 2\n- 7 CSMS 심사 관련 55\n- 스팸 126"
    private val list0 = "받은메일함 33/1077통 안 읽은 메일 삭제 새로고침\n보낸사람 제목 날짜 크기\n국토부 협의 요청 3건 2026/12/01 16:56 202.63KB\nRE: 국토부 2026/11/30 13:45"

    @Test fun kotsa_layout() {
        val k0 = kotsa(tree0, list0)
        val kc = MailAnalyzer.findCandidates(k0)
        val kInbox = kc.firstOrNull { it.label.startsWith("받은메일함 33") && it.framePath == "1" }
        assertNotNull(kInbox)
        assertEquals(kInbox, MailAnalyzer.autoInboxCandidate(k0))
        assertFalse(kc.any { it.label.contains("1077") })
        assertEquals(0, MailAnalyzer.extractFolderCount(k0, "국토부", "1"))
        assertEquals(0, MailAnalyzer.extractFolderCount(k0, "국토부", ""))
        assertEquals(19, MailAnalyzer.extractFolderCount(k0, "KATRI 커넥", "1"))
        assertEquals(55, MailAnalyzer.extractFolderCount(k0, "CSMS 심사관련", "1"))
        assertNull(MailAnalyzer.extractFolderCount(k0, "없는함", "1"))
        val k1 = kotsa(tree0.replace("- 1 국토부", "- 1 국토부 2").replace("받은메일함 33", "받은메일함 34"), list0)
        assertEquals(2, MailAnalyzer.extractFolderCount(k1, "국토부", "1"))
        val crit = Criteria(kInbox!!.pattern, kInbox.index)
        assertEquals(34, MailAnalyzer.analyze(k1, crit).count)
        val k2 = kotsa(tree0.replace("받은메일함 33", "받은메일함"), list0)
        assertEquals(0, MailAnalyzer.analyze(k2, crit.copy(missingAsZero = true)).count)

        val fl = MailAnalyzer.listFolders(k0)
        assertTrue(fl.any { it.first == "받은메일함" && it.second == 33 })
        assertTrue(fl.any { it.first == "1 국토부" && it.second == 0 })
        assertTrue(fl.any { it.first == "7 CSMS 심사 관련" && it.second == 55 })
        assertFalse(fl.any { it.first.contains("메일쓰기") || it.first.contains("수신확인") || it.first == "내 메일함" })
        assertFalse(fl.any { it.first.contains("협의 요청") })
        val bl = MailAnalyzer.listFolders(kotsa("받은메일함\n33\n보낸메일함\n- 1 국토부\n(2)\n- 2 KAIA KADIF", list0))
        assertTrue(bl.any { it.first == "받은메일함" && it.second == 33 } && bl.any { it.first == "1 국토부" && it.second == 2 })
        assertEquals(2, MailAnalyzer.extractFolderCount(k1, "1 국토부", "1"))

        // 연결 오류 화면
        val err = PageSnapshot("chrome-error://chromewebdata/", "webmail.kotsa.or.kr",
            "\n웹페이지를 사용할 수 없음\nwebmail.kotsa.or.kr 서버 IP 주소를 찾을 수 없습니다.\nERR_NAME_NOT_RESOLVED", false, false)
        val er = MailAnalyzer.analyze(err, crit.copy(missingAsZero = true))
        assertEquals(CheckStatus.Error, er.status); assertEquals(-1, er.count)

        assertTrue(MailAnalyzer.inboxListShown(k0))
        assertEquals("2", MailAnalyzer.inboxListFrame(k0)?.path)
        assertEquals("/list.do", MailAnalyzer.inboxListFrame(k0)?.url)
        assertFalse(MailAnalyzer.inboxListShown(kotsa(tree0, "1 국토부 0/12통\n보낸사람 제목")))
    }

    @Test fun noise_removal() {
        val mixed = "기본메일 33\n뤼튼AI\n이해충돌 신고 URL\nTS적극행정 24\n엄성욱님\n새창쓰기\n중요 메일\n안 읽은 메일\n읽은 메일(내부)\n" +
            "받은메일함 33\n보낸메일함\n휴지통\n내 메일함\n메일함 관리 메일함 추가\n- 1 국토부\n- 7 CSMS 심사 관련 55\n" +
            "116.82KB\n사이버보안 이슈 발생 보고_테슬라코리아 삭제\n2026/11/12 15:\n29\n교보문고<noreply@kyobobook.com>\n처음이전12345678910다음마지막"
        val mx = MailAnalyzer.listFolders(PageSnapshot("u", "t", "\n" + mixed, false, false))
        assertFalse(mx.any { it.first.contains("KB") || it.first.startsWith("2026") || it.first.contains("@") || it.first.contains("처음") || it.first.endsWith("삭제") || it.first.endsWith("님") })
        assertFalse(mx.any { it.first.contains("메일함 관리") || it.first.contains("중요 메일") || it.first.contains("안 읽은") || it.first == "새창쓰기" || it.first.startsWith("기본메일") })
        assertFalse(mx.any { it.first.contains("뤼튼") || it.first.contains("이해충돌") || it.first.contains("TS적극행정") })
        assertTrue(mx.any { it.first == "1 국토부" } && mx.any { it.first == "7 CSMS 심사 관련" && it.second == 55 } && mx.any { it.first == "받은메일함" && it.second == 33 })

        val panel = "메일쓰기내게쓰기\n골라보기 중요 메일안 읽은 메일읽은 메일(내부)\n받은메일함 33\n보낸메일함 ✔수신확인\n임시(예약)보관함\n스팸메일함 28\n휴지통\n내 메일함 메일함 관리 메일함 추가\n- 1 KATRI 커넥 20\n- 1 국토부\n- 7 CSMS 심사 관련 55\n- 98 인증현황조사\n공유폴더\n사용자 검색\n메일용량 4.26GB / 5.0GB 85%"
        val pl = MailAnalyzer.listFolders(PageSnapshot("u", "t", "", false, false, null, panel))
        assertEquals("받은메일함,보낸메일함,임시(예약)보관함,스팸메일함,휴지통,1 KATRI 커넥,1 국토부,7 CSMS 심사 관련,98 인증현황조사",
            pl.joinToString(",") { it.first })
        assertEquals(0, MailAnalyzer.extractFolderCount(PageSnapshot("u", "t", "", false, false, null, panel), "1 국토부", ""))
    }

    @Test fun mail_rows_and_new_mail() {
        val r1 = MailList.parseRow("", listOf("김정기<jkkim@kotsa.or.kr>", "[첨부][자율주행차 포럼-SC 32] 4차 정기회의 안내 삭제", "2026/12/01 15:07", "328.75KB"), true)!!
        assertEquals("김정기<jkkim@kotsa.or.kr>", r1.sender)
        assertEquals("[첨부][자율주행차 포럼-SC 32] 4차 정기회의 안내", r1.subject)
        assertEquals("2026/12/01 15:07", r1.date)
        assertEquals("김정기", MailList.nameOnly(r1.sender))
        assertEquals("s5109pjh", MailList.nameOnly("s5109pjh@hyundai.com"))
        assertEquals("교보문고", MailList.nameOnly("교보문고<noreply@k…"))
        val r2 = MailList.parseRow("chang.jaesung@byd.com\tRE: BYD 코리아 변경신고 관련 정보\t2026/12/01 14:25\t1.12MB", emptyList(), false)!!
        assertEquals("chang.jaesung@byd.com", r2.sender); assertTrue(r2.subject.startsWith("RE: BYD"))
        val r3 = MailList.parseRow("", listOf("☆", "국토교통부 자동차정책과<a@molit.go.kr>", "자동차관리법 시행규칙 개정 의견조회", "2026/12/02 17:46", "45.1KB"), true)!!
        assertTrue(r3.sender.startsWith("국토교통부") && r3.subject.startsWith("자동차관리법"))

        val seen = MailList.remember(emptyList(), listOf(r1, r2))
        val newRow = MailRow("국토교통부 자동차정책과<a@molit.go.kr>", "자동차관리법 시행규칙 개정 의견조회", "2026/12/02 17:46", true)
        val found = MailList.findNew(listOf(newRow, r1, r2), seen.toSet(), 1)
        assertEquals(1, found.size); assertTrue(found[0].subject.contains("시행규칙"))
        assertTrue(MailList.findNew(listOf(r1, r2), emptySet(), 1).isEmpty())
        assertEquals(1, MailList.findNew(listOf(newRow, r1, r2), setOf("x"), 1).size)

        val rowsJson = "[{\"t\":\"x\",\"c\":[\"☆\",\"국토교통부 자동차정책과<a@molit.go.kr>\",\"자동차관리법 시행규칙 개정 의견조회\",\"2026/12/02 17:46\",\"45.1KB\"],\"u\":true}]"
        val parsed = MailList.parse(rowsJson)
        assertEquals(1, parsed.size); assertTrue(parsed[0].unread)

        // 휴대폰 알림 문구
        val n0 = Rules.newMailNotice(emptyList(), listOf("받은메일함 +1"), 34, found, Rules.DETAIL_COUNT)
        val n1 = Rules.newMailNotice(emptyList(), listOf("받은메일함 +1"), 34, found, Rules.DETAIL_SENDER)
        val n2 = Rules.newMailNotice(emptyList(), listOf("받은메일함 +1"), 34, found, Rules.DETAIL_SUBJECT)
        val all0 = n0.title + n0.text + n0.lines; val all1 = n1.title + n1.text + n1.lines; val all2 = n2.title + n2.text + n2.lines
        assertTrue(!all0.contains("국토교통부") && !all0.contains("시행규칙") && all0.contains("34통"))
        assertTrue(all1.contains("국토교통부 자동차정책과") && !all1.contains("시행규칙") && !all1.contains("molit"))
        assertEquals("국토교통부 자동차정책과", n2.title); assertEquals("자동차관리법 시행규칙 개정 의견조회", n2.text)
        val nf = Rules.newMailNotice(listOf("국토부"), listOf("국토부 +1"), 34, emptyList(), Rules.DETAIL_SUBJECT)
        assertTrue(nf.title.startsWith("[국토부] 새 업무메일 1통"))
        val nm = Rules.newMailNotice(emptyList(), listOf("받은메일함 +2"), 35, listOf(newRow, r1), Rules.DETAIL_SUBJECT)
        assertEquals("새 업무메일 2통", nm.title); assertEquals(3, nm.lines.size)
    }

    @Test fun hours_session_domain() {
        assertTrue(Rules.inActiveHours(7, 21, LocalDateTime.of(2026, 12, 1, 9, 0)))
        assertFalse(Rules.inActiveHours(7, 21, LocalDateTime.of(2026, 12, 1, 22, 0)))
        assertTrue(Rules.inActiveHours(22, 6, LocalDateTime.of(2026, 12, 1, 23, 0)))
        assertTrue(Rules.inActiveHours(0, 24, LocalDateTime.of(2026, 12, 1, 3, 0)))
        val login = LocalDateTime.of(2026, 12, 1, 8, 0)
        assertFalse(Rules.sessionExpired(10, login, LocalDateTime.of(2026, 12, 1, 17, 0)))
        assertTrue(Rules.sessionExpired(10, login, LocalDateTime.of(2026, 12, 1, 19, 0)))
        assertFalse(Rules.sessionExpired(0, login, LocalDateTime.of(2026, 12, 9, 19, 0)))
        assertFalse(Rules.isExternal("https://sso.kotsa.or.kr/login", "https://webmail.kotsa.or.kr/"))
        assertTrue(Rules.isExternal("https://www.naver.com/x", "https://webmail.kotsa.or.kr/"))
        assertTrue(Rules.isExternal("https://www.molit.go.kr/", "https://webmail.kotsa.or.kr/"))
        assertFalse(Rules.isExternal("javascript:void(0)", "https://webmail.kotsa.or.kr/"))
        assertEquals("kotsa.or.kr", Rules.baseDomain("webmail.kotsa.or.kr"))
        assertEquals("example.com", Rules.baseDomain("a.b.example.com"))
    }

    // Windows v0.6.1 과 같은 보강: 오늘 온 메일은 시각만, 다른 날짜 형식, 칸이 합쳐진 화면
    @Test fun mail_rows_date_forms_and_key() {
        val t1 = MailList.parseRow("", listOf("☆", "홍길동<hong@molit.go.kr>", "자동차 사이버보안 고시 개정(안) 검토 요청 삭제", "09:35", "12.3KB"), true)!!
        assertEquals("홍길동<hong@molit.go.kr>", t1.sender); assertEquals("자동차 사이버보안 고시 개정(안) 검토 요청", t1.subject); assertEquals("09:35", t1.date)
        val t2 = MailList.parseRow("", listOf("이순신", "회의 자료", "26.12.01 14:05", "1.1MB"), false)!!
        assertEquals("이순신", t2.sender); assertEquals("26.12.01 14:05", t2.date)
        val t3 = MailList.parseRow("", listOf("김민수", "[긴급] 14:00 회의실 변경", "오후 3:05", "8KB"), true)!!
        assertEquals("[긴급] 14:00 회의실 변경", t3.subject); assertEquals("오후 3:05", t3.date)
        val t4 = MailList.parseRow("", listOf("박영희", "출장 결과 보고", "12/01 18:20", "20KB"), false)!!
        assertEquals("박영희", t4.sender); assertEquals("12/01 18:20", t4.date)
        val t5 = MailList.parseRow("최현우<c@a.kr>\n보안점검 결과 회신\n2026/12/01 11:02\n3.2KB", listOf("최현우<c@a.kr>"), false)!!
        assertEquals("보안점검 결과 회신", t5.subject)
        val t6 = MailList.parseRow("", listOf("☆", "홍길동", "검토 요청", "삭제", "09:35", "12.3KB"), true)!!
        assertEquals("검토 요청", t6.subject)
        // 실제 화면(table#mailList_b): 보낸 사람·제목이 한 칸에 위아래로, 날짜·크기가 다른 한 칸에
        val t7 = MailList.parseRow("", listOf("홍길동", "'26년 자동차 사이버보안 회의 (12/10 수)", "삭제", "2026/12/03 06:03", "50.56KB"), true)!!
        assertEquals("홍길동", t7.sender); assertEquals("'26년 자동차 사이버보안 회의 (12/10 수)", t7.subject); assertEquals("2026/12/03 06:03", t7.date)
        // 제목이 먼저 나오는 화면: '삭제' 버튼 앞 칸이 제목
        val t8 = MailList.parseRow("", listOf("[국토부] 11/23~11/26 출장 결과 보고", "삭제", "김정기", "2026/12/02 18:08", "243.44KB"), false)!!
        assertEquals("김정기", t8.sender); assertEquals("[국토부] 11/23~11/26 출장 결과 보고", t8.subject)
        // 제목 뒤에 다른 표시가 더 있어도 '삭제' 버튼 앞 칸이 제목
        val t9 = MailList.parseRow("", listOf("이영희", "의견조회 회신 삭제", "첨부", "2026/12/02 17:43 599.81KB"), false)!!
        assertEquals("이영희", t9.sender); assertEquals("의견조회 회신", t9.subject); assertEquals("2026/12/02 17:43", t9.date)

        val today = MailRow("홍길동<hong@molit.go.kr>", "고시 개정 검토", "09:35", true)
        val nextDay = MailRow("홍길동<hong@molit.go.kr>", "고시 개정 검토", "2026/12/02 09:35", false)
        assertEquals(today.key, nextDay.key)
        assertEquals(MailRow("a", "b", "오후 3:05", false).key, MailRow("a", "b", "2026/12/02 15:05", false).key)
        val seenToday = MailList.remember(emptyList(), listOf(today))
        assertTrue(MailList.findNew(listOf(nextDay), seenToday.toSet(), 1).isEmpty())
    }

    @Test fun mail_dates() {
        val now = LocalDateTime.of(2026, 12, 2, 10, 0)
        assertEquals(LocalDateTime.of(2026, 12, 2, 9, 35), MailDates.parse("09:35", now))
        assertEquals(LocalDateTime.of(2026, 12, 2, 15, 5), MailDates.parse("오후 3:05", now))
        assertEquals(LocalDateTime.of(2026, 12, 1, 15, 7), MailDates.parse("2026/12/01 15:07", now))
        assertEquals(LocalDateTime.of(2026, 12, 1, 14, 5), MailDates.parse("26.12.01 14:05", now))
        assertEquals(LocalDateTime.of(2026, 12, 1, 18, 20), MailDates.parse("12/01 18:20", now))
        assertEquals(LocalDateTime.of(2026, 11, 30, 0, 0), MailDates.parse("2026-11-30", now))
        assertEquals(LocalDateTime.of(2025, 12, 30, 8, 0), MailDates.parse("12/30 08:00", now))   // 연도 없는 미래 날짜는 작년
        assertEquals(null, MailDates.parse("어제", now))
        assertEquals(LocalDateTime.of(2026, 12, 1, 15, 7), MailDates.parse("어제 15:07", now))
        assertEquals(LocalDateTime.of(2026, 12, 2, 9, 35), MailDates.parse("오늘 09:35", now))
        assertEquals("09:35", MailDates.short("09:35", now))
        assertEquals("15:07", MailDates.short("2026/12/01 15:07", now))
        assertEquals("11/28", MailDates.short("2026/11/28 15:07", now))
        assertEquals("모름", MailDates.short("모름", now))
    }

    @Test fun mail_store_and_home_list() {
        val now = LocalDateTime.of(2026, 12, 2, 10, 0)
        val kw = Home.parseKeywords("국회, 의원실,긴급 , 의견조회,,의원실")
        assertEquals(listOf("국회", "의원실", "긴급", "의견조회"), kw)

        val a = MailRow("김정기<jkkim@kotsa.or.kr>", "4차 정기회의 안내", "2026/12/01 15:07", false)
        val b = MailRow("박영희", "출장 결과 보고", "2026/11/28 18:20", true)
        val store = MailStore()
        assertTrue(store.isEmpty()); assertFalse(store.has(""))
        // 처음 읽은 목록은 새 메일로 치지 않는다
        assertTrue(store.update("", listOf(a, b), 1_000).isEmpty())
        assertTrue(store.has("")); assertEquals(0L, store.items("")[0].firstSeenAt)

        val c = MailRow("OO의원실<x@assembly.go.kr>", "자료 요구(자동차 사이버보안)", "09:35", true)
        val d = MailRow("홍길동", "점심 약속", "09:40", true)
        val fresh = store.update("", listOf(d, c, a, b, a), 2_000)
        assertEquals(listOf(d, c), fresh)
        assertEquals(4, store.items("").size)   // 같은 줄 중복 제거
        assertEquals(2_000L, store.find("|" + c.key)!!.firstSeenAt)
        // 다음 날 날짜 표시가 바뀌어도 처음 본 시각은 유지
        store.update("", listOf(d, c.copy(date = "2026/12/02 09:35"), a, b), 3_000)
        assertEquals(2_000L, store.items("").first { it.row.subject.startsWith("자료 요구") }.firstSeenAt)

        val m = MailRow("국토교통부 자동차정책과<a@molit.go.kr>", "시행규칙 개정 관련", "2026/12/01 17:46", true)
        val mRead = MailRow("국토교통부", "지난 회신", "2026/11/20 11:00", false)
        assertTrue(store.update("1 국토부", listOf(m, mRead), 3_000).isEmpty())

        assertEquals("국토부", Home.folderLabel("1 국토부")); assertEquals("국토부", Home.folderLabel("- 1. 국토부")); assertEquals("CSMS 심사", Home.folderLabel("CSMS 심사"))
        assertEquals("낱말: 의원실", Home.importantReason(c, "", kw))
        assertEquals("1 국토부", Home.importantReason(mRead, "1 국토부", kw))
        assertEquals(null, Home.importantReason(d, "", kw))
        assertEquals("낱말: 의견조회", Home.importantReason(MailRow("x", "개정안 의견 조회 요청", "09:00", true), "", kw))

        val all = Home.build(store.all(), null, false, kw, 1_500, now)
        val text = all.map { e -> when (e) { is HomeEntry.Header -> "# ${e.title} ${e.count}"; is HomeEntry.Mail -> (if (e.isNew) "N " else "  ") + e.item.row.subject + " @" + e.time + (e.reason?.let { " [$it]" } ?: "") } }
        assertEquals(listOf(
            "# 챙길 메일 2",
            "N 자료 요구(자동차 사이버보안) @09:35 [낱말: 의원실]",
            "  시행규칙 개정 관련 @17:46 [1 국토부]",
            "# 오늘 1",
            "N 점심 약속 @09:40",
            "# 어제 1",
            "  4차 정기회의 안내 @15:07",
            "# 이전 2",
            "  출장 결과 보고 @11/28",
            "  지난 회신 @11/20 [1 국토부]",
        ), text)
        assertEquals(2, Home.newCount(store.all(), 1_500)); assertEquals(0, Home.newCount(store.all(), 5_000))

        // 메일함별, 안읽은 메일만
        val inboxUnread = Home.build(store.all(), "", true, kw, 5_000, now).filterIsInstance<HomeEntry.Mail>().map { it.item.row.subject }
        assertEquals(listOf("자료 요구(자동차 사이버보안)", "점심 약속", "출장 결과 보고"), inboxUnread)
        val folder = Home.build(store.all(), "1 국토부", false, kw, 5_000, now)
        assertEquals(2, folder.filterIsInstance<HomeEntry.Mail>().size)
        assertTrue((folder[0] as HomeEntry.Header).important)

        // 감시 대상에서 뺀 메일함은 버리고, 로그아웃하면 모두 지운다
        store.retain(listOf("다른함")); assertFalse(store.has("1 국토부")); assertTrue(store.has(""))
        store.clear(); assertTrue(store.isEmpty()); assertFalse(store.has(""))
    }

    @Test fun session_extension_quiet_hours_state() {
        assertEquals(10, Rules.sessionLimitHours(10, 0)); assertEquals(14, Rules.sessionLimitHours(10, 4)); assertEquals(16, Rules.sessionLimitHours(10, 8))
        assertEquals(0, Rules.sessionLimitHours(0, 4)); assertEquals(16, Rules.sessionLimitHours(16, 4))
        assertEquals(4, Rules.extendedExtra(10, 0)); assertEquals(6, Rules.extendedExtra(10, 4)); assertEquals(6, Rules.extendedExtra(10, 6))
        assertTrue(Rules.canExtend(10, 0)); assertTrue(Rules.canExtend(10, 4)); assertFalse(Rules.canExtend(10, 6)); assertFalse(Rules.canExtend(16, 0)); assertFalse(Rules.canExtend(0, 0))
        val login = LocalDateTime.of(2026, 12, 2, 8, 0)
        assertEquals(20L, Rules.sessionRemaining(10, 0, login, LocalDateTime.of(2026, 12, 2, 17, 40))!!.toMinutes())
        assertEquals(260L, Rules.sessionRemaining(10, 4, login, LocalDateTime.of(2026, 12, 2, 17, 40))!!.toMinutes())
        assertEquals(null, Rules.sessionRemaining(0, 0, login, login)); assertEquals(null, Rules.sessionRemaining(10, 0, null, login))
        assertFalse(Rules.sessionExpired(Rules.sessionLimitHours(10, 4), login, LocalDateTime.of(2026, 12, 2, 19, 0)))
        assertTrue(Rules.sessionExpired(Rules.sessionLimitHours(10, 4), login, LocalDateTime.of(2026, 12, 2, 22, 1)))
        assertEquals("3시간 20분", Rules.durationText(java.time.Duration.ofMinutes(200))); assertEquals("27분", Rules.durationText(java.time.Duration.ofMinutes(27))); assertEquals("2시간", Rules.durationText(java.time.Duration.ofMinutes(120)))

        assertTrue(Rules.inQuietHours(true, 22, 7, LocalDateTime.of(2026, 12, 2, 23, 0)))
        assertTrue(Rules.inQuietHours(true, 22, 7, LocalDateTime.of(2026, 12, 2, 6, 59)))
        assertFalse(Rules.inQuietHours(true, 22, 7, LocalDateTime.of(2026, 12, 2, 7, 0)))
        assertFalse(Rules.inQuietHours(false, 22, 7, LocalDateTime.of(2026, 12, 2, 23, 0)))
        assertTrue(Rules.inQuietHours(true, 12, 13, LocalDateTime.of(2026, 12, 2, 12, 30)))

        val h3 = java.time.Duration.ofHours(3)
        assertEquals(Rules.HomeState.LoginNeeded, Rules.homeState(false, true, null))
        assertEquals(Rules.HomeState.Disconnected, Rules.homeState(true, true, h3))
        assertEquals(Rules.HomeState.Expiring, Rules.homeState(true, false, java.time.Duration.ofMinutes(30)))
        assertEquals(Rules.HomeState.Ok, Rules.homeState(true, false, h3)); assertEquals(Rules.HomeState.Ok, Rules.homeState(true, false, null))

        val mail = MailRow("OO의원실<x@assembly.go.kr>", "자료 요구", "09:35", true)
        val n2 = Rules.importantNotice("의원실", mail, Rules.DETAIL_SUBJECT); assertEquals("[의원실] OO의원실", n2.title); assertEquals("자료 요구", n2.text)
        val n1 = Rules.importantNotice("의원실", mail, Rules.DETAIL_SENDER); assertFalse((n1.title + n1.text).contains("자료 요구"))
        val n0 = Rules.importantNotice("국토부", mail, Rules.DETAIL_COUNT, 2); assertEquals("[국토부] 챙길 메일 2통", n0.title); assertFalse((n0.title + n0.text).contains("의원실"))
    }

    @Test fun folder_list_header() {
        fun page(text: String) = PageSnapshot("u", "t", text, false, false, null, "")
        assertEquals(true, MailAnalyzer.folderListShown(page("받은메일함 34\n보낸메일함\n국토부 2 / 15통 안 읽은 메일\n홍길동 제목"), "1 국토부"))
        assertEquals(true, MailAnalyzer.folderListShown(page("1 국토부 2/15통"), "국토부"))
        assertEquals(false, MailAnalyzer.folderListShown(page("받은메일함 33/1077통 안 읽은 메일"), "1 국토부"))
        assertEquals(null, MailAnalyzer.folderListShown(page("머리글 없는 화면\n메일 사용량 120.5MB / 1GB"), "국토부"))
        assertTrue(MailAnalyzer.inboxListShown(page("받은메일함 33/1077통")))
        assertEquals(1077, MailAnalyzer.inboxTotal(page("받은메일함 33/1,077통")))
        assertEquals(0, MailAnalyzer.inboxTotal(page("받은메일함 0/0통")))
        assertNull(MailAnalyzer.inboxTotal(page("1 국토부 0/12통")))
        // 날짜 칸이 "오늘 09:35" 꼴이어도 줄을 읽고, 다음 날 날짜가 붙어도 같은 메일로 본다
        val today = MailList.parseRow("", listOf("☆", "홍길동", "검토 요청", "오늘 09:35", "12KB"), true)!!
        assertEquals("홍길동", today.sender); assertEquals("검토 요청", today.subject); assertEquals("오늘 09:35", today.date)
        assertEquals(today.key, MailList.parseRow("", listOf("☆", "홍길동", "검토 요청", "2026/12/02 09:35", "12KB"), false)!!.key)
        // 크기 칸이 없는 목록(날짜 칸 기준으로 찾은 줄)
        val noSize = MailList.parseRow("", listOf("김정기", "회의 안내", "어제 15:07"), false)!!
        assertEquals("김정기", noSize.sender); assertEquals("회의 안내", noSize.subject)
    }

    @Test fun event_log_and_battery_note() {
        var log = ""
        log = EventLog.add(log, "12/06 09:02", "로그인됨")
        log = EventLog.add(log, "12/06 14:10 ", "  확인 실패 시작:\n 인터넷 없음 ")
        assertEquals("12/06 09:02 로그인됨\n12/06 14:10 확인 실패 시작: 인터넷 없음", log)
        repeat(200) { log = EventLog.add(log, "12/06 15:00", "줄 $it") }
        assertEquals(EventLog.MAX_LINES, log.split('\n').size)
        assertTrue(log.endsWith("줄 199") && !log.contains("로그인됨"))

        assertFalse(EventLog.stopped(8 * 60_000L, 5)); assertTrue(EventLog.stopped(8 * 60_000L + 1, 5))
        assertTrue(EventLog.stopped(5 * 60_000L, 1)); assertFalse(EventLog.stopped(100 * 60_000L, 500))
        assertEquals("14:05~15:40 95분 동안 확인이 제때 돌지 못함(휴대폰 절전 등) · 배터리 최적화 대상", EventLog.gapText("14:05", "15:40", 95 * 60_000L + 20_000L, false))
        // 이어진 멈춤은 마지막 줄을 바꿔 한 줄로 늘려 가고, 사이에 다른 기록이 끼면 새 줄로 남긴다
        var g = EventLog.put("a\nb", "gap1", null)
        g = EventLog.put(g, "gap2", "gap1"); assertEquals("a\nb\ngap2", g)
        g = EventLog.put(g, "c", null); g = EventLog.put(g, "gap3", "gap2"); assertEquals("a\nb\ngap2\nc\ngap3", g)
        assertTrue(EventLog.failText(Rules.FailKind.NoNetwork).contains("인터넷 없음"))

        assertEquals(null, EventLog.batteryNote(exempt = true, restricted = false))
        assertTrue(EventLog.batteryNote(exempt = false, restricted = false)!!.contains("배터리 최적화 대상"))
        assertTrue(EventLog.batteryNote(exempt = true, restricted = true)!!.contains("'제한'"))
    }

    @Test fun disconnect_banner_text() {
        assertEquals("웹메일에 다시 연결해 확인하는 중입니다…", Rules.disconnectText(Rules.FailKind.NoNetwork, "16:40", true, true))
        val net = Rules.disconnectText(Rules.FailKind.NoNetwork, "16:40", false, false)
        assertTrue(net, net.contains("인터넷에 연결되지 않아 16:40부터 새 메일을 확인하지 못했습니다") && !net.contains("배터리"))
        assertTrue(Rules.disconnectText(Rules.FailKind.NoNetwork, "16:40", false, true).contains("배터리 최적화 예외"))
        assertTrue(Rules.disconnectText(Rules.FailKind.Server, "", false, true).startsWith("웹메일 서버에 접속하지 못해 새 메일을"))
        assertTrue(Rules.disconnectText(Rules.FailKind.Page, "09:05", false, false).contains("[웹메일] 탭"))
        assertEquals("새 메일을 확인하지 못했습니다. 연결되면 자동으로 다시 확인합니다.", Rules.disconnectText(Rules.FailKind.Other, " ", false, false))
    }

    @Test fun sender_name_and_address() {
        assertEquals("Eunwoo Lim", MailList.nameOnly("Eunwoo Lim<eunwoo.lim@example.com|미국>"))
        assertEquals("eunwoo.lim@example.com", MailList.addressOnly("Eunwoo Lim<eunwoo.lim@example.com|미국>"))
        assertEquals("jkkim@kotsa.or.kr", MailList.addressOnly("김정기 <jkkim@kotsa.or.kr>"))
        assertEquals("s@example.or.kr", MailList.addressOnly("s@example.or.kr"))
        assertEquals("s", MailList.nameOnly("s@example.or.kr"))
        assertEquals("", MailList.addressOnly("국토교통부 자동차정책과"))
        assertEquals("박하나", MailList.nameOnly("\"박하나\" <h@example.or.kr>"))
    }

    @Test fun reader_page_rules() {
        // 그림을 받아도 되는 곳: 웹메일 서버의 https 주소뿐
        assertEquals("mail.example.or.kr", ReaderPage.hostOf("https://Mail.Example.or.kr/"))
        assertEquals("mail.example.or.kr", ReaderPage.hostOf("https://mail.example.or.kr:8443/main.crd"))
        assertEquals("", ReaderPage.hostOf("http://mail.example.or.kr/"))
        assertEquals("", ReaderPage.hostOf("file:///sdcard/x.html"))
        assertEquals("", ReaderPage.hostOf(""))
        val h = "mail.example.or.kr"
        assertTrue(ReaderPage.allowed("https://mail.example.or.kr/img/cid1.png?x=1", h))
        assertTrue(ReaderPage.allowed("HTTPS://MAIL.example.or.kr:443/a.png", h))
        assertFalse(ReaderPage.allowed("http://mail.example.or.kr/img/cid1.png", h))
        assertFalse(ReaderPage.allowed("https://mail.example.or.kr.evil.com/a.png", h))
        assertFalse(ReaderPage.allowed("https://evil.com/mail.example.or.kr/a.png", h))
        assertFalse(ReaderPage.allowed("https://mail.example.or.kr@evil.com/a.png", h))
        assertFalse(ReaderPage.allowed("https://user:pw@mail.example.or.kr/a.png", h))
        assertFalse(ReaderPage.allowed("https://mail.example.or.kr\\@evil.com/a.png", h))
        assertFalse(ReaderPage.allowed("https://tracker.example.com/pixel.gif", h))
        assertFalse(ReaderPage.allowed("data:image/png;base64,AAAA", h))
        assertFalse(ReaderPage.allowed("https://mail.example.or.kr/a.png", ""))
        // 본문 안의 링크
        assertEquals(ReaderPage.Link.External, ReaderPage.linkKind("https://www.example.com/doc?a=1", h))
        assertEquals(ReaderPage.Link.External, ReaderPage.linkKind("http://www.example.com/", h))
        assertEquals(ReaderPage.Link.Webmail, ReaderPage.linkKind("https://mail.example.or.kr/download.crd?id=3", h))
        assertEquals(ReaderPage.Link.Webmail, ReaderPage.linkKind("http://mail.example.or.kr/x", h))
        assertEquals(ReaderPage.Link.Other, ReaderPage.linkKind("mailto:someone@example.com", h))
        assertEquals(ReaderPage.Link.Other, ReaderPage.linkKind("intent://scan/#Intent;scheme=zxing;end", h))
        assertEquals(ReaderPage.Link.Other, ReaderPage.linkKind("javascript:alert(1)", h))
        // 감싼 문서: 스크립트·틀·양식 전송 없음, 그림은 웹메일 서버와 본문에 든 것만
        val doc = ReaderPage.wrap("<p>본문</p>", h, cut = false)
        assertTrue(doc.contains("default-src 'none'; img-src https://mail.example.or.kr data:; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'"))
        assertTrue(doc.contains("<div id=\"wn-mail\"><p>본문</p></div>"))
        assertTrue(doc.contains("color-scheme") && doc.contains("width=device-width"))
        assertFalse(doc.contains("<script") || doc.contains("앞부분만"))
        assertTrue(ReaderPage.wrap("x", h, cut = true).contains("앞부분만"))
        assertTrue(ReaderPage.wrap("x", "", cut = false).contains("img-src data:;"))
    }
}
