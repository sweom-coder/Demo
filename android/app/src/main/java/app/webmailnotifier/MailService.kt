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
import app.webmailnotifier.core.MailAnalyzer
import app.webmailnotifier.core.MailList
import app.webmailnotifier.core.MailRow
import app.webmailnotifier.core.PageSnapshot
import app.webmailnotifier.core.Rules
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * 백그라운드 확인 서비스(포그라운드 서비스). Windows 버전 MainForm 의 타이머·확인 흐름을 옮긴 것.
 * N분마다 메일함 목록 하위 프레임만 새로고침해 '받은메일함 N'을 읽고, 늘었으면 휴대폰 알림(보낸 사람·제목)을 띄운다.
 * 모든 처리는 휴대폰 안에서만 이뤄지며, 메일 정보를 외부 서버로 보내지 않는다.
 */
class MailService : Service() {

    companion object {
        @Volatile var instance: MailService? = null
            private set

        fun start(ctx: Context) {
            ctx.startForegroundService(Intent(ctx, MailService::class.java))
        }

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

    /** 화면(MainActivity) 상태 표시줄 갱신용 */
    var onStatusChanged: (() -> Unit)? = null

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
            prefs.loginAt = null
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
        if (Rules.sessionExpired(prefs.maxSessionHours, prefs.loginAt, now)) {
            scope.launch { expireSession() }
            return
        }
        val interval = prefs.intervalMin.coerceIn(1, 120) * 60_000L
        if (System.currentTimeMillis() - lastAttempt >= interval) scope.launch { runCheck(manual = false) }
        keepAlive()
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
            prefs.loginAt = LocalDateTime.now()
            prefs.sessionNotified = false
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

    /** 한 번 확인. manual 이면 결과를 돌려준다(화면의 [지금 확인]). */
    suspend fun runCheck(manual: Boolean): CheckResult? {
        if (checking || WebHolder.loggingOut) return null
        val now = LocalDateTime.now()
        if (!manual && (!prefs.enabled || !Rules.inActiveHours(prefs.activeStartHour, prefs.activeEndHour, now))) return null
        if (Rules.sessionExpired(prefs.maxSessionHours, prefs.loginAt, now)) {
            expireSession()
            return null
        }
        checking = true
        lastAttempt = System.currentTimeMillis()
        val wl = wakeLock()
        var r: CheckResult
        var page: PageSnapshot? = null
        var rows: List<MailRow> = emptyList()
        val renderWait = prefs.renderWaitSec.coerceIn(1, 30) * 1000L
        // 화면을 보고 있는 중에는(메일 작성 중일 수 있으므로) 수동 확인일 때만 새로고침
        val mayReload = manual || !WebHolder.activityResumed
        try {
            if (!WebHolder.exists()) throw IllegalStateException("웹메일 화면이 없습니다. 앱을 열어 로그인해 주세요.")
            if (!networkAvailable()) throw IllegalStateException("인터넷에 연결되어 있지 않습니다.")
            if (mayReload && prefs.refreshFramePath.isNotEmpty()) {
                val reloaded = WebHolder.eval(MailAnalyzer.buildReloadFrameJs(prefs.refreshFramePath, prefs.refreshFrameUrl))
                if (reloaded == "true") delay(renderWait)
            }
            if (WebHolder.topNavFailed) throw IllegalStateException("웹메일에 연결하지 못했습니다. 자동으로 다시 접속합니다.")
            page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            tryAutoSetup(page)
            r = MailAnalyzer.analyze(page, prefs.criteria())
            if (r.status == CheckStatus.Ok) rows = readRows(page, r, mayReload, renderWait)
        } catch (e: Exception) {
            r = CheckResult(CheckStatus.Error, -1, "확인 실패: " + (e.message ?: e.javaClass.simpleName))
        }

        try {
            record(r, page, rows, manual)
        } finally {
            checking = false
            if (wl.isHeld) wl.release()
            updateStatus()
        }
        return r
    }

    private fun record(r: CheckResult, page: PageSnapshot?, rows: List<MailRow>, manual: Boolean) {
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
                if (prefs.loginAt == null) prefs.loginAt = LocalDateTime.now()
                notifyNewMail(r, page!!, rows)
            }
            CheckStatus.LoginRequired -> if (!manual && !prefs.sessionNotified) {
                Notifications.alert(this, "로그인이 필요합니다", "웹메일 로그인이 끊겼습니다. 앱을 열어 다시 로그인해 주세요.")
                prefs.sessionNotified = true
                prefs.loginAt = null
            }
            else -> {}
        }
    }

    /**
     * 받은메일함 목록이 보일 때 메일 줄(보낸 사람·제목)을 읽는다. 받은메일함 수가 늘었으면,
     * 화면을 보고 있지 않을 때에 한해 목록 프레임을 받은메일함으로 돌려놓거나 새로고침해 새 줄을 읽는다(최상위는 건드리지 않음).
     */
    private suspend fun readRows(page: PageSnapshot, r: CheckResult, mayReload: Boolean, renderWait: Long): List<MailRow> {
        val increased = prefs.lastCount in 0 until r.count
        try {
            if (increased && mayReload) {
                val listFrame = MailAnalyzer.inboxListFrame(page)
                if (listFrame != null) {
                    if (WebHolder.eval(MailAnalyzer.buildReloadFrameJs(listFrame.path, listFrame.url)) == "true") delay(renderWait)
                } else if (WebHolder.eval(asset("open_inbox")) == "true") {
                    delay(renderWait)
                }
                val again = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                if (!MailAnalyzer.inboxListShown(again)) return emptyList()
            } else if (!MailAnalyzer.inboxListShown(page)) {
                return emptyList()
            }
            return MailList.parse(WebHolder.eval(asset("read_rows")))
        } catch (_: Exception) {
            return emptyList()
        }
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

    /** 받은메일함·감시 메일함의 안읽은 수가 늘었으면 한 번에 알린다. */
    private fun notifyNewMail(r: CheckResult, page: PageSnapshot, rows: List<MailRow>) {
        val parts = mutableListOf<String>()
        val folderHits = mutableListOf<String>()
        var inboxIncrease = 0
        val last = prefs.lastCount
        if (prefs.inboxAlerts && last >= 0 && r.count > last) {
            inboxIncrease = r.count - last
            parts.add("받은메일함 +$inboxIncrease")
        }
        prefs.lastCount = r.count

        val seen = prefs.seenMailKeys
        val newMails = MailList.findNew(rows, seen.toSet(), inboxIncrease)
        if (rows.isNotEmpty()) prefs.seenMailKeys = MailList.remember(seen, rows)

        val counts = prefs.folderCounts.toMutableMap()
        for (name in prefs.folders) {
            val n = MailAnalyzer.extractFolderCount(page, name, prefs.refreshFramePath) ?: continue
            val prev = counts[name] ?: -1
            if (prev in 0 until n) {
                parts.add("$name +${n - prev}")
                folderHits.add(name)
            }
            counts[name] = n
        }
        prefs.folderCounts = counts

        if (parts.isEmpty()) return
        Notifications.newMail(this, prefs, Rules.newMailNotice(folderHits, parts, r.count, newMails, prefs.detail))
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
            prefs.loginAt = null
            prevPwVisible = false
            WebHolder.loggingOut = false
            updateStatus()
        }
    }

    private suspend fun expireSession() {
        logout()
        Notifications.alert(this, "로그인 유지시간이 지나 로그아웃했습니다",
            "최대 로그인 유지시간(${prefs.maxSessionHours}시간)이 지나 웹메일에서 로그아웃했습니다. 계속 알림을 받으려면 앱을 열어 다시 로그인하세요.")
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
