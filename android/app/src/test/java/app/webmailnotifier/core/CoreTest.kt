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
        val rjs = MailAnalyzer.buildReloadFrameJs("1", "/left.do")
        assertTrue(rjs.contains("if(!p)return false") && rjs.contains("w===window") && rjs.endsWith("(\"1\",\"/left.do\")"))
        assertTrue(MailAnalyzer.buildReloadFrameJs("", "").endsWith("(\"\",\"\")"))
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
}
