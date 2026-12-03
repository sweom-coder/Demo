package app.webmailnotifier

import android.Manifest
import android.app.Application
import android.app.Notification
import android.app.NotificationManager
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.webkit.WebView
import android.widget.Button
import android.widget.ListView
import android.widget.Switch
import android.widget.TextView
import app.webmailnotifier.core.CheckResult
import app.webmailnotifier.core.CheckStatus
import app.webmailnotifier.core.MailRow
import app.webmailnotifier.core.PageSnapshot
import app.webmailnotifier.core.Rules
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import java.time.LocalDateTime

/**
 * 화면·서비스·알림 코드를 휴대폰 없이 실행해 보는 시험(Robolectric).
 * 실제 웹메일 접속이나 화면 모양까지 확인하지는 못하고, 화면을 만들고 목록을 그리고 알림을 만드는 코드가
 * 오류 없이 돌아가는지와 기본 동작(탭 전환·목록 내용·알림 분류)을 본다.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class ScreenSmokeTest {
    private val app: Application get() = RuntimeEnvironment.getApplication()

    private val keywordMail = MailRow("OO의원실<x@assembly.go.kr>", "자료 요구(자동차 사이버보안)", "09:35", true)
    private val normalMail = MailRow("홍길동<hong@kotsa.or.kr>", "점심 약속", "09:40", true)
    private val oldMail = MailRow("김정기<jkkim@kotsa.or.kr>", "4차 정기회의 안내", "2026/12/01 15:07", false)
    private val folderMail = MailRow("국토교통부 자동차정책과<a@molit.go.kr>", "시행규칙 개정 관련", "2026/12/01 17:46", true)

    @Before fun setUp() {
        shadowOf(app).grantPermissions(Manifest.permission.POST_NOTIFICATIONS)
        MailService.store.clear()
        MailService.readProblem.clear()
        MailService.readLog.clear()
    }

    @After fun tearDown() {
        MailService.store.clear()
        MailService.readProblem.clear()
        MailService.readLog.clear()
        LoginBridge.reset()
        LoginBridge.accepting = false
        MailService.onStatusChanged = null
        WebHolder.destroy()
        WebHolder.activityResumed = false
        WebHolder.webTabVisible = false
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    private fun texts(v: View, out: MutableList<String> = mutableListOf()): List<String> {
        if (v.visibility != View.VISIBLE) return out
        if (v is TextView) out.add(v.text.toString())
        if (v is ViewGroup) for (i in 0 until v.childCount) texts(v.getChildAt(i), out)
        return out
    }

    private fun <T : View> find(v: View, type: Class<T>): T? {
        if (type.isInstance(v)) return type.cast(v)
        if (v is ViewGroup) for (i in 0 until v.childCount) find(v.getChildAt(i), type)?.let { return it }
        return null
    }

    private inline fun <reified T : View> find(v: View): T? = find(v, T::class.java)

    private fun findText(v: View, text: String): TextView? {
        if (v is TextView && v.text.toString() == text) return v
        if (v is ViewGroup) for (i in 0 until v.childCount) findText(v.getChildAt(i), text)?.let { return it }
        return null
    }

    @Test fun home_screen_draws_list_chips_banner_and_tabs() {
        val prefs = Prefs(app)
        prefs.loginAt = LocalDateTime.now().minusHours(1)
        prefs.lastCount = 2
        prefs.lastCheckAt = System.currentTimeMillis()
        prefs.folders = listOf("1 국토부")
        prefs.folderCounts = mapOf("1 국토부" to 1)
        MailService.store.update("", listOf(normalMail, keywordMail, oldMail), 0)
        MailService.store.update("1 국토부", listOf(folderMail), 0)

        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val a = controller.get()
        idle()
        val root = a.window.decorView

        // 로그인돼 있으면 홈 목록부터
        assertFalse(WebHolder.webTabVisible)
        val list = find<ListView>(root)!!
        val rows = (0 until list.adapter.count).map { texts(list.adapter.getView(it, null, list)).joinToString(" / ") }
        assertTrue(rows.toString(), rows[0] == "챙길 메일 2")
        assertTrue(rows.toString(), rows.any { it.contains("OO의원실") && it.contains("자료 요구") && it.contains("낱말: 의원실") })
        assertTrue(rows.toString(), rows.any { it.contains("국토교통부 자동차정책과") && it.endsWith("국토부") })
        assertTrue(rows.toString(), rows.any { it.startsWith("홍길동") && it.contains("점심 약속") })
        val screen = texts(root)
        assertTrue(screen.toString(), screen.any { it.startsWith("정상 확인 중") && it.contains("자동 로그아웃까지") })
        assertTrue(screen.toString(), screen.containsAll(listOf("전체", "받은메일함 2", "국토부 1", "홈", "웹메일", "설정")))

        // 메일함 칩·안읽은 메일만
        findText(root, "국토부 1")!!.performClick(); idle()
        assertEquals(2, list.adapter.count)                      // 머리글 + 1통
        findText(root, "전체")!!.performClick(); idle()
        find<Switch>(root)!!.performClick(); idle()
        assertTrue(prefs.unreadOnly)
        assertFalse(texts(list).any { it.contains("4차 정기회의") })

        // 탭 전환: 웹메일 탭에서는 자동 새로고침을 하지 않도록 표시가 바뀐다
        findText(root, "웹메일")!!.performClick(); idle()
        assertTrue(WebHolder.webTabVisible); assertTrue(WebHolder.userOnWeb)
        assertNotNull(findText(root, "입력 칸 맞춤"))
        findText(root, "원래 화면")!!.performClick()
        findText(root, "가＋")!!.performClick()
        assertEquals(110, prefs.textZoom)
        a.onBackPressed(); idle()                                // 뒤로 가기는 홈 목록으로
        assertFalse(WebHolder.webTabVisible)

        // 목록의 메일을 눌러도(서비스가 없는 상태) 오류 없이 지나간다
        list.performItemClick(list, 1, 1L); idle()
        MailService.onStatusChanged?.invoke(); idle()
        controller.pause().stop().destroy()
    }

    @Test fun read_pane_shows_mail_in_app_and_drops_it_on_close() {
        val prefs = Prefs(app)
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val a = controller.get()
        idle()
        var closed = 0
        val asked = mutableListOf<String>()
        val pane = ReadPane(a, prefs, onClose = { closed++ }, onAction = { asked.add(it) })
        assertFalse(pane.shown)

        // 목록에서 누른 줄의 정보로 먼저 띄운다
        pane.showLoading("받은메일함", "자료 요구", "OO의원실<x@assembly.go.kr|한국>", "09:35")
        assertTrue(pane.shown)
        var t = texts(pane.view)
        assertTrue(t.toString(), t.containsAll(listOf("‹ 목록", "받은메일함", "자료 요구", "O", "OO의원실", "x@assembly.go.kr", "09:35", "본문을 불러오는 중…", "답장", "전달", "웹메일에서 보기")))
        assertNull(find<WebView>(pane.view))

        // 읽어 온 본문: 스크립트를 실행하지 않는 화면에, 그림은 웹메일 서버 것만 받는 규칙을 붙여 넣는다
        pane.showBody(MailContent("OO 의원실 <y@assembly.go.kr>", "엄 <s@example.or.kr>", "", "<p>본문</p>", "https://mail.example.or.kr/", false))
        t = texts(pane.view)
        assertTrue(t.toString(), t.containsAll(listOf("OO 의원실", "y@assembly.go.kr", "받는 사람  엄 <s@example.or.kr>")))
        assertFalse(t.toString(), t.any { it.startsWith("참조") } || t.contains("본문을 불러오는 중…"))
        val web = find<WebView>(pane.view)!!
        assertFalse(web.settings.javaScriptEnabled)
        val loaded = shadowOf(web).lastLoadDataWithBaseURL
        assertEquals("https://mail.example.or.kr/", loaded.baseUrl)
        assertTrue(loaded.data, loaded.data.contains("<div id=\"wn-mail\"><p>본문</p></div>") && loaded.data.contains("img-src https://mail.example.or.kr data:"))

        // 글자 크기·버튼
        findText(pane.view, "가＋")!!.performClick()
        assertEquals(110, prefs.readTextZoom)
        findText(pane.view, "전달")!!.performClick()
        findText(pane.view, "웹메일에서 보기")!!.performClick()
        findText(pane.view, "‹ 목록")!!.performClick()
        assertEquals(listOf(ReadPane.FORWARD, ReadPane.ON_WEB), asked); assertEquals(1, closed)

        // 닫으면 본문 화면을 없애고 글자도 지운다
        pane.hide()
        assertFalse(pane.shown)
        assertNull(find<WebView>(pane.view))
        pane.view.visibility = View.VISIBLE
        assertFalse(texts(pane.view).toString(), texts(pane.view).any { it.contains("의원실") || it.contains("자료 요구") || it.contains("example") })
        controller.pause().stop().destroy()
    }

    @Test fun logged_out_starts_on_web_tab_and_home_asks_for_login() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val a = controller.get()
        idle()
        assertTrue(WebHolder.webTabVisible)
        findText(a.window.decorView, "홈")!!.performClick(); idle()
        val screen = texts(a.window.decorView)
        assertTrue(screen.toString(), screen.any { it.startsWith("로그인이 필요합니다") })
        assertTrue(screen.toString(), screen.any { it.startsWith("로그인하면 여기에 메일 목록이 보입니다") })
        findText(a.window.decorView, "로그인하기")!!.performClick(); idle()
        assertTrue(WebHolder.webTabVisible)
        controller.pause().stop().destroy()
    }

    @Test fun settings_screen_keeps_defaults_on_save() {
        val controller = Robolectric.buildActivity(SettingsActivity::class.java).setup()
        val a = controller.get()
        idle()
        val save = findText(a.window.decorView, "저장") as Button
        save.performClick(); idle()
        assertTrue(a.isFinishing)
        val prefs = Prefs(app)
        assertEquals("국회, 의원실, 긴급, 의견조회", prefs.keywords)
        assertTrue(prefs.showOnLockScreen); assertTrue(prefs.quietEnabled)
        assertEquals(22, prefs.quietStartHour); assertEquals(7, prefs.quietEndHour)
        assertEquals(10, prefs.maxSessionHours); assertFalse(prefs.localOnly); assertFalse(prefs.secureScreen)
        assertEquals(listOf("국토부"), prefs.folders)
        assertTrue(prefs.saveLogin)                              // 로그인 정보 저장은 기본 켬
        assertTrue(prefs.readInApp)                              // 누른 메일은 앱 화면에서 읽기가 기본
    }

    @Test fun settings_screen_shows_saved_login_state_and_can_clear_it() {
        val controller = Robolectric.buildActivity(SettingsActivity::class.java).setup()
        val root = controller.get().window.decorView
        idle()
        assertNotNull(findText(root, "지금 저장된 로그인 정보: 없음"))
        (findText(root, "저장된 로그인 정보 지우기") as Button).performClick(); idle()
        assertFalse(LoginStore.has(app))
        assertNotNull(findText(root, "지금 저장된 로그인 정보: 없음"))
    }

    @Test fun empty_home_tells_why_the_list_could_not_be_read() {
        Prefs(app).loginAt = LocalDateTime.now().minusHours(1)
        MailService.readProblem[""] = "웹메일 화면에서 메일 목록 줄을 찾지 못했습니다"
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        idle()
        val screen = texts(controller.get().window.decorView)
        assertTrue(screen.toString(), screen.any {
            it.startsWith("아직 읽어 온 목록이 없습니다") && it.contains("까닭: 웹메일 화면에서 메일 목록 줄을 찾지 못했습니다") && it.contains("읽기 진단")
        })
        controller.pause().stop().destroy()
    }

    @Test fun diagnosis_report_lists_state_and_last_check_log() {
        WebHolder.destroy()
        MailService.readLog.add("직접 확인 07:44:10")
        MailService.readProblem["국토부"] = "메일함 이름을 눌렀지만 목록이 바뀌지 않았습니다"
        val text = kotlinx.coroutines.runBlocking { Diagnose.report(app) }
        assertTrue(text, text.contains("읽기 진단") && text.contains("직접 확인 07:44:10"))
        assertTrue(text, text.contains("읽지 못한 까닭(국토부): 메일함 이름을 눌렀지만 목록이 바뀌지 않았습니다"))
        assertTrue(text, text.contains("웹메일 화면이 없습니다"))
    }

    private fun title(n: Notification) = n.extras.getCharSequence(Notification.EXTRA_TITLE).toString()
    private fun text(n: Notification) = n.extras.getCharSequence(Notification.EXTRA_TEXT).toString()

    @Test fun service_sorts_new_mail_into_important_and_ordinary_alerts() {
        val prefs = Prefs(app)
        prefs.loginAt = LocalDateTime.now().minusMinutes(9 * 60 + 45)
        prefs.lastCount = 3
        prefs.folders = listOf("1 국토부")
        prefs.folderCounts = mapOf("1 국토부" to 0)
        prefs.seenMailKeys = listOf(oldMail.key)
        prefs.quietEnabled = false
        MailService.store.update("", listOf(oldMail), 0)
        MailService.store.update("1 국토부", emptyList(), 0)

        val controller = Robolectric.buildService(MailService::class.java).create()
        val svc = controller.get()
        val nm = shadowOf(app.getSystemService(NotificationManager::class.java))

        val page = PageSnapshot("u", "t", "", false, false, null, "받은메일함 5\n보낸메일함\n1 국토부 1")
        svc.notifyNewMail(CheckResult(CheckStatus.Ok, 5, "안읽은 메일 5통"), page, listOf(keywordMail, normalMail, oldMail), mapOf("1 국토부" to listOf(folderMail)))

        val posted = nm.allNotifications
        val important = posted.filter { it.channelId == Notifications.CH_IMPORTANT }
        assertEquals(posted.map { title(it) }.toString(), 2, important.size)
        assertTrue(important.any { title(it) == "[의원실] OO의원실" && text(it) == "자료 요구(자동차 사이버보안)" })
        assertTrue(important.any { title(it) == "[국토부] 국토교통부 자동차정책과" && text(it) == "시행규칙 개정 관련" })
        val ordinary = posted.filter { it.channelId == Notifications.CH_MAIL }
        assertEquals(1, ordinary.size)
        assertEquals("홍길동", title(ordinary[0])); assertEquals("점심 약속", text(ordinary[0]))
        // 잠금화면에 보낸 사람·제목을 바로 표시(기본값)
        assertTrue((important + ordinary).all { it.visibility == Notification.VISIBILITY_PUBLIC })
        // 홈 목록에도 반영
        assertEquals(3, MailService.store.items("").size); assertEquals(1, MailService.store.items("1 국토부").size)
        assertEquals(5, prefs.lastCount); assertEquals(1, prefs.folderCounts["1 국토부"])

        // 조용한 시간에는 일반 메일을 소리 없는 채널로, 잠금화면 표시를 끄면 내용 숨김
        prefs.quietEnabled = true
        prefs.quietStartHour = LocalDateTime.now().hour
        prefs.quietEndHour = (LocalDateTime.now().hour + 2) % 24
        prefs.showOnLockScreen = false
        val later = MailRow("이순신", "회의 자료", "10:05", true)
        svc.notifyNewMail(CheckResult(CheckStatus.Ok, 6, "안읽은 메일 6통"), page, listOf(later, keywordMail, normalMail, oldMail), emptyMap())
        val quiet = nm.allNotifications.filter { it.channelId == Notifications.CH_QUIET }
        assertEquals(1, quiet.size); assertEquals("이순신", title(quiet[0]))
        assertEquals(Notification.VISIBILITY_PRIVATE, quiet[0].visibility); assertNotNull(quiet[0].publicVersion)

        // 로그아웃 예고와 연장: 10시간 중 9시간 45분 지남 → 곧 로그아웃, 연장하면 정상으로
        assertEquals(Rules.HomeState.Expiring, svc.homeState())
        assertTrue(svc.canExtend())
        Notifications.expiryWarning(app, "15분", true)
        val warn = nm.allNotifications.first { title(it) == "곧 자동 로그아웃됩니다" }
        assertEquals(1, warn.actions.size); assertEquals("4시간 연장", warn.actions[0].title.toString())
        assertTrue(svc.extendSession())
        assertEquals(Rules.HomeState.Ok, svc.homeState())
        assertTrue(svc.sessionRemaining()!!.toMinutes() in 250..256)
        assertFalse(nm.allNotifications.any { title(it) == "곧 자동 로그아웃됩니다" })
        assertTrue(svc.extendSession()); assertFalse(svc.canExtend())       // 14 → 16시간에서 끝
        assertTrue(svc.statusText().contains("받은메일함 안읽음 6통"))
        Notifications.alert(app, "로그인이 필요합니다", "앱을 열어 다시 로그인해 주세요.")
        Notifications.importantMail(app, prefs, Rules.importantNotice("국토부", null, Rules.DETAIL_SUBJECT, 2), null)
        controller.destroy()
    }
}
