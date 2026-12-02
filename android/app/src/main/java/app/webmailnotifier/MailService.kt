package app.webmailnotifier

import android.app.AlarmManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.webkit.CookieManager
import android.webkit.WebStorage
import app.webmailnotifier.core.CheckResult
import app.webmailnotifier.core.CheckStatus
import app.webmailnotifier.core.Home
import app.webmailnotifier.core.MailAnalyzer
import app.webmailnotifier.core.MailList
import app.webmailnotifier.core.MailRow
import app.webmailnotifier.core.MailStore
import app.webmailnotifier.core.PageSnapshot
import app.webmailnotifier.core.Rules
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.Duration
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * 백그라운드 확인 서비스(포그라운드 서비스). Windows 버전 MainForm 의 타이머·확인 흐름을 옮긴 것.
 * N분마다 메일함 목록 하위 프레임만 새로고침해 '받은메일함 N'을 읽고, 늘었으면 휴대폰 알림(보낸 사람·제목)을 띄운다.
 * 앱 홈 화면에 보여 줄 메일 목록(보낸 사람·제목)도 여기서 읽어 메모리에만 들고 있다가 로그아웃하면 지운다.
 * 모든 처리는 휴대폰 안에서만 이뤄지며, 메일 정보를 외부 서버로 보내지 않는다.
 */
class MailService : Service() {

    companion object {
        @Volatile var instance: MailService? = null
            private set

        /** 화면(MainActivity) 갱신용. 서비스가 아직 뜨기 전에도 걸어 둘 수 있게 여기에 둔다. */
        @Volatile var onStatusChanged: (() -> Unit)? = null

        fun start(ctx: Context) {
            ctx.startForegroundService(Intent(ctx, MailService::class.java))
        }

        /** 홈 화면용 메일 목록(메모리에만 보관, 로그아웃·로그인 끊김 때 지움). */
        val store = MailStore()

        /** 한 번 확인할 때 열어 보는 감시 메일함 수의 한도(확인이 길어지지 않게). */
        private const val MAX_FOLDER_VISITS = 3

        private const val TICK_MS = 30_000L
        private const val ACTION_ALARM = "app.webmailnotifier.ALARM"
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var prefs: Prefs

    private var checking = false
    private var lastAttempt = 0L
    private var lastKeepAlive = 0L
    private var lastRecover = 0L
    private var errorStreak = 0
    private var prevPwVisible = false

    val isChecking: Boolean get() = checking

    /** 목록을 읽으려다 실패한 횟수(메일함별, ""는 받은메일함). 두 번 실패하면 수가 늘 때까지 자동으로는 다시 누르지 않는다. */
    private val readFailures = HashMap<String, Int>()
    private fun failed(folder: String) { readFailures[folder] = (readFailures[folder] ?: 0) + 1 }
    private fun mayTry(folder: String, manual: Boolean) = manual || (readFailures[folder] ?: 0) < 2

    private val ticker = object : Runnable {
        override fun run() {
            tick()
            handler.postDelayed(this, TICK_MS)
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        instance = this
        prefs = Prefs(this)
        Notifications.createChannels(this)
        startInForeground()
        WebHolder.onPageFinished = { scope.launch { detectLogin() } }
        WebHolder.onWebViewLost = {
            markLoggedOut()
            Notifications.alert(this, "로그인이 필요합니다", "휴대폰 메모리 부족 등으로 웹메일 화면이 닫혔습니다. 앱을 열어 다시 로그인해 주세요.")
            updateStatus()
        }
        // 화면 없이 다시 시작된 경우(시스템이 앱을 재시작): 웹메일을 열어 두고 첫 확인에서 '로그인 필요'를 알린다
        if (!WebHolder.exists()) {
            WebHolder.get(this)
            WebHolder.ensureLaidOut()
            WebHolder.loadHome(this)
        }
        handler.postDelayed(ticker, TICK_MS)
        scheduleAlarm()
        updateStatus()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startInForeground()
        return START_STICKY
    }

    override fun onDestroy() {
        handler.removeCallbacks(ticker)
        cancelAlarm()
        scope.cancel()
        if (instance === this) instance = null
        super.onDestroy()
    }

    private fun startInForeground() {
        val n = Notifications.serviceNotification(this, statusText())
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(Notifications.ID_SERVICE, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(Notifications.ID_SERVICE, n)
        }
    }

    private fun asset(name: String): String = Js.get(this, name)

    /** 화면이 닫혀도 끝까지 실행돼야 하는 작업(로그아웃 등). */
    fun launch(block: suspend () -> Unit) = scope.launch { block() }

    // ───────────────────────── 주기 처리 ─────────────────────────

    /** 기기가 잠자기(Doze)에 들어가도 깨워서 확인하도록 알람을 건다. */
    private fun scheduleAlarm() {
        val am = getSystemService(AlarmManager::class.java)
        val at = SystemClock.elapsedRealtime() + prefs.intervalMin.coerceIn(1, 120) * 60_000L
        am.setAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, at, alarmIntent())
    }

    private fun cancelAlarm() = getSystemService(AlarmManager::class.java).cancel(alarmIntent())

    private fun alarmIntent(): PendingIntent = PendingIntent.getBroadcast(
        this, 0, Intent(this, AlarmReceiver::class.java).setAction(ACTION_ALARM),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun onAlarm() {
        // 확인이 시작될 때까지 잠들지 않도록 잠깐 깨워 둔다(확인 중에는 runCheck 가 따로 잡음)
        getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "webmailnotifier:alarm")
            .acquire(15_000L)
        scheduleAlarm()
        tick()
    }

    private fun tick() {
        tryRecover()
        if (checking || WebHolder.loggingOut) return
        val now = LocalDateTime.now()
        if (Rules.sessionExpired(sessionLimit(), prefs.loginAt, now)) {
            scope.launch { expireSession() }
            return
        }
        warnExpiry(now)
        val interval = prefs.intervalMin.coerceIn(1, 120) * 60_000L
        if (System.currentTimeMillis() - lastAttempt >= interval) scope.launch { runCheck(manual = false) }
        keepAlive()
    }

    // ───────────────────────── 로그인 유지시간·연장 ─────────────────────────

    private fun sessionLimit(): Int = Rules.sessionLimitHours(prefs.maxSessionHours, prefs.sessionExtraHours)

    /** 자동 로그아웃까지 남은 시간(로그인 전이면 null). */
    fun sessionRemaining(): Duration? =
        Rules.sessionRemaining(prefs.maxSessionHours, prefs.sessionExtraHours, prefs.loginAt, LocalDateTime.now())

    fun canExtend(): Boolean = prefs.loginAt != null && Rules.canExtend(prefs.maxSessionHours, prefs.sessionExtraHours)

    /** 자동 로그아웃 30분 전에 한 번 예고한다(연장하면 새 기한에 맞춰 다시 예고). */
    private fun warnExpiry(now: LocalDateTime) {
        val remaining = Rules.sessionRemaining(prefs.maxSessionHours, prefs.sessionExtraHours, prefs.loginAt, now) ?: return
        val limit = sessionLimit()
        if (remaining.isNegative || remaining.toMinutes() > Rules.EXPIRY_WARN_MINUTES || prefs.expiryWarnedFor == limit) return
        prefs.expiryWarnedFor = limit
        Notifications.expiryWarning(this, Rules.durationText(remaining), canExtend())
        updateStatus()
    }

    /** 로그인 유지시간을 4시간 늘린다(최대 16시간). 본인 확인(지문 등)은 화면에서 먼저 받는다. */
    fun extendSession(): Boolean {
        if (!canExtend()) return false
        prefs.sessionExtraHours = Rules.extendedExtra(prefs.maxSessionHours, prefs.sessionExtraHours)
        Notifications.clearExpiry(this)
        updateStatus()
        return true
    }

    private fun markLoggedIn() {
        readFailures.clear()
        prefs.loginAt = LocalDateTime.now()
        prefs.sessionExtraHours = 0
        prefs.expiryWarnedFor = 0
        prefs.sessionNotified = false
    }

    /** 로그인이 끊긴 상태로 표시하고, 들고 있던 메일 목록을 지운다. */
    private fun markLoggedOut() {
        prefs.loginAt = null
        prefs.sessionExtraHours = 0
        prefs.expiryWarnedFor = 0
        store.clear()
        Notifications.clearExpiry(this)
    }

    /** 3분마다 웹메일에 '사용 중' 신호(마우스 이동·Shift 키)를 보내 유휴 로그아웃을 막는다. 클릭·입력은 하지 않는다. */
    private fun keepAlive() {
        if (!prefs.keepAlive || prefs.loginAt == null || WebHolder.loggingOut) return
        val now = System.currentTimeMillis()
        if (now - lastKeepAlive < 3 * 60_000L) return
        lastKeepAlive = now
        scope.launch { WebHolder.eval(asset("keep_alive")) }
    }

    private fun networkAvailable(): Boolean =
        getSystemService(ConnectivityManager::class.java).activeNetwork != null

    /** 연결 오류 화면이면 네트워크가 살아난 뒤 웹메일 주소로 다시 접속(1분 간격). */
    private fun tryRecover() {
        if (!WebHolder.topNavFailed || WebHolder.loggingOut || !WebHolder.exists()) return
        val now = System.currentTimeMillis()
        if (now - lastRecover < 60_000L || !networkAvailable()) return
        lastRecover = now
        scope.launch {
            val page = runCatching { MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract"))) }.getOrNull()
            if (page != null && MailAnalyzer.looksLikeWebmail(page)) {
                WebHolder.topNavFailed = false
                return@launch
            }
            WebHolder.loadHome(this@MailService)
        }
    }

    /** 비밀번호 칸이 보이던 화면에서 사라지면 '직접 로그인 완료'로 본다. */
    private suspend fun detectLogin() {
        if (WebHolder.loggingOut || !WebHolder.exists()) return
        delay(800)
        val url = WebHolder.peek()?.url ?: return
        if (url.startsWith("about:")) return
        val pwVisible = WebHolder.eval(asset("pw_visible")) == "true"
        if (prevPwVisible && !pwVisible) {
            markLoggedIn()
            Notifications.clearAlert(this)
            // 로그인 직후 20초 뒤 첫 확인
            lastAttempt = System.currentTimeMillis() - prefs.intervalMin.coerceIn(1, 120) * 60_000L + 20_000L
            updateStatus()
        }
        prevPwVisible = pwVisible
    }

    // ───────────────────────── 새 메일 확인 ─────────────────────────

    private fun wakeLock(): PowerManager.WakeLock =
        getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "webmailnotifier:check").apply {
            setReferenceCounted(false)
            acquire(120_000L)
        }

    /** 홈 목록으로 돌아왔을 때 등, 다음 주기를 기다리지 않고 곧 한 번 확인한다(직전 확인이 15초 안이면 생략). */
    fun checkSoon() {
        if (checking || prefs.loginAt == null || System.currentTimeMillis() - lastAttempt < 15_000L) return
        scope.launch { runCheck(manual = false) }
    }

    private fun jsString(r: String?): String? = r?.takeIf { it != "null" }?.trim('"')

    private suspend fun call(name: String, vararg args: String): String? = WebHolder.eval(Js.call(this, name, *args))

    /** 메일 작성 편집기가 열려 있는지(열려 있으면 화면을 건드리지 않는다). 알 수 없으면 열려 있는 것으로 본다. */
    private suspend fun editing(): Boolean = call("editing") != "false"

    /** 한 번 확인. manual 이면 결과를 돌려준다(화면의 새로고침 버튼). */
    suspend fun runCheck(manual: Boolean): CheckResult? {
        if (checking || WebHolder.loggingOut) return null
        val now = LocalDateTime.now()
        if (!manual && (!prefs.enabled || !Rules.inActiveHours(prefs.activeStartHour, prefs.activeEndHour, now))) return null
        if (Rules.sessionExpired(sessionLimit(), prefs.loginAt, now)) {
            expireSession()
            return null
        }
        checking = true
        lastAttempt = System.currentTimeMillis()
        onStatusChanged?.invoke()
        val wl = wakeLock()
        var r: CheckResult
        var page: PageSnapshot? = null
        var rows: List<MailRow>? = null
        var folderRows: Map<String, List<MailRow>> = emptyMap()
        val renderWait = prefs.renderWaitSec.coerceIn(1, 30) * 1000L
        // 웹메일 화면을 보고 있는 중에는(메일을 읽거나 쓰는 중일 수 있으므로) 수동 확인일 때만 새로고침
        val mayReload = manual || !WebHolder.userOnWeb
        // 앱 목록 화면을 보고 있거나 수동 확인이면, 웹메일이 다른 화면(메일 본문 등)에 있어도 받은메일함으로 돌려놓고 읽는다
        val mayReturn = manual || (WebHolder.activityResumed && !WebHolder.userOnWeb)
        try {
            if (!WebHolder.exists()) throw IllegalStateException("웹메일 화면이 없습니다. 앱을 열어 로그인해 주세요.")
            if (!networkAvailable()) throw IllegalStateException("인터넷에 연결되어 있지 않습니다.")
            if (mayReload && prefs.refreshFramePath.isNotEmpty()) {
                val reloaded = WebHolder.eval(MailAnalyzer.buildReloadFrameJs(prefs.refreshFramePath, prefs.refreshFrameUrl))
                if (reloaded == "true") delay(renderWait)
            }
            if (WebHolder.topNavFailed) throw IllegalStateException("웹메일에 연결하지 못했습니다. 자동으로 다시 접속합니다.")
            page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            // 웹메일이 다른 화면(메일 본문·다른 메일함)에 있으면, 허용되는 경우에 한해 먼저 받은메일함으로 돌려놓고 읽는다
            if (prefs.loginAt != null && !page.pwVisible && !MailAnalyzer.inboxListShown(page) && MailAnalyzer.looksLikeWebmail(page) &&
                (mayReturn || (mayReload && !store.has(""))) && mayTry("", manual)
            ) {
                if (returnToInbox(renderWait)) readFailures.remove("") else failed("")
                page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            }
            tryAutoSetup(page)
            r = MailAnalyzer.analyze(page, prefs.criteria())
            if (r.status == CheckStatus.Ok) {
                rows = readInboxRows(page, r, mayReload, renderWait)
                folderRows = readFolderRows(page, mayReload, manual, renderWait)
            }
        } catch (e: Exception) {
            r = CheckResult(CheckStatus.Error, -1, "확인 실패: " + (e.message ?: e.javaClass.simpleName))
        }

        try {
            record(r, page, rows, folderRows, manual)
        } finally {
            checking = false
            if (wl.isHeld) wl.release()
            updateStatus()
        }
        return r
    }

    private fun record(r: CheckResult, page: PageSnapshot?, rows: List<MailRow>?, folderRows: Map<String, List<MailRow>>, manual: Boolean) {
        prefs.lastCheckAt = System.currentTimeMillis()
        prefs.lastStatus = r.message

        if (r.status == CheckStatus.Error) {
            errorStreak++
            if (errorStreak >= 3 && !prefs.disconnectNotified && !manual) {
                Notifications.alert(this, "웹메일 연결 끊김", "웹메일에 연결하지 못하고 있습니다. 그동안 새 메일 알림이 오지 않습니다.\n${r.message}")
                prefs.disconnectNotified = true
            }
        } else {
            errorStreak = 0
            if (prefs.disconnectNotified) {
                prefs.disconnectNotified = false
                Notifications.clearAlert(this)
            }
        }

        when (r.status) {
            CheckStatus.Ok -> {
                prefs.sessionNotified = false
                if (prefs.loginAt == null) markLoggedIn()
                notifyNewMail(r, page!!, rows, folderRows)
            }
            CheckStatus.LoginRequired -> {
                if (!manual && !prefs.sessionNotified) {
                    Notifications.alert(this, "로그인이 필요합니다", "웹메일 로그인이 끊겼습니다. 앱을 열어 다시 로그인해 주세요.")
                    prefs.sessionNotified = true
                }
                if (prefs.loginAt != null || !store.isEmpty()) markLoggedOut()
            }
            else -> {}
        }
    }

    /**
     * 받은메일함 목록이 보일 때 메일 줄(보낸 사람·제목)을 읽는다. 읽지 못했으면 null.
     * 받은메일함 수가 늘었거나 아직 목록을 읽은 적이 없으면, 웹메일 화면을 보고 있지 않을 때에 한해
     * 목록 프레임을 받은메일함으로 돌려놓거나 새로고침해 읽는다(최상위는 건드리지 않고, 메일 작성 중이면 건드리지 않음).
     */
    private suspend fun readInboxRows(page: PageSnapshot, r: CheckResult, mayReload: Boolean, renderWait: Long): List<MailRow>? {
        val increased = prefs.lastCount in 0 until r.count
        try {
            val shown = MailAnalyzer.inboxListShown(page)
            if (shown && increased && mayReload) {
                val listFrame = MailAnalyzer.inboxListFrame(page)
                if (listFrame != null) {
                    if (WebHolder.eval(MailAnalyzer.buildReloadFrameJs(listFrame.path, listFrame.url)) == "true") delay(renderWait)
                } else if (!editing() && WebHolder.eval(asset("open_inbox")) == "true") {
                    delay(renderWait)
                }
                val again = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                if (!MailAnalyzer.inboxListShown(again)) return null
            } else if (!shown) {
                // 새 메일이 왔는데 다른 화면이면(웹메일 화면을 보고 있지 않을 때만) 받은메일함으로 돌려놓고 읽는다
                if (!(increased && mayReload) || !returnToInbox(renderWait)) return null
            }
            return MailList.parse(call("read_rows"))
        } catch (_: Exception) {
            return null
        }
    }

    /** 목록 프레임을 받은메일함으로 돌려놓는다. 메일 작성 중이면 하지 않는다. 받은메일함 목록이 보이면 true. */
    private suspend fun returnToInbox(renderWait: Long): Boolean {
        if (editing()) return false
        if (WebHolder.eval(asset("open_inbox")) != "true") return false
        delay(renderWait)
        return MailAnalyzer.inboxListShown(MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract"))))
    }

    /**
     * 따로 알릴 메일함의 메일 줄을 읽는다. 그 메일함의 안읽은 수가 늘었거나 아직 읽은 적이 없을 때만,
     * 웹메일 화면을 보고 있지 않을 때에 한해 메일함 이름을 눌러 목록을 띄워 읽고 받은메일함으로 돌아온다.
     * 메일을 열지 않으므로 읽음 처리되지 않는다. 메일 작성 중이면 아무것도 누르지 않는다.
     */
    private suspend fun readFolderRows(page: PageSnapshot, mayReload: Boolean, manual: Boolean, renderWait: Long): Map<String, List<MailRow>> {
        val result = LinkedHashMap<String, List<MailRow>>()
        if (!mayReload) return result
        val counts = prefs.folderCounts
        val targets = prefs.folders.filter { name ->
            val n = MailAnalyzer.extractFolderCount(page, name, prefs.refreshFramePath) ?: return@filter false
            val prev = counts[name] ?: -1
            prev in 0 until n || (!store.has(name) && mayTry(name, manual))
        }.take(MAX_FOLDER_VISITS)
        if (targets.isEmpty()) return result
        var visited = false
        try {
            for (name in targets) {
                val res = jsString(call("open_folder", name))
                if (res == "editing") break
                if (res != "ok") { failed(name); continue }
                visited = true
                delay(renderWait)
                val p2 = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                val shown = if (MailAnalyzer.inboxListShown(p2)) false else MailAnalyzer.folderListShown(p2, name)
                val rows = if (shown == false) emptyList() else MailList.parse(call("read_rows"))
                // 눌러도 목록이 안 바뀌었거나, 다른 메일함 목록이거나, 머리글도 줄도 못 읽었으면 쓰지 않는다
                if (shown == false || (shown == null && rows.isEmpty())) { failed(name); continue }
                readFailures.remove(name)
                result[name] = rows
            }
        } catch (_: Exception) {
        } finally {
            if (visited) runCatching { if (!returnToInbox(renderWait)) returnToInbox(renderWait) }
        }
        return result
    }

    /** 알림 기준이 없으면 메일함 목록 프레임의 '받은메일함 N'을 찾아 자동으로 잡는다(공단 웹메일 구조 기준). */
    private fun tryAutoSetup(page: PageSnapshot) {
        if (prefs.countRegex.isNotBlank() && prefs.refreshFramePath.isNotEmpty()) return
        val c = MailAnalyzer.autoInboxCandidate(page) ?: return
        prefs.countRegex = c.pattern
        prefs.countIndex = c.index
        prefs.refreshFramePath = c.framePath
        prefs.refreshFrameUrl = c.frameUrl
    }

    private class Important(val label: String, val row: MailRow?, val id: String?, val count: Int)

    /**
     * 홈 화면 목록을 갱신하고, 받은메일함·감시 메일함의 안읽은 수가 늘었으면 알린다.
     * 감시 메일함에 온 메일과 챙길 낱말이 든 메일은 '챙길 메일'로 한 통씩 따로, 나머지는 한 번에 묶어 알린다.
     * 조용한 시간에는 묶음 알림을 소리 없이 띄운다(챙길 메일은 그대로 울림).
     */
    internal fun notifyNewMail(r: CheckResult, page: PageSnapshot, rows: List<MailRow>?, folderRows: Map<String, List<MailRow>>) {
        val now = System.currentTimeMillis()
        val keywords = Home.parseKeywords(prefs.keywords)
        val detail = prefs.detail
        val important = mutableListOf<Important>()
        store.retain(prefs.folders)

        // ── 받은메일함 ──
        val last = prefs.lastCount
        val inboxIncrease = if (last >= 0 && r.count > last) r.count - last else 0
        prefs.lastCount = r.count
        val seen = prefs.seenMailKeys
        val newMails = MailList.findNew(rows.orEmpty(), seen.toSet(), inboxIncrease)
        if (!rows.isNullOrEmpty()) prefs.seenMailKeys = MailList.remember(seen, rows)
        if (rows != null) store.update("", rows, now)

        val normal = mutableListOf<MailRow>()
        for (m in newMails) {
            val reason = Home.importantReason(m, "", keywords)
            if (reason != null) important.add(Important(reason.removePrefix("낱말: "), m, "|" + m.key, 1)) else normal.add(m)
        }
        val normalCount = inboxIncrease - (newMails.size - normal.size)

        // ── 따로 알릴 메일함 ──
        val counts = prefs.folderCounts.toMutableMap()
        for (name in prefs.folders) {
            val n = MailAnalyzer.extractFolderCount(page, name, prefs.refreshFramePath)
            val prev = counts[name] ?: -1
            val increase = if (n != null && prev in 0 until n) n - prev else 0
            if (n != null) counts[name] = n
            var fresh: List<MailRow> = emptyList()
            val read = folderRows[name]
            if (read != null) {
                val had = store.has(name)
                val oldKeys = store.items(name).map { it.row.key }.toSet()
                store.update(name, read, now)
                // 처음 읽은 목록은 기준으로만 삼는다(빈 메일함이었어도 '읽은 적 있음'으로 치도록 빈 열쇠 하나를 넣음)
                if (had) fresh = MailList.findNew(read, oldKeys + "\u0000", increase)
            }
            if (increase <= 0) continue
            val label = Home.folderLabel(name)
            if (fresh.isNotEmpty()) fresh.forEach { important.add(Important(label, it, "$name|${it.key}", 1)) }
            else important.add(Important(label, null, null, increase))
        }
        prefs.folderCounts = counts

        important.take(6).forEach {
            Notifications.importantMail(this, prefs, Rules.importantNotice(it.label, it.row, detail, it.count), it.id)
        }
        if (prefs.inboxAlerts && normalCount > 0) {
            val quiet = Rules.inQuietHours(prefs.quietEnabled, prefs.quietStartHour, prefs.quietEndHour, LocalDateTime.now())
            Notifications.newMail(this, prefs, Rules.newMailNotice(emptyList(), listOf("받은메일함 +$normalCount"), r.count, normal, detail), quiet)
        }
    }

    // ───────────────────────── 메일 열기(홈 화면에서 누른 메일) ─────────────────────────

    /**
     * 사용자가 앱 목록에서 누른 메일을 웹메일 화면에서 연다(그 메일함 목록을 띄우고 그 줄의 제목을 누름).
     * 결과: "ok" 열림, "editing" 메일 작성 중이라 건드리지 않음, "notfound" 목록에서 찾지 못함, "busy" 다른 작업 중, "nologin" 로그인 필요.
     */
    suspend fun openMail(id: String): String {
        val item = store.find(id) ?: return "notfound"
        if (prefs.loginAt == null || !WebHolder.exists()) return "nologin"
        var waited = 0
        while (checking && waited++ < 150) delay(200)
        if (checking || WebHolder.loggingOut) return "busy"
        checking = true
        try {
            if (editing()) return "editing"
            val renderWait = prefs.renderWaitSec.coerceIn(1, 30) * 1000L
            val page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            if (item.folder.isEmpty()) {
                if (!MailAnalyzer.inboxListShown(page) && WebHolder.eval(asset("open_inbox")) == "true") delay(renderWait)
            } else if (MailAnalyzer.inboxListShown(page) || MailAnalyzer.folderListShown(page, item.folder) != true) {
                val res = jsString(call("open_folder", item.folder))
                if (res == "editing") return "editing"
                if (res == "ok") delay(renderWait)
            }
            return jsString(call("open_mail", item.row.sender, item.row.subject, item.row.date)) ?: "notfound"
        } catch (_: Exception) {
            return "notfound"
        } finally {
            checking = false
        }
    }

    // ───────────────────────── 로그아웃 ─────────────────────────

    /**
     * 웹메일을 정상 로그아웃한다. ① 웹메일의 [로그아웃] 버튼을 눌러 서버 세션을 끊고
     * ② 화면을 비운 뒤 ③ 쿠키·저장소를 지운다. 그 사이 뜨는 확인창은 자동 수락한다.
     */
    suspend fun logout() {
        if (WebHolder.loggingOut) return
        WebHolder.loggingOut = true
        try {
            if (WebHolder.exists()) {
                if (WebHolder.eval(asset("click_logout")) == "true") delay(2500)
                WebHolder.peek()?.loadUrl("about:blank")
                delay(500)
            }
            CookieManager.getInstance().removeAllCookies(null)
            CookieManager.getInstance().flush()
            WebStorage.getInstance().deleteAllData()
        } finally {
            markLoggedOut()
            prefs.seenMailKeys = emptyList()
            prevPwVisible = false
            WebHolder.loggingOut = false
            updateStatus()
        }
    }

    private suspend fun expireSession() {
        val limit = sessionLimit()
        logout()
        Notifications.alert(this, "로그인 유지시간이 지나 로그아웃했습니다",
            "로그인 유지시간(${limit}시간)이 지나 웹메일에서 로그아웃했습니다. 계속 알림을 받으려면 앱을 열어 다시 로그인하세요.")
        prefs.sessionNotified = true
        WebHolder.loadHome(this)
    }

    /** 로그아웃하고 앱 종료(서비스 중지, 웹메일 화면 폐기). */
    suspend fun logoutAndStop() {
        logout()
        WebHolder.destroy()
        Notifications.clearAlert(this)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    // ───────────────────────── 상태 표시 ─────────────────────────

    /** 앱 홈 화면 위쪽에 보여 줄 상태(정상·곧 로그아웃·로그인 필요·연결 끊김). */
    fun homeState(): Rules.HomeState =
        Rules.homeState(prefs.loginAt != null, errorStreak >= 2 || WebHolder.topNavFailed, sessionRemaining())

    fun statusText(): String {
        if (!::prefs.isInitialized) return "준비 중"
        val parts = mutableListOf<String>()
        parts.add(
            when {
                prefs.loginAt == null -> "로그인 필요"
                prefs.lastCount >= 0 -> "받은메일함 안읽음 ${prefs.lastCount}통"
                else -> "확인 대기"
            },
        )
        if (prefs.lastCheckAt > 0) {
            val t = java.time.Instant.ofEpochMilli(prefs.lastCheckAt).atZone(java.time.ZoneId.systemDefault())
            parts.add(t.format(DateTimeFormatter.ofPattern("HH:mm")) + " 확인")
        }
        if (!prefs.enabled) parts.add("알림 꺼짐")
        val fc = prefs.folderCounts
        prefs.folders.forEach { f -> fc[f]?.takeIf { it >= 0 }?.let { parts.add("$f $it") } }
        return parts.joinToString(" · ")
    }

    private fun updateStatus() {
        Notifications.updateService(this, statusText())
        onStatusChanged?.invoke()
    }
}

/** 잠자기 중에도 주기 확인을 깨우는 알람 수신기. */
class AlarmReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        MailService.instance?.onAlarm()
    }
}
