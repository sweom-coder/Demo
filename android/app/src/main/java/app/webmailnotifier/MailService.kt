package app.webmailnotifier

import android.app.AlarmManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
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
import app.webmailnotifier.core.EventLog
import app.webmailnotifier.core.Home
import app.webmailnotifier.core.MailItem
import app.webmailnotifier.core.MailAnalyzer
import app.webmailnotifier.core.MailList
import app.webmailnotifier.core.MailRow
import app.webmailnotifier.core.MailStore
import app.webmailnotifier.core.PageSnapshot
import app.webmailnotifier.core.Rules
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.json.JSONObject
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

        /** 마지막 확인에서 목록을 읽은 과정(읽기 진단 화면용). 메일 내용은 담지 않는다. */
        val readLog = java.util.concurrent.CopyOnWriteArrayList<String>()

        /** 홈 목록이 비어 있을 때 보여 줄 까닭(메일함별, ""는 받은메일함). 읽어 오면 지운다. */
        val readProblem = java.util.concurrent.ConcurrentHashMap<String, String>()

        /** 한 번 확인할 때 열어 보는 감시 메일함 수의 한도(확인이 길어지지 않게). */
        private const val MAX_FOLDER_VISITS = 3

        /** 누른 메일이 열리고 본문이 다 뜰 때까지 기다리는 한도. */
        private const val READ_WAIT_MS = 12_000L

        /** 마지막으로 앱 읽기 화면에 메일을 가져온 결과(읽기 진단용). 결과와 길이만 담고 메일 내용은 담지 않는다. */
        @Volatile var lastRead = ""

        private const val TICK_MS = 30_000L
        private const val ACTION_ALARM = "app.webmailnotifier.ALARM"
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var prefs: Prefs

    private var checking = false

    /** 지금 웹메일 화면을 읽거나 누르는 중인지(그동안에는 화면 배치를 바꾸지 않는다). */
    fun busy(): Boolean = checking
    private var lastAttempt = 0L
    private var lastKeepAlive = 0L
    private var lastRecover = 0L
    private var errorStreak = 0
    /** 연달아 실패하기 시작한 시각과 마지막 실패의 까닭(홈 화면 배너에 보여 준다). */
    private var errorSince = 0L
    private var errorKind = Rules.FailKind.Other
    /** 마지막으로 정상 확인한 시각과, 마지막으로 주기 처리가 돈 시각(둘 사이가 크게 벌어지면 앱이 멈춰 있었던 것). */
    private var lastOkAt = 0L
    private var lastTickAt = 0L
    /** 이어진 멈춤(밤새 절전 등)을 기록 한 줄로 늘려 가기 위한 것: 그 멈춤이 시작된 시각, 마지막으로 멈춤을 본 시각, 남긴 줄. */
    private var gapFrom = 0L
    private var gapSeenAt = 0L
    private var gapLine: String? = null
    private val hm = DateTimeFormatter.ofPattern("HH:mm")
    private fun hm(ms: Long): String = java.time.Instant.ofEpochMilli(ms).atZone(java.time.ZoneId.systemDefault()).format(hm)
    private fun logEvent(text: String) = Background.log(this, text)
    private var netCallback: ConnectivityManager.NetworkCallback? = null

    /** 까닭을 붙인 확인 실패. */
    private class CheckFail(val kind: Rules.FailKind, message: String) : IllegalStateException(message)
    private var prevPwVisible = false

    val isChecking: Boolean get() = checking

    /** 목록을 읽으려다 실패한 횟수(메일함별, ""는 받은메일함). 두 번 실패하면 수가 늘 때까지 자동으로는 다시 누르지 않는다. */
    private val readFailures = HashMap<String, Int>()
    private fun failed(folder: String, why: String) {
        readFailures[folder] = (readFailures[folder] ?: 0) + 1
        readProblem[folder] = why
        note((if (folder.isEmpty()) "받은메일함" else folder) + " 읽기 실패: " + why)
    }
    private fun succeeded(folder: String) { readFailures.remove(folder); readProblem.remove(folder) }
    private fun mayTry(folder: String, manual: Boolean) = manual || (readFailures[folder] ?: 0) < 2
    private fun note(line: String) { if (readLog.size < 80) readLog.add(line) }

    /**
     * 앱이 '받은메일함'을 눌러 목록을 받은메일함으로 돌려놓은 시각. 그 뒤로 사용자가 웹메일 화면을 만지지 않았으면
     * 목록 머리글("받은메일함 33/1077통")을 읽지 못해도 지금 목록을 받은메일함으로 본다.
     */
    private var inboxSetAt = 0L
    private fun inboxTrusted() = inboxSetAt > 0 && !WebHolder.userOnWeb && WebHolder.lastWebUseAt < inboxSetAt
    /** 이번 확인에서 앱이 방금 받은메일함을 눌러 돌려놓았는지(사용자가 웹메일 탭에서 직접 새로고침을 누른 경우에도 읽을 수 있게). */
    private var inboxClickedNow = false

    private var loginAssist: kotlinx.coroutines.Job? = null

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
            logEvent("웹메일 화면이 닫힘(메모리 부족 등으로 시스템이 종료) · 로그인이 끊김")
            markLoggedOut()
            Notifications.alert(this, "로그인이 필요합니다", "휴대폰 메모리 부족 등으로 웹메일 화면이 닫혔습니다. 앱을 열어 다시 로그인해 주세요.")
            updateStatus()
        }
        logEvent("확인 서비스 시작" + (if (WebHolder.exists()) "" else "(앱 화면 없이: 시스템이 앱을 다시 띄움)") +
            " · 배터리 최적화 " + (if (Background.exempt(this)) "예외" else "대상") + (if (Background.restricted(this)) " · 백그라운드 사용 제한됨" else ""))
        // 화면 없이 다시 시작된 경우(시스템이 앱을 재시작): 웹메일을 열어 두고 첫 확인에서 '로그인 필요'를 알린다
        if (!WebHolder.exists()) {
            WebHolder.get(this)
            WebHolder.ensureLaidOut()
            WebHolder.loadHome(this)
        }
        handler.postDelayed(ticker, TICK_MS)
        scheduleAlarm()
        watchNetwork()
        updateStatus()
    }

    /** 인터넷이 다시 연결되면, 실패해 있던 확인을 다음 주기까지 기다리지 않고 곧 다시 한다. */
    private fun watchNetwork() {
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                handler.postDelayed({ recheckIfFailing() }, 3_000L)
            }

            // 절전(Doze)으로 막혀 있던 이 앱의 인터넷이 풀렸을 때
            override fun onBlockedStatusChanged(network: Network, blocked: Boolean) {
                if (!blocked) handler.postDelayed({ recheckIfFailing() }, 3_000L)
            }
        }
        if (runCatching { getSystemService(ConnectivityManager::class.java).registerDefaultNetworkCallback(cb) }.isSuccess) netCallback = cb
    }

    /** 확인이 실패해 있는 상태면(연결 끊김 배너) 곧 다시 확인한다. 앱 화면을 다시 열었을 때와 인터넷이 돌아왔을 때 부른다. */
    fun recheckIfFailing() {
        if (errorStreak == 0 && !WebHolder.topNavFailed) return
        tryRecover()
        checkSoon()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startInForeground()
        return START_STICKY
    }

    override fun onDestroy() {
        handler.removeCallbacks(ticker)
        netCallback?.let { cb -> runCatching { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(cb) } }
        netCallback = null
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
        // 주기 처리(30초마다, 잠자기 중에는 알람마다)가 확인 간격보다 훨씬 오래 돌지 못했으면 앱이 멈춰 있었던 것 → 기록
        val nowMs = System.currentTimeMillis()
        if (lastTickAt > 0 && prefs.loginAt != null && EventLog.stopped(nowMs - lastTickAt, prefs.intervalMin)) {
            val continued = gapSeenAt == lastTickAt && gapLine != null       // 바로 앞의 주기 처리도 멈춤 끝에 겨우 돈 것이면 이어진 멈춤
            if (!continued) gapFrom = lastTickAt
            gapLine = Background.put(this, EventLog.gapText(hm(gapFrom), hm(nowMs), nowMs - gapFrom, Background.exempt(this)), if (continued) gapLine else null)
            gapSeenAt = nowMs
        }
        lastTickAt = nowMs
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
        logEvent("로그인됨")
        runCatching { CookieManager.getInstance().flush() }     // 시스템이 앱을 다시 띄워도 로그인이 남아 있을 수 있게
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
        readProblem.clear()
        inboxSetAt = 0L
        prefs.listTableSeen = false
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
        if (pwVisible) startLoginAssist() else { loginAssist?.cancel(); LoginBridge.accepting = false }
        if (prevPwVisible && !pwVisible) {
            markLoggedIn()
            Notifications.clearAlert(this)
            // 로그인 직후 20초 뒤 첫 확인
            lastAttempt = System.currentTimeMillis() - prefs.intervalMin.coerceIn(1, 120) * 60_000L + 20_000L
            updateStatus()
        }
        prevPwVisible = pwVisible
    }

    // ───────────────────────── 로그인 정보 저장·자동 입력 ─────────────────────────

    /**
     * 로그인 화면이 떴을 때(설정에서 '로그인 정보 저장'을 켠 경우): 저장해 둔 아이디·비밀번호를 칸에 채우고,
     * 사용자가 직접 넣는 값을 지켜본다(로그인에 성공하면 저장). 로그인 버튼과 2차 인증은 사용자가 직접 한다.
     * 로그인 칸이 늦게 그려지는 화면을 위해 몇 번 다시 본다.
     */
    private fun startLoginAssist() {
        loginAssist?.cancel()
        if (!prefs.saveLogin) { LoginBridge.accepting = false; return }
        loginAssist = scope.launch {
            var filled = false
            for (wait in longArrayOf(0L, 1200L, 2500L, 5000L)) {
                delay(wait)
                if (WebHolder.loggingOut || !WebHolder.exists() || !prefs.saveLogin) return@launch
                val watch = jsString(call("login_watch"))
                LoginBridge.accepting = watch == "ok" || watch == "watching"
                if (!LoginBridge.accepting) continue
                if (!filled) {
                    val saved = LoginStore.load(this@MailService)
                    filled = saved == null || jsString(call("login_fill", saved.id, saved.pw)) != "noform"
                }
                if (filled) return@launch
            }
        }
    }

    /** 방금 로그인에 쓴 아이디·비밀번호가 있으면 휴대폰 안에 암호화해 저장한다(웹메일 화면이 실제로 뜬 뒤에만 부른다). */
    private fun saveLoginIfPending() {
        val p = LoginBridge.take() ?: return
        if (!prefs.saveLogin) return
        if (LoginStore.save(this, p.id, p.pw)) prefs.loginSavedNotice = true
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
        inboxClickedNow = false
        readLog.clear()
        note((if (manual) "직접 확인" else "자동 확인") + " " + now.format(DateTimeFormatter.ofPattern("HH:mm:ss")) +
            " · 웹메일 화면 보는 중 " + WebHolder.userOnWeb + " · 앱 화면 켜짐 " + WebHolder.activityResumed)
        onStatusChanged?.invoke()
        val wl = wakeLock()
        var r: CheckResult
        var page: PageSnapshot? = null
        var rows: List<MailRow>? = null
        var folderRows: Map<String, List<MailRow>> = emptyMap()
        var failKind = Rules.FailKind.Other
        val renderWait = prefs.renderWaitSec.coerceIn(1, 30) * 1000L
        // 웹메일 화면을 보고 있는 중에는(메일을 읽거나 쓰는 중일 수 있으므로) 수동 확인일 때만 새로고침
        val mayReload = manual || !WebHolder.userOnWeb
        // 앱 목록 화면을 보고 있거나 수동 확인이면, 웹메일이 다른 화면(메일 본문 등)에 있어도 받은메일함으로 돌려놓고 읽는다
        val mayReturn = manual || (WebHolder.activityResumed && !WebHolder.userOnWeb)
        try {
            if (!WebHolder.exists()) throw IllegalStateException("웹메일 화면이 없습니다. 앱을 열어 로그인해 주세요.")
            if (!networkAvailable()) throw CheckFail(Rules.FailKind.NoNetwork, "인터넷에 연결되어 있지 않습니다.")
            var reloadedPath = ""
            if (mayReload) call("reader_off")   // 읽기 맞춤이 켜진 채면 메일함 목록이 가려져 있으므로 먼저 되돌린다
            if (mayReload && prefs.refreshFramePath.isNotEmpty()) {
                val reloaded = call("reload_frame", prefs.refreshFramePath, prefs.refreshFrameUrl)
                note("메일함 프레임(${prefs.refreshFramePath}) 새로고침: $reloaded")
                if (reloaded == "true") { reloadedPath = prefs.refreshFramePath; delay(renderWait) }
            }
            if (WebHolder.topNavFailed) throw CheckFail(Rules.FailKind.Server, "웹메일에 연결하지 못했습니다. 자동으로 다시 접속합니다.")
            page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            // 웹메일이 다른 화면(메일 본문·다른 메일함)에 있으면, 허용되는 경우에 한해 먼저 받은메일함으로 돌려놓고 읽는다
            note("받은메일함 머리글 " + (if (MailAnalyzer.inboxListShown(page)) "보임" else "안 보임") +
                " · 메일함 목록 " + (if (page.folderTree.isNotBlank()) "찾음" else "못 찾음") + " · 프레임 ${page.frames?.size ?: 0}개")
            var inboxTried = false
            if (prefs.loginAt != null && !page.pwVisible && !MailAnalyzer.inboxListShown(page) && !inboxTrusted() &&
                MailAnalyzer.looksLikeWebmail(page) && (mayReturn || (mayReload && !store.has(""))) && mayTry("", manual)
            ) {
                inboxTried = true
                if (returnToInbox(renderWait)) page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
            }
            tryAutoSetup(page)
            r = MailAnalyzer.analyze(page, prefs.criteria())
            note("안읽은 수: " + r.message)
            if (r.status == CheckStatus.Error) failKind = Rules.FailKind.Page
            if (r.status == CheckStatus.Ok) {
                rows = readInboxRows(page, r, mayReload, manual, inboxTried, reloadedPath, renderWait)
                folderRows = readFolderRows(page, rows, mayReload, manual, renderWait)
            }
        } catch (e: Exception) {
            r = CheckResult(CheckStatus.Error, -1, "확인 실패: " + (e.message ?: e.javaClass.simpleName))
            failKind = (e as? CheckFail)?.kind ?: Rules.FailKind.Other
            note(r.message)
        }

        try {
            record(r, page, rows, folderRows, manual, failKind)
        } finally {
            checking = false
            if (wl.isHeld) wl.release()
            updateStatus()
        }
        return r
    }

    private fun record(
        r: CheckResult, page: PageSnapshot?, rows: List<MailRow>?, folderRows: Map<String, List<MailRow>>, manual: Boolean,
        failKind: Rules.FailKind = Rules.FailKind.Other,
    ) {
        prefs.lastCheckAt = System.currentTimeMillis()
        prefs.lastStatus = r.message

        if (r.status == CheckStatus.Error) {
            if (errorStreak == 0) {
                errorSince = System.currentTimeMillis()
                logEvent(EventLog.failText(failKind) + (if (lastOkAt > 0) " · 마지막 정상 확인 ${hm(lastOkAt)}" else ""))
            }
            errorKind = failKind
            errorStreak++
            if (errorStreak >= 3 && !prefs.disconnectNotified && !manual) {
                // 인터넷이 없어서 실패했는데 배터리 최적화 대상이면, 절전으로 막힌 것일 수 있으니 고칠 방법을 알려 준다
                if (failKind == Rules.FailKind.NoNetwork && Background.note(this) != null)
                    Notifications.alert(this, "화면을 꺼 둔 동안 새 메일 확인이 멈췄습니다",
                        "휴대폰 절전으로 이 앱의 인터넷이 막혔을 수 있습니다. 앱을 열어 홈 화면의 배터리 안내를 눌러 '제한 없음'으로 바꿔 주세요.")
                else
                    Notifications.alert(this, "웹메일 연결 끊김", "웹메일에 연결하지 못하고 있습니다. 그동안 새 메일 알림이 오지 않습니다.\n${r.message}")
                prefs.disconnectNotified = true
            }
        } else {
            if (errorStreak > 0) logEvent("다시 확인됨 · ${errorStreak}번 실패, ${(System.currentTimeMillis() - errorSince) / 60_000L}분 동안")
            errorStreak = 0
            if (prefs.disconnectNotified) {
                prefs.disconnectNotified = false
                Notifications.clearAlert(this)
            }
        }

        when (r.status) {
            CheckStatus.Ok -> {
                lastOkAt = System.currentTimeMillis()
                prefs.sessionNotified = false
                if (prefs.loginAt == null) markLoggedIn()
                saveLoginIfPending()
                notifyNewMail(r, page!!, rows, folderRows)
            }
            CheckStatus.LoginRequired -> {
                if (!manual && !prefs.sessionNotified) {
                    Notifications.alert(this, "로그인이 필요합니다", "웹메일 로그인이 끊겼습니다. 앱을 열어 다시 로그인해 주세요.")
                    prefs.sessionNotified = true
                }
                if (prefs.loginAt != null)
                    logEvent("웹메일이 로그인 화면으로 바뀜(웹메일 쪽에서 로그인이 끊김)" + (if (lastOkAt > 0) " · 마지막 정상 확인 ${hm(lastOkAt)}" else ""))
                if (prefs.loginAt != null || !store.isEmpty()) markLoggedOut()
            }
            else -> {}
        }
    }

    /**
     * 받은메일함의 메일 줄(보낸 사람·제목)을 읽는다. 읽지 못했으면 null.
     * 지금 목록이 받은메일함인지는 ① 목록 머리글("받은메일함 33/1077통") ② 앱이 받은메일함을 눌러 돌려놓은 뒤
     * 사용자가 웹메일 화면을 만지지 않았는지로 가린다. 둘 다 아니면, 웹메일 화면을 보고 있지 않을 때에 한해
     * 메일함 목록의 '받은메일함'을 눌러 돌려놓고 읽는다(최상위는 건드리지 않고, 메일 작성 중이면 누르지 않음).
     */
    private suspend fun readInboxRows(
        page: PageSnapshot, r: CheckResult, mayReload: Boolean, manual: Boolean, alreadyTried: Boolean, reloadedPath: String, renderWait: Long,
    ): List<MailRow>? {
        val increased = prefs.lastCount in 0 until r.count
        try {
            var cur = page
            var header = MailAnalyzer.inboxListShown(page)
            if ((header || inboxTrusted()) && increased && mayReload) {
                // 새 메일이 왔으면 목록을 새로 그리게 한다(이번 확인에서 이미 새로고침한 프레임이면 생략)
                val listFrame = MailAnalyzer.inboxListFrame(page)
                if (listFrame != null && listFrame.path != reloadedPath) {
                    if (call("reload_frame", listFrame.path, listFrame.url) == "true") delay(renderWait)
                } else if (listFrame == null) returnToInbox(renderWait)
                cur = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                header = MailAnalyzer.inboxListShown(cur)
            }
            if (!header && !inboxTrusted() && !inboxClickedNow) {
                // 지금 목록이 받은메일함인지 알 수 없다: 처음 읽거나 새 메일이 왔을 때, 웹메일 화면을 보고 있지 않으면 돌려놓고 읽는다
                if (alreadyTried || !mayReload || !(increased || !store.has("")) || !mayTry("", manual)) {
                    note("받은메일함 줄 읽기 건너뜀(지금 목록이 받은메일함인지 알 수 없음)")
                    if (!store.has("") && !readProblem.containsKey("")) readProblem[""] = "웹메일 화면을 보고 계신 동안에는 화면을 건드리지 않아 아직 읽지 못했습니다"
                    return null
                }
                if (!returnToInbox(renderWait)) return null
                cur = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                header = MailAnalyzer.inboxListShown(cur)
            }
            var raw = readRows()
            if (jsString(raw) == "mailview") {
                // 목록이 아닌 화면이다(메일 한 통을 열어 둔 화면 등. 머리글은 그대로 보여도 목록이 아니다).
                // 사용자가 웹메일 화면을 보고 있지 않을 때에만 받은메일함으로 돌려놓고 읽는다(읽고 있는 메일을 닫지 않게)
                note("웹메일이 목록 화면이 아니라(메일 읽기 화면 등) 목록 줄을 읽지 않음")
                if (WebHolder.userOnWeb || alreadyTried || inboxClickedNow || !returnToInbox(renderWait)) return null
                cur = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                header = MailAnalyzer.inboxListShown(cur)
                raw = readRows()
                if (jsString(raw) == "mailview") { note("받은메일함을 눌러도 목록 화면이 아님"); return null }
            }
            val rows = MailList.parse(raw)
            if (rows.isNotEmpty() && !prefs.listTableSeen && jsString(call("view_state")) == "list") prefs.listTableSeen = true
            note("받은메일함 줄: 화면에서 찾은 줄 ${rawCount(raw)}개 · 해석한 줄 ${rows.size}개 · 머리글 " + (if (header) "보임" else "안 보임"))
            // 줄이 없을 때: 머리글이 "0/0통"처럼 빈 메일함이라고 말해 줄 때만 빈 목록으로 받아들인다(목록을 잘못 지우지 않게)
            if (rows.isEmpty() && (rawCount(raw) > 0 || MailAnalyzer.inboxTotal(cur) != 0)) {
                failed("", if (rawCount(raw) > 0) "목록 줄은 찾았지만 보낸 사람·제목·날짜를 가려내지 못했습니다" else "웹메일 화면에서 메일 목록 줄을 찾지 못했습니다")
                return null
            }
            succeeded("")
            return rows
        } catch (e: Exception) {
            failed("", "읽는 중 오류: " + (e.message ?: e.javaClass.simpleName))
            return null
        }
    }

    /** 화면의 메일 목록 줄을 읽는다. 이 웹메일의 목록 표를 확인한 뒤에는 그 표 안에서만 읽는다. */
    private suspend fun readRows(): String? = call("read_rows", if (prefs.listTableSeen) "1" else "")

    private fun rawCount(json: String?): Int =
        runCatching { if (json.isNullOrBlank() || json == "null") 0 else org.json.JSONArray(json).length() }.getOrDefault(0)

    /** 메일함 목록의 '받은메일함'을 눌러 목록을 받은메일함으로 돌려놓는다. 메일 작성 중이면 누르지 않는다. 눌렀으면 true. */
    private suspend fun returnToInbox(renderWait: Long): Boolean {
        val res = jsString(call("open_inbox"))
        note("받은메일함 누르기: ${res ?: "응답 없음"}")
        when (res) {
            "ok" -> {}
            "editing" -> { failed("", "쓰고 있는 글 칸이 있는 것으로 보여 웹메일 화면을 건드리지 않았습니다"); return false }
            "notfound" -> { failed("", "메일함 목록에서 '받은메일함' 글자를 찾지 못했습니다"); return false }
            else -> { failed("", "웹메일 화면에서 스크립트가 응답하지 않았습니다"); return false }
        }
        delay(renderWait)
        inboxSetAt = System.currentTimeMillis()
        inboxClickedNow = true
        return true
    }

    /**
     * 따로 알릴 메일함의 메일 줄을 읽는다. 그 메일함의 안읽은 수가 늘었거나 아직 읽은 적이 없을 때만,
     * 웹메일 화면을 보고 있지 않을 때에 한해 메일함 이름을 눌러 목록을 띄워 읽고 받은메일함으로 돌아온다.
     * 메일을 열지 않으므로 읽음 처리되지 않는다. 메일 작성 중이면 아무것도 누르지 않는다.
     */
    private suspend fun readFolderRows(page: PageSnapshot, inboxRows: List<MailRow>?, mayReload: Boolean, manual: Boolean, renderWait: Long): Map<String, List<MailRow>> {
        val result = LinkedHashMap<String, List<MailRow>>()
        if (!mayReload) return result
        val counts = prefs.folderCounts
        val targets = prefs.folders.filter { name ->
            val n = MailAnalyzer.extractFolderCount(page, name, prefs.refreshFramePath)
            if (n == null) { readProblem[name] = "웹메일의 메일함 목록에서 '$name'을 찾지 못했습니다(이름이 다른지 확인해 주세요)"; return@filter false }
            val prev = counts[name] ?: -1
            prev in 0 until n || (!store.has(name) && mayTry(name, manual))
        }.take(MAX_FOLDER_VISITS)
        if (targets.isEmpty()) return result
        val inboxKeys = (inboxRows ?: store.items("").map { it.row }).map { it.key }
        var visited = false
        try {
            for (name in targets) {
                val res = jsString(call("open_folder", name))
                note("$name 누르기: ${res ?: "응답 없음"}")
                if (res == "editing") { readProblem[name] = "쓰고 있는 글 칸이 있는 것으로 보여 웹메일 화면을 건드리지 않았습니다"; break }
                if (res != "ok") {
                    failed(name, when (res) {
                        "notree" -> "웹메일 화면에서 메일함 목록을 찾지 못했습니다"
                        "notfound" -> "메일함 목록에서 '$name'을 찾지 못했습니다"
                        else -> "웹메일 화면에서 스크립트가 응답하지 않았습니다"
                    })
                    continue
                }
                visited = true
                inboxSetAt = 0L
                inboxClickedNow = false
                delay(renderWait)
                val p2 = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
                val stillInbox = MailAnalyzer.inboxListShown(p2)
                val shown = if (stillInbox) false else MailAnalyzer.folderListShown(p2, name)
                val raw = readRows()
                if (jsString(raw) == "mailview") {
                    note("$name: 눌렀지만 목록 화면이 아님")
                    failed(name, "메일함 이름을 눌렀지만 메일 목록이 뜨지 않았습니다")
                    continue
                }
                val rows = MailList.parse(raw)
                val sameAsInbox = rows.isNotEmpty() && rows.map { it.key } == inboxKeys
                note("$name 줄: 화면 ${rawCount(raw)}개 · 해석 ${rows.size}개 · 머리글 " +
                    (when (shown) { true -> "맞음"; false -> if (stillInbox) "받은메일함 그대로" else "다른 이름"; null -> "못 읽음" }) +
                    (if (sameAsInbox) " · 받은메일함 목록과 같음" else ""))
                // 눌러도 목록이 바뀌지 않았으면 쓰지 않는다. 머리글이 맞으면 빈 메일함도 받아들이고,
                // 머리글을 못 읽었으면 받은메일함 목록을 알고 있고 그와 다른 줄이 있을 때만 그 메일함의 목록으로 본다.
                val ok = when {
                    stillInbox || sameAsInbox -> false
                    shown == true -> rows.isNotEmpty() || rawCount(raw) == 0
                    else -> rows.isNotEmpty() && inboxKeys.isNotEmpty()
                }
                if (!ok) {
                    failed(name, when {
                        stillInbox || sameAsInbox -> "메일함 이름을 눌렀지만 목록이 바뀌지 않았습니다"
                        rows.isNotEmpty() -> "받은메일함 목록을 먼저 읽어야 이 메일함의 목록인지 가릴 수 있습니다"
                        rawCount(raw) > 0 -> "목록 줄은 찾았지만 보낸 사람·제목·날짜를 가려내지 못했습니다"
                        else -> "메일함을 열었지만 메일 목록 줄을 찾지 못했습니다"
                    })
                    continue
                }
                succeeded(name)
                result[name] = rows
            }
        } catch (e: Exception) {
            note("메일함 읽는 중 오류: " + (e.message ?: e.javaClass.simpleName))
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

    /** 웹메일 화면을 혼자 쓰는 동안 실행한다(새 메일 확인과 겹치지 않게). 30초 안에 차례가 오지 않으면 [busy]를 돌려준다. */
    private suspend fun <T> withWeb(busy: T, block: suspend () -> T): T {
        var waited = 0
        while (checking && waited++ < 150) delay(200)
        if (checking || WebHolder.loggingOut) return busy
        checking = true
        try {
            return block()
        } finally {
            checking = false
        }
    }

    /** 홈 목록의 그 메일(없으면 null). */
    fun findMail(id: String): MailItem? = store.find(id)

    /**
     * 사용자가 앱 목록에서 누른 메일을 웹메일 화면에서 연다(그 메일함 목록을 띄우고 그 줄의 제목을 누름).
     * 결과: "ok" 열림, "editing" 메일 작성 중이라 건드리지 않음, "notfound" 목록에서 찾지 못함, "busy" 다른 작업 중, "nologin" 로그인 필요.
     */
    suspend fun openMail(id: String): String {
        val item = store.find(id) ?: return "notfound"
        if (prefs.loginAt == null || !WebHolder.exists()) return "nologin"
        return withWeb("busy") {
            try {
                openLocked(item)
            } catch (e: CancellationException) {
                throw e
            } catch (_: Exception) {
                "notfound"
            }
        }
    }

    /** [openMail]의 본체. 웹메일 화면을 혼자 쓰는 중([withWeb])에만 부른다. */
    private suspend fun openLocked(item: MailItem): String {
        if (editing()) return "editing"
        val renderWait = prefs.renderWaitSec.coerceIn(1, 30) * 1000L
        call("reader_off")
        val page = MailAnalyzer.parseScriptResult(WebHolder.eval(asset("extract")))
        // 다른 메일을 열어 둔 화면이면 머리글이 맞아도 목록이 아니므로 그 메일함을 다시 눌러 목록을 띄운다
        // (이 웹메일이 목록 표를 쓰는 것을 이미 확인했다면, 목록 표가 안 보이는 화면은 모두 그렇게 본다)
        val shown = jsString(call("view_state"))
        val mailOpen = shown == "mail" || (prefs.listTableSeen && shown != "list")
        if (item.folder.isEmpty()) {
            if ((mailOpen || (!MailAnalyzer.inboxListShown(page) && !inboxTrusted())) && jsString(call("open_inbox")) == "ok") delay(renderWait)
        } else if (mailOpen || MailAnalyzer.inboxListShown(page) || MailAnalyzer.folderListShown(page, item.folder) != true) {
            val res = jsString(call("open_folder", item.folder))
            if (res == "editing") return "editing"
            if (res == "ok") delay(renderWait)
        }
        inboxSetAt = 0L   // 이제 웹메일 화면은 메일 본문(사용자가 보는 화면)
        return jsString(call("open_mail", item.row.sender, item.row.subject, item.row.date)) ?: "notfound"
    }

    /**
     * 앱 읽기 화면용: 그 메일을 웹메일 화면(보이지 않는 쪽)에서 열고, 보낸 사람·받는 사람·본문을 읽어 돌려준다.
     * 읽은 내용은 돌려줄 뿐 이 서비스에 남기지 않는다(저장·전송 없음). 진단용으로는 결과와 길이만 적어 둔다.
     * 결과 status: "ok" 읽음, "open" 메일은 열었으나 본문을 가져오지 못함(웹메일 화면에서 보면 됨),
     * "editing"·"notfound"·"busy"·"nologin" 은 [openMail]과 같다.
     */
    suspend fun readMail(id: String): ReadResult {
        val item = store.find(id) ?: return ReadResult("notfound")
        if (prefs.loginAt == null || !WebHolder.exists()) return ReadResult("nologin")
        return withWeb(ReadResult("busy")) {
            var opened = false
            try {
                val res = openLocked(item)
                if (res != "ok") return@withWeb ReadResult(res)
                opened = true
                var last: JSONObject? = null
                var lastState = "응답 없음"
                val until = SystemClock.elapsedRealtime() + READ_WAIT_MS
                while (SystemClock.elapsedRealtime() < until) {
                    delay(350)
                    val o = runCatching { JSONObject(call("extract_mail", item.row.subject) ?: "") }.getOrNull() ?: continue
                    lastState = o.optString("st")
                    if (lastState != "ok") { last = null; continue }
                    val settled = last != null && last.optString("html").length == o.optString("html").length && !o.optBoolean("pending")
                    last = o
                    if (settled) break
                }
                lastRead = if (last == null) "가져오지 못함($lastState)" else
                    "읽음 · 방식 ${last.optString("mode")} · 이름표 ${last.optInt("labels")}개 · 본문 글자 ${last.optInt("textLen")} · 그림 ${last.optInt("imgs")} · 틀 ${last.optInt("frames")}" +
                        (if (last.optBoolean("match")) "" else " · 제목 불일치") + (if (last.optBoolean("cut")) " · 잘림" else "")
                val o = last ?: return@withWeb ReadResult("open")
                ReadResult("ok", MailContent(o.optString("from"), o.optString("to"), o.optString("cc"), o.optString("html"), o.optString("base"), o.optBoolean("cut")))
            } catch (e: CancellationException) {
                throw e
            } catch (_: Exception) {
                ReadResult(if (opened) "open" else "notfound")
            }
        }
    }

    /**
     * 앱 읽기 화면의 [답장]·[전달]·[웹메일에서 보기]: 웹메일 화면에 그 메일을 띄우고(이미 떠 있으면 그대로),
     * 답장·전달이면 그 버튼을 눌러 쓰기 화면을 연다. 쓰는 것과 보내는 것은 사용자가 웹메일 화면에서 직접 한다.
     * kind: "답장" | "전달" | "check"(웹메일에서 보기 — 누르지 않음)
     * 결과: "ok", "open" 메일은 띄웠으나 버튼을 찾지 못함, "editing"·"notfound"·"busy"·"nologin".
     */
    suspend fun mailAction(id: String, kind: String): String {
        val item = store.find(id) ?: return "notfound"
        if (prefs.loginAt == null || !WebHolder.exists()) return "nologin"
        return withWeb("busy") {
            var opened = false
            try {
                if (editing()) return@withWeb "editing"
                call("reader_off")
                var r = jsString(call("mail_action", kind, item.row.subject))
                if (r == "nomail" || r == "other") {
                    val res = openLocked(item)
                    if (res != "ok") return@withWeb res
                    opened = true
                    val until = SystemClock.elapsedRealtime() + READ_WAIT_MS
                    do {
                        delay(400)
                        r = jsString(call("mail_action", "check", item.row.subject))
                    } while (r != "ok" && SystemClock.elapsedRealtime() < until)
                    if (r == "ok" && kind != "check") { delay(300); r = jsString(call("mail_action", kind, item.row.subject)) }
                }
                inboxSetAt = 0L
                when (r) {
                    "ok" -> "ok"
                    "editing" -> "editing"
                    else -> "open"
                }
            } catch (e: CancellationException) {
                throw e
            } catch (_: Exception) {
                if (opened) "open" else "notfound"
            }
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
            LoginBridge.reset()
            WebHolder.loggingOut = false
            updateStatus()
        }
    }

    private suspend fun expireSession() {
        val limit = sessionLimit()
        logEvent("로그인 유지시간(${limit}시간)이 지나 앱이 로그아웃함")
        logout()
        Notifications.alert(this, "로그인 유지시간이 지나 로그아웃했습니다",
            "로그인 유지시간(${limit}시간)이 지나 웹메일에서 로그아웃했습니다. 계속 알림을 받으려면 앱을 열어 다시 로그인하세요.")
        prefs.sessionNotified = true
        WebHolder.loadHome(this)
    }

    /** 로그아웃하고 앱 종료(서비스 중지, 웹메일 화면 폐기). */
    suspend fun logoutAndStop() {
        logEvent("직접 로그아웃하고 끝냄")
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

    /** '연결하지 못함' 배너에 보여 줄 글: 까닭과 언제부터인지, 다시 확인하는 중이면 그 사실. */
    fun disconnectText(): String {
        val kind = if (errorStreak == 0) Rules.FailKind.Server else errorKind       // 확인 실패 없이 접속 오류 화면만 뜬 경우
        val since = if (errorStreak == 0 || errorSince <= 0) "" else
            java.time.Instant.ofEpochMilli(errorSince).atZone(java.time.ZoneId.systemDefault()).format(DateTimeFormatter.ofPattern("HH:mm"))
        val restricted = runCatching { !getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName) }.getOrDefault(false)
        return Rules.disconnectText(kind, since, checking, restricted)
    }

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

/** 앱 읽기 화면에 보여 줄 메일 한 통. 화면에 보이는 동안만 메모리에 있고, 저장하거나 밖으로 보내지 않는다. */
class MailContent(val from: String, val to: String, val cc: String, val html: String, val base: String, val cut: Boolean)

/** [MailService.readMail]의 결과. status 가 "ok" 일 때만 content 가 있다. */
class ReadResult(val status: String, val content: MailContent? = null)
