package app.webmailnotifier

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.provider.Settings
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowManager
import android.webkit.WebChromeClient
import android.widget.BaseAdapter
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.PopupMenu
import android.widget.ProgressBar
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import app.webmailnotifier.core.CheckStatus
import app.webmailnotifier.core.Home
import app.webmailnotifier.core.HomeEntry
import app.webmailnotifier.core.MailAnalyzer
import app.webmailnotifier.core.MailList
import app.webmailnotifier.core.Rules
import kotlinx.coroutines.Job
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/**
 * 앱 화면. [홈] 탭은 읽어 온 메일 목록(챙길 메일·오늘·어제)을 앱 화면으로 보여 주고,
 * [웹메일] 탭은 웹메일 원래 화면이다(로그인·메일 읽기·쓰기). 로그인 버튼과 2차 인증은 항상 사용자가 직접 한다
 * (설정에서 켠 경우 아이디·비밀번호는 휴대폰 안에 암호화해 두었다가 로그인 화면에 채워 준다. OTP 는 저장하지 않는다).
 * 화면을 닫아도(뒤로 가기) 웹메일은 로그인 상태로 남아 백그라운드 확인이 계속된다.
 */
class MainActivity : Activity() {
    private val scope = MainScope()
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var prefs: Prefs

    private lateinit var subtitle: TextView
    private lateinit var homePane: LinearLayout
    private lateinit var tabs: LinearLayout
    private lateinit var tabHome: TextView
    private lateinit var tabWeb: TextView
    private lateinit var banner: LinearLayout
    private lateinit var bannerText: TextView
    private lateinit var bannerButton: TextView
    private lateinit var sessionBar: ProgressBar
    private lateinit var batteryNote: TextView
    private lateinit var chips: LinearLayout
    private lateinit var unreadSwitch: Switch
    private lateinit var list: ListView
    private lateinit var empty: TextView
    private val adapter = HomeAdapter()
    private lateinit var read: ReadPane

    /** 앱 읽기 화면에 띄운 메일(없으면 null). */
    private var readingId: String? = null
    private var readJob: Job? = null
    private var actionBusy = false

    private var onHome = false
    private var started = false
    /** 목록에서 고른 메일함: null 전체, "" 받은메일함, 그 외 감시 메일함 이름 */
    private var filter: String? = null
    /** 이 시각 뒤에 처음 보인 메일에 NEW 를 붙인다(홈을 마지막으로 떠난 시각). */
    private var newSince = 0L
    private var welcomedLogin: LocalDateTime? = null
    private var bannerAction: (() -> Unit)? = null

    private val minuteTick = object : Runnable {
        override fun run() {
            refreshUi()
            handler.postDelayed(this, 30_000L)
        }
    }

    companion object {
        private const val REQ_FILE = 11
        private const val REQ_NOTIFY = 12

        private const val NAVY = 0xFF1F3864.toInt()
        private const val BLUE = 0xFF2F5597.toInt()
        private const val ACCENT = 0xFF0070C0.toInt()
        private const val TEXT = 0xFF1B2330.toInt()
        private const val TEXT_SUB = 0xFF5B6675.toInt()
        private const val TEXT_FAINT = 0xFF8A94A3.toInt()
        private const val LINE = 0xFFE3E7EE.toInt()
        private const val PAGE = 0xFFF5F7FA.toInt()
        private const val WHITE = 0xFFFFFFFF.toInt()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = Prefs(this)
        Notifications.createChannels(this)

        val webContainer = FrameLayout(this).apply { setBackgroundColor(WHITE) }
        setContentView(buildUi(webContainer))

        val fresh = !WebHolder.exists()
        WebHolder.attach(this, webContainer)
        if (fresh || WebHolder.peek()?.url.isNullOrEmpty()) WebHolder.loadHome(this)
        MailService.start(this)
        WebHolder.fileChooserLauncher = { params -> launchFileChooser(params) }

        // 로그인 전이면 웹메일(로그인 화면)부터, 로그인돼 있으면 홈 목록부터
        showTab(home = prefs.loginAt != null)
        started = true
        handleIntent(intent)
        askPermissions()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIntent(intent)
    }

    override fun onResume() {
        super.onResume()
        if (prefs.secureScreen) window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        else window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        WebHolder.activityResumed = true
        WebHolder.webTabVisible = !onHome
        MailService.onStatusChanged = { runOnUiThread { refreshUi() } }
        if (onHome) newSince = prefs.homeViewedAt
        MailService.instance?.recheckIfFailing()            // 확인이 실패해 있었으면(연결 끊김 배너) 앱을 여는 대로 다시 확인
        handler.removeCallbacks(minuteTick)
        handler.post(minuteTick)
        watchReader()
    }

    override fun onPause() {
        readerJob?.cancel()
        handler.removeCallbacks(minuteTick)
        if (onHome) prefs.homeViewedAt = System.currentTimeMillis() else WebHolder.markWebUse()
        WebHolder.activityResumed = false
        super.onPause()
    }

    override fun onDestroy() {
        handler.removeCallbacks(minuteTick)
        readJob?.cancel()
        read.hide()
        MailService.onStatusChanged = null
        WebHolder.fileChooserLauncher = null
        WebHolder.detach(this)
        scope.cancel()
        super.onDestroy()
    }

    /**
     * 뒤로 가기: 웹메일 최상위 화면을 벗어나면 강제 로그아웃되므로 페이지를 뒤로 넘기지 않는다.
     * 앱 읽기 화면에서는 목록으로, 웹메일 탭에서는 홈 목록으로, 홈에서는 앱만 내린다.
     */
    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        when {
            readingId != null -> closeRead()
            !onHome && prefs.loginAt != null -> showTab(home = true)
            else -> moveTaskToBack(true)
        }
    }

    /** 알림을 눌러 들어온 경우의 처리(홈으로, 그 메일 열기, 로그인 유지시간 연장). */
    private fun handleIntent(i: Intent?) {
        val action = i?.getStringExtra(Notifications.EXTRA_ACTION) ?: return
        val mailId = i.getStringExtra(Notifications.EXTRA_MAIL_ID)
        i.removeExtra(Notifications.EXTRA_ACTION)
        i.removeExtra(Notifications.EXTRA_MAIL_ID)
        if (prefs.loginAt == null) return
        // 메일을 바로 읽으러 가는 길이면 목록 새로 읽기는 미룬다(웹메일 화면을 두 일이 번갈아 쓰느라 늦어지지 않게)
        showTab(home = true, refresh = !(action == Notifications.ACTION_OPEN_MAIL && prefs.readInApp))
        when (action) {
            Notifications.ACTION_OPEN_MAIL -> if (mailId != null && MailService.store.find(mailId) != null) openMail(mailId)
            Notifications.ACTION_EXTEND -> askExtend()
        }
    }

    // ───────────────────────── 화면 만들기 ─────────────────────────

    private fun dp(v: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt()

    private fun round(color: Int, radiusDp: Int, strokeColor: Int? = null) = GradientDrawable().apply {
        setColor(color)
        cornerRadius = dp(radiusDp).toFloat()
        if (strokeColor != null) setStroke(dp(1), strokeColor)
    }

    private fun ripple(borderless: Boolean): Drawable? {
        val tv = TypedValue()
        val attr = if (borderless) android.R.attr.selectableItemBackgroundBorderless else android.R.attr.selectableItemBackground
        if (!theme.resolveAttribute(attr, tv, true) || tv.resourceId == 0) return null
        return runCatching { getDrawable(tv.resourceId) }.getOrNull()
    }

    private fun label(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text
        setTextSize(TypedValue.COMPLEX_UNIT_SP, sp)
        setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
    }

    private fun iconButton(kind: IconDrawable.Kind, description: String, onClick: (View) -> Unit) = ImageView(this).apply {
        setImageDrawable(IconDrawable(kind, WHITE, dp(24)))
        scaleType = ImageView.ScaleType.CENTER
        contentDescription = description
        background = ripple(borderless = true)
        isClickable = true
        setOnClickListener { onClick(it) }
    }

    private fun buildUi(webContainer: FrameLayout): View {
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setBackgroundColor(NAVY) }

        // ── 위쪽 제목 줄 ──
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            minimumHeight = dp(56)
            setPadding(dp(16), dp(6), dp(4), dp(6))
        }
        val titles = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        titles.addView(label(getString(R.string.app_name), 18f, WHITE, bold = true))
        subtitle = label(getString(R.string.starting), 12f, 0xD9FFFFFF.toInt()).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        titles.addView(subtitle)
        bar.addView(titles, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        bar.addView(iconButton(IconDrawable.Kind.Refresh, "지금 확인") { checkNow() }, LinearLayout.LayoutParams(dp(48), dp(48)))
        bar.addView(iconButton(IconDrawable.Kind.More, "메뉴") { showMenu(it) }, LinearLayout.LayoutParams(dp(48), dp(48)))
        root.addView(bar)

        // ── 가운데: 웹메일 원래 화면 위에 홈 목록을 덮는다(웹메일은 로그인 상태로 계속 살아 있어야 하므로 떼지 않음) ──
        val content = FrameLayout(this)
        val webPane = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setBackgroundColor(WHITE) }
        webPane.addView(WebTools.bar(this, prefs) { WebHolder.peek() }, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        webPane.addView(webContainer, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        content.addView(webPane, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        homePane = buildHome()
        content.addView(homePane, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        // 앱 읽기 화면: 홈 목록 위에 덮는다(누른 메일의 보낸 사람·제목·본문)
        read = ReadPane(this, prefs, onClose = { closeRead() }, onAction = { readAction(it) })
        content.addView(read.view, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        root.addView(content, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        // ── 아래 탭 ──
        root.addView(View(this).apply { setBackgroundColor(LINE) }, ViewGroup.LayoutParams.MATCH_PARENT, dp(1))
        tabs = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setBackgroundColor(WHITE) }
        tabHome = tab("홈", IconDrawable.Kind.Home) { if (readingId != null && onHome) closeRead() else showTab(home = true) }
        tabWeb = tab("웹메일", IconDrawable.Kind.Web) { showTab(home = false) }
        tab("설정", IconDrawable.Kind.Settings) { startActivity(Intent(this, SettingsActivity::class.java)) }
        root.addView(tabs)

        applyInsets(root)
        return root
    }

    private fun tab(text: String, kind: IconDrawable.Kind, onClick: () -> Unit): TextView {
        val t = label(text, 11f, TEXT_FAINT).apply {
            gravity = Gravity.CENTER
            setPadding(0, dp(7), 0, dp(6))
            compoundDrawablePadding = dp(2)
            setCompoundDrawablesWithIntrinsicBounds(null, IconDrawable(kind, TEXT_FAINT, dp(22)), null, null)
            background = ripple(borderless = false)
            isClickable = true
            setOnClickListener { onClick() }
        }
        tabs.addView(t, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        return t
    }

    private fun paintTab(t: TextView, selected: Boolean) {
        val c = if (selected) NAVY else TEXT_FAINT
        t.setTextColor(c)
        t.typeface = if (selected) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
        (t.compoundDrawables[1] as? IconDrawable)?.setColor(c)
    }

    private fun buildHome(): LinearLayout {
        val pane = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(PAGE)
            isClickable = true          // 아래에 깔린 웹메일 화면으로 터치가 새지 않게
        }

        // 상태 배너(정상·곧 로그아웃·로그인 필요·연결 끊김)
        banner = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(14), dp(10), dp(10), dp(10)) }
        val bannerRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        bannerText = label("", 13f, TEXT)
        bannerRow.addView(bannerText, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        bannerButton = label("", 13f, WHITE, bold = true).apply {
            gravity = Gravity.CENTER
            setPadding(dp(12), dp(8), dp(12), dp(8))
            background = round(NAVY, 8)
            isClickable = true
            setOnClickListener { bannerAction?.invoke() }
        }
        bannerRow.addView(bannerButton, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(8) })
        banner.addView(bannerRow)
        sessionBar = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply {
            max = 1000
            progressTintList = ColorStateList.valueOf(BLUE)
            progressBackgroundTintList = ColorStateList.valueOf(0xFFC9D6EA.toInt())
        }
        banner.addView(sessionBar, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(4)).apply { topMargin = dp(8); rightMargin = dp(4) })
        pane.addView(banner, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { setMargins(dp(12), dp(10), dp(12), dp(2)) })

        // 배터리 설정 안내(최적화 대상이거나 백그라운드 사용이 제한돼 있을 때만 보임). 누르면 고치는 화면을 연다
        batteryNote = label("", 12.5f, 0xFF7A4B00.toInt()).apply {
            setPadding(dp(14), dp(9), dp(14), dp(9))
            background = round(0xFFFFF3D6.toInt(), 12)
            isClickable = true
            visibility = View.GONE
            setOnClickListener { Background.openBatterySettings(this@MainActivity) }
        }
        pane.addView(batteryNote, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { setMargins(dp(12), dp(6), dp(12), 0) })

        // 메일함 고르기
        chips = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(dp(12), dp(8), dp(12), dp(4)) }
        pane.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(chips) })

        // 안읽은 메일만
        val filterRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(16), 0, dp(12), dp(4)) }
        filterRow.addView(label("웹메일 첫 화면에 보이는 목록입니다", 12f, TEXT_FAINT), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        unreadSwitch = Switch(this).apply {
            text = "안읽은 메일만"
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
            setTextColor(TEXT_SUB)
            isChecked = prefs.unreadOnly
            setOnCheckedChangeListener { _, v -> prefs.unreadOnly = v; renderList() }
        }
        filterRow.addView(unreadSwitch)
        pane.addView(filterRow)

        // 목록
        val box = FrameLayout(this)
        list = ListView(this).apply {
            divider = ColorDrawable(LINE)
            dividerHeight = 1
            setBackgroundColor(WHITE)
            adapter = this@MainActivity.adapter
            setOnItemClickListener { _, _, pos, _ -> (this@MainActivity.adapter.getItem(pos) as? HomeEntry.Mail)?.let { openMail(it.item.id) } }
        }
        box.addView(list, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        empty = label("", 14f, TEXT_SUB).apply { gravity = Gravity.CENTER; setPadding(dp(32), dp(32), dp(32), dp(32)); setBackgroundColor(PAGE) }
        box.addView(empty, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        pane.addView(box, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        return pane
    }

    private fun applyInsets(root: View) {
        root.setOnApplyWindowInsetsListener { v, insets ->
            if (Build.VERSION.SDK_INT >= 30) {
                val bars = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
                val ime = insets.getInsets(WindowInsets.Type.ime())
                val typing = ime.bottom > bars.bottom
                v.setPadding(bars.left, bars.top, bars.right, if (typing) ime.bottom else 0)
                // 키보드가 올라오면 탭을 숨겨 글 쓰는 화면을 넓게 쓴다
                tabs.visibility = if (typing) View.GONE else View.VISIBLE
                tabs.setPadding(0, 0, 0, if (typing) 0 else bars.bottom)
            } else {
                @Suppress("DEPRECATION")
                v.setPadding(insets.systemWindowInsetLeft, insets.systemWindowInsetTop, insets.systemWindowInsetRight, insets.systemWindowInsetBottom)
            }
            insets
        }
    }

    // ───────────────────────── 탭 ─────────────────────────

    private fun showTab(home: Boolean, refresh: Boolean = true) {
        if (readingId != null) closeRead(refresh = false)
        val now = System.currentTimeMillis()
        if (started && onHome && !home) prefs.homeViewedAt = now
        if (!started || (!onHome && home)) newSince = prefs.homeViewedAt
        val cameBack = started && !onHome && home
        if (!home || !onHome) WebHolder.markWebUse()   // 웹메일 화면에 들어갈 때·나올 때
        onHome = home
        homePane.visibility = if (home) View.VISIBLE else View.GONE
        WebHolder.webTabVisible = !home
        paintTab(tabHome, home)
        paintTab(tabWeb, !home)
        refreshUi()
        // 홈으로 나오면 읽기 맞춤을 되돌려 둔다(앱이 메일함 목록을 누를 수 있게). 웹메일 탭에서는 열린 메일을 지켜보며 맞춘다
        if (home) WebHolder.peek()?.let { WebTools.readerOff(this, it) }
        WebTools.readerPaused = false
        watchReader()
        // 웹메일에서 메일을 읽고 돌아오면 목록(읽음 표시)을 곧바로 새로 읽는다
        if (cameBack && refresh) MailService.instance?.checkSoon()
    }

    // ───────────────────────── 홈 화면 그리기 ─────────────────────────

    private fun refreshUi() {
        val svc = MailService.instance
        // 로그아웃됐으면(자동 로그아웃 포함) 읽고 있던 메일도 화면에서 내린다
        if (readingId != null && prefs.loginAt == null) { closeRead(refresh = false); return }
        subtitle.text = when {
            svc == null -> getString(R.string.starting)
            svc.isChecking -> "새 메일 확인 중…"
            else -> svc.statusText()
        }
        renderBanner(svc)
        val note = if (prefs.loginAt != null) Background.note(this) else null
        batteryNote.text = note ?: ""
        batteryNote.visibility = if (note != null) View.VISIBLE else View.GONE
        renderChips()
        renderList()
        // 로그인 뒤 첫 목록을 읽어 왔을 때 한 번 안내
        val login = prefs.loginAt
        if (!onHome && login != null && login != welcomedLogin && !MailService.store.isEmpty()) {
            welcomedLogin = login
            Toast.makeText(this, "로그인되었습니다. 아래 [홈]에서 메일 목록을 볼 수 있습니다.", Toast.LENGTH_LONG).show()
        }
        if (prefs.loginSavedNotice && !isFinishing && !isDestroyed) {
            prefs.loginSavedNotice = false
            AlertDialog.Builder(this)
                .setTitle("로그인 정보를 저장했습니다")
                .setMessage("방금 로그인한 아이디와 비밀번호를 이 휴대폰 안에 암호화해 저장했습니다. 다음부터는 로그인 화면에 자동으로 채워지니 로그인 버튼만 누르시면 됩니다(2차 인증은 그대로 직접).\n\n저장을 끄거나 지우려면 [설정] → 로그인 정보에서 할 수 있습니다.")
                .setPositiveButton("확인", null).show()
        }
    }

    private fun checkedAtText(): String {
        val at = prefs.lastCheckAt
        if (at <= 0) return ""
        return Instant.ofEpochMilli(at).atZone(ZoneId.systemDefault()).format(DateTimeFormatter.ofPattern("HH:mm")) + " 확인"
    }

    private fun renderBanner(svc: MailService?) {
        val state = svc?.homeState() ?: if (prefs.loginAt == null) Rules.HomeState.LoginNeeded else Rules.HomeState.Ok
        val remaining = Rules.sessionRemaining(prefs.maxSessionHours, prefs.sessionExtraHours, prefs.loginAt, LocalDateTime.now())
        var button: String? = null
        var showBar = false
        when (state) {
            Rules.HomeState.Ok -> {
                banner.background = round(0xFFE9F0FA.toInt(), 12)
                val parts = mutableListOf(if (prefs.enabled) "정상 확인 중" else "새 메일 확인이 꺼져 있습니다(설정에서 켤 수 있음)")
                checkedAtText().takeIf { it.isNotEmpty() }?.let { parts.add(it) }
                if (remaining != null && !remaining.isNegative) {
                    parts.add("자동 로그아웃까지 ${Rules.durationText(remaining)}")
                    showBar = true
                }
                bannerText.text = parts.joinToString(" · ")
            }
            Rules.HomeState.Expiring -> {
                banner.background = round(0xFFFFF3D6.toInt(), 12)
                val left = if (remaining != null && !remaining.isNegative) Rules.durationText(remaining) else "잠시"
                if (Rules.canExtend(prefs.maxSessionHours, prefs.sessionExtraHours)) {
                    bannerText.text = "$left 뒤 자동 로그아웃됩니다. 더 쓰려면 연장하세요."
                    button = "${Rules.EXTEND_STEP_HOURS}시간 연장"
                    bannerAction = { askExtend() }
                } else {
                    bannerText.text = "$left 뒤 자동 로그아웃됩니다(로그인 뒤 최대 ${Rules.MAX_TOTAL_HOURS}시간). 그 뒤에 다시 로그인해 주세요."
                }
                showBar = true
            }
            Rules.HomeState.LoginNeeded -> {
                banner.background = round(0xFFFDE9E9.toInt(), 12)
                bannerText.text = "로그인이 필요합니다. 로그인하면 새 메일 확인을 시작합니다."
                button = "로그인하기"
                bannerAction = { showTab(home = false) }
            }
            Rules.HomeState.Disconnected -> {
                banner.background = round(0xFFECEFF3.toInt(), 12)
                bannerText.text = svc?.disconnectText() ?: "웹메일에 연결하지 못하고 있습니다. 연결되면 자동으로 다시 확인합니다."
                if (svc?.isChecking != true) {              // 다시 확인하는 중에는 단추를 감춘다
                    button = "지금 확인"
                    bannerAction = { checkNow() }
                }
            }
        }
        bannerButton.visibility = if (button != null) View.VISIBLE else View.GONE
        if (button != null) bannerButton.text = button
        sessionBar.visibility = if (showBar) View.VISIBLE else View.GONE
        if (showBar && remaining != null) {
            val limitMin = Rules.sessionLimitHours(prefs.maxSessionHours, prefs.sessionExtraHours) * 60L
            val used = (limitMin - remaining.toMinutes()).coerceIn(0, limitMin.coerceAtLeast(1))
            sessionBar.progress = if (limitMin > 0) (used * 1000 / limitMin).toInt() else 0
        }
    }

    private fun renderChips() {
        chips.removeAllViews()
        val counts = prefs.folderCounts
        fun chip(text: String, value: String?) {
            val selected = filter == value
            val t = label(text, 13f, if (selected) WHITE else NAVY, bold = selected).apply {
                setPadding(dp(14), dp(7), dp(14), dp(7))
                background = if (selected) round(NAVY, 18) else round(WHITE, 18, 0xFFC9D3E3.toInt())
                isClickable = true
                setOnClickListener { filter = value; renderChips(); renderList() }
            }
            chips.addView(t, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { rightMargin = dp(8) })
        }
        val folders = prefs.folders
        if (filter != null && filter != "" && filter !in folders) filter = null
        chip("전체", null)
        chip("받은메일함" + (prefs.lastCount.takeIf { it > 0 }?.let { " $it" } ?: ""), "")
        folders.forEach { f -> chip(Home.folderLabel(f) + (counts[f]?.takeIf { it > 0 }?.let { " $it" } ?: ""), f) }
    }

    private fun renderList() {
        val entries = Home.build(
            MailService.store.all(), filter, prefs.unreadOnly, Home.parseKeywords(prefs.keywords), newSince, LocalDateTime.now(),
        )
        adapter.set(entries)
        val f = filter
        empty.text = when {
            entries.isNotEmpty() -> ""
            prefs.loginAt == null -> "로그인하면 여기에 메일 목록이 보입니다.\n\n아래 [웹메일]에서 로그인해 주세요."
            f != null && f != "" && !MailService.store.has(f) -> "이 메일함의 목록은 아직 읽지 못했습니다." + problemText(f)
            prefs.unreadOnly && !MailService.store.isEmpty() -> "안읽은 메일이 없습니다."
            MailService.store.isEmpty() -> "아직 읽어 온 목록이 없습니다." + problemText("")
            else -> "메일이 없습니다."
        }
        empty.visibility = if (entries.isEmpty()) View.VISIBLE else View.GONE
    }

    /** 목록을 읽지 못한 까닭과 다음에 해 볼 일. */
    private fun problemText(folder: String): String {
        val why = MailService.readProblem[folder] ?: (if (folder.isNotEmpty()) MailService.readProblem[""] else null)
        return (if (why != null) "\n\n까닭: $why" else "") +
            "\n\n위의 새로고침(↻)을 누르면 다시 읽어 봅니다. 계속 비어 있으면 메뉴(⋮) → [읽기 진단]의 내용을 복사해 보내 주세요."
    }

    private class RowHolder(val dot: View, val sender: TextView, val badge: TextView, val time: TextView, val subject: TextView, val reason: TextView)

    private inner class HomeAdapter : BaseAdapter() {
        private var items: List<HomeEntry> = emptyList()

        fun set(list: List<HomeEntry>) {
            items = list
            notifyDataSetChanged()
        }

        override fun getCount() = items.size
        override fun getItem(position: Int): HomeEntry = items[position]
        override fun getItemId(position: Int) = position.toLong()
        override fun getViewTypeCount() = 2
        override fun getItemViewType(position: Int) = if (items[position] is HomeEntry.Header) 0 else 1
        override fun areAllItemsEnabled() = false
        override fun isEnabled(position: Int) = items[position] is HomeEntry.Mail

        override fun getView(position: Int, convertView: View?, parent: ViewGroup?): View =
            when (val e = items[position]) {
                is HomeEntry.Header -> {
                    val t = (convertView as? TextView) ?: label("", 12.5f, TEXT_SUB, bold = true).apply {
                        setPadding(dp(16), dp(12), dp(16), dp(6))
                        setBackgroundColor(PAGE)
                    }
                    t.text = "${e.title} ${e.count}"
                    t.setTextColor(if (e.important) ACCENT else TEXT_SUB)
                    t
                }
                is HomeEntry.Mail -> {
                    val v = convertView ?: newRow()
                    bindRow(v.tag as RowHolder, v, e)
                    v
                }
            }

        private fun newRow(): View {
            val row = LinearLayout(this@MainActivity).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(14), dp(11), dp(14), dp(11)) }
            val top = LinearLayout(this@MainActivity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
            val dot = View(this@MainActivity).apply { background = GradientDrawable().apply { shape = GradientDrawable.OVAL; setColor(ACCENT) } }
            top.addView(dot, LinearLayout.LayoutParams(dp(8), dp(8)).apply { rightMargin = dp(8) })
            val sender = label("", 15f, TEXT).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
            top.addView(sender, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            val badge = label("NEW", 10f, WHITE, bold = true).apply { setPadding(dp(6), dp(1), dp(6), dp(1)); background = round(ACCENT, 8) }
            top.addView(badge, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(6) })
            val time = label("", 12f, TEXT_FAINT)
            top.addView(time, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(8) })
            row.addView(top)
            val subject = label("", 14f, TEXT_SUB).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.END }
            row.addView(subject, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(16); topMargin = dp(3) })
            val reason = label("", 11f, NAVY).apply { setPadding(dp(8), dp(2), dp(8), dp(2)); background = round(0xFFE3ECF9.toInt(), 8) }
            row.addView(reason, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(16); topMargin = dp(6) })
            row.tag = RowHolder(dot, sender, badge, time, subject, reason)
            return row
        }

        private fun bindRow(h: RowHolder, row: View, e: HomeEntry.Mail) {
            val m = e.item.row
            row.setBackgroundColor(if (e.pinned) 0xFFF4F8FE.toInt() else WHITE)
            h.dot.visibility = if (m.unread) View.VISIBLE else View.INVISIBLE
            h.sender.text = MailList.nameOnly(m.sender)
            h.sender.typeface = if (m.unread) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
            h.badge.visibility = if (e.isNew) View.VISIBLE else View.GONE
            h.time.text = e.time
            h.subject.text = m.subject
            h.subject.setTextColor(if (m.unread) TEXT else TEXT_SUB)
            val reason = e.reason?.let { if (it.startsWith("낱말: ")) it else Home.folderLabel(it) }
            h.reason.visibility = if (reason != null) View.VISIBLE else View.GONE
            if (reason != null) h.reason.text = reason
        }
    }

    // ───────────────────────── 메일 열기·연장·확인 ─────────────────────────

    private fun toast(msg: String) = Toast.makeText(this, msg, Toast.LENGTH_LONG).show()

    private var readerJob: Job? = null

    /**
     * 웹메일 탭을 보는 동안 열어 둔 메일을 휴대폰 폭에 맞춘다(설정 '읽기 맞춤'이 켜져 있을 때).
     * 메일이 열리면 맞추고, 메일 읽기 화면을 벗어나면(목록·답장 쓰기 등) 원래 배치로 되돌린다.
     * 사용자가 [원래 화면]을 누른 메일은 다시 맞추지 않는다.
     */
    private fun watchReader() {
        readerJob?.cancel()
        if (onHome || !prefs.readerFit || prefs.loginAt == null) return
        readerJob = scope.launch {
            delay(500)
            while (isActive && !onHome) {
                val w = WebHolder.peek() ?: break
                val st = runCatching { WebHolder.eval(Js.call(this@MainActivity, "reader_state"))?.trim('"') }.getOrNull()
                when (st) {
                    "on" -> WebTools.readerOn = true
                    "stale" -> if (!WebTools.readerPaused && MailService.instance?.busy() != true) WebTools.readerApply(this@MainActivity, w, quiet = true)
                    "gone" -> { if (WebTools.readerOn) WebTools.readerOff(this@MainActivity, w); WebTools.readerPaused = false }
                }
                delay(1200)
            }
        }
    }

    /** 목록·알림에서 누른 메일을 연다: 앱 읽기 화면으로(설정에서 끄면 웹메일 화면에서). */
    private fun openMail(id: String) {
        if (prefs.readInApp) readInApp(id) else openOnWeb(id)
    }

    /** 누른 메일을 웹메일 원래 화면에서 연다(답장·전달도 그 화면에서). */
    private fun openOnWeb(id: String) {
        val svc = MailService.instance ?: return
        subtitle.text = "메일 여는 중…"
        scope.launch { leaveToWeb(svc.openMail(id)) }
    }

    /** 웹메일 화면으로 넘어가며, 메일을 열지 못했으면 까닭을 알린다. */
    private fun leaveToWeb(result: String, note: String? = null) {
        when (result) {
            "busy" -> { refreshUi(); toast("새 메일을 확인하는 중입니다. 잠시 뒤 다시 눌러 주세요.") }
            else -> {
                closeRead(refresh = false)
                showTab(home = false, refresh = false)
                when (result) {
                    "ok" -> if (note != null) toast(note)
                    "open" -> toast(note ?: "앱 화면으로 가져오지 못해 웹메일 화면으로 엽니다.")
                    "editing" -> toast("쓰고 있는 메일이 있어 다른 메일을 열지 않았습니다.")
                    "nologin" -> toast("로그인이 필요합니다.")
                    else -> toast("웹메일 목록에서 그 메일을 찾지 못했습니다. 이 화면에서 직접 열어 주세요.")
                }
            }
        }
    }

    /**
     * 누른 메일을 앱 읽기 화면으로 보여 준다. 목록의 보낸 사람·제목으로 화면을 먼저 띄우고,
     * 보이지 않는 웹메일 화면에서 그 메일을 열어 본문을 읽어 온다. 가져오지 못하면 웹메일 화면으로 넘어간다.
     */
    private fun readInApp(id: String) {
        val svc = MailService.instance ?: return
        val item = svc.findMail(id)
        if (item == null) { toast("목록에서 그 메일을 찾지 못했습니다. 새로고침 후 다시 눌러 주세요."); return }
        if (!onHome) showTab(home = true, refresh = false)
        readJob?.cancel()
        readingId = id
        read.showLoading(if (item.folder.isEmpty()) "받은메일함" else item.folder, item.row.subject, item.row.sender, item.row.date)
        readJob = scope.launch {
            val r = svc.readMail(id)
            if (readingId != id) return@launch          // 그 사이 닫았거나 다른 메일을 눌렀다
            val c = r.content
            if (r.status == "ok" && c != null) read.showBody(c)
            else if (r.status == "busy") { closeRead(refresh = false); toast("새 메일을 확인하는 중입니다. 잠시 뒤 다시 눌러 주세요.") }
            else leaveToWeb(r.status)
            refreshUi()
        }
    }

    /** 앱 읽기 화면을 닫고 본문을 버린다. 읽고 나온 것이면 목록(읽음 표시)을 곧 새로 읽는다. */
    private fun closeRead(refresh: Boolean = true) {
        if (readingId == null) return
        readingId = null
        readJob?.cancel()
        readJob = null
        read.hide()
        if (refresh) MailService.instance?.checkSoon()
        refreshUi()
    }

    /** 앱 읽기 화면의 [답장]·[전달]·[웹메일에서 보기]: 웹메일 화면으로 넘긴다(쓰기·보내기는 그 화면에서 직접). */
    private fun readAction(kind: String) {
        val id = readingId ?: return
        val svc = MailService.instance ?: return
        if (actionBusy) return
        actionBusy = true
        read.setBusy(true)
        scope.launch {
            val r = try { svc.mailAction(id, kind) } finally { actionBusy = false; read.setBusy(false) }
            if (readingId != id) return@launch
            if (r == "busy") toast("새 메일을 확인하는 중입니다. 잠시 뒤 다시 눌러 주세요.")
            else if (kind == ReadPane.ON_WEB) leaveToWeb(if (r == "open") "ok" else r)
            else leaveToWeb(r, if (r == "open") "웹메일 화면에서 [$kind] 버튼을 눌러 주세요." else null)
        }
    }

    /** 로그인 유지시간 연장: 휴대폰의 지문·화면 잠금으로 본인 확인을 한 뒤 4시간 늘린다(로그인 뒤 최대 16시간). */
    private fun askExtend() {
        val svc = MailService.instance ?: return
        if (!svc.canExtend()) {
            toast(if (prefs.loginAt == null) "로그인 후에 연장할 수 있습니다." else "더 연장할 수 없습니다(로그인 뒤 최대 ${Rules.MAX_TOTAL_HOURS}시간).")
            return
        }
        Auth.confirm(this, "로그인 유지시간 연장", "본인 확인 후 ${Rules.EXTEND_STEP_HOURS}시간 더 유지합니다(로그인 뒤 최대 ${Rules.MAX_TOTAL_HOURS}시간).") {
            if (svc.extendSession()) {
                val left = svc.sessionRemaining()?.let { Rules.durationText(it) } ?: ""
                toast("연장했습니다. 자동 로그아웃까지 $left")
            }
            refreshUi()
        }
    }

    private fun checkNow() {
        val svc = MailService.instance ?: run { MailService.start(this); return }
        subtitle.text = "새 메일 확인 중…"
        scope.launch {
            val r = svc.runCheck(manual = true)
            refreshUi()
            if (r == null) return@launch
            if (r.status == CheckStatus.Ok) {
                Toast.makeText(this@MainActivity, "확인했습니다 · 받은메일함 ${r.message}", Toast.LENGTH_SHORT).show()
                return@launch
            }
            AlertDialog.Builder(this@MainActivity)
                .setTitle("확인 결과")
                .setMessage(
                    r.message + when (r.status) {
                        CheckStatus.NotFound -> "\n\n[웹메일] 탭에서 받은메일함 화면을 띄운 뒤 메뉴 → [알림 기준 다시 찾기]를 실행하세요."
                        CheckStatus.LoginRequired -> "\n\n[웹메일] 탭에서 로그인해 주세요."
                        else -> ""
                    },
                )
                .setPositiveButton("확인", null).show()
        }
    }

    // ───────────────────────── 권한 ─────────────────────────

    private fun askPermissions() {
        if (Build.VERSION.SDK_INT >= 33 && !Notifications.canNotify(this)) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), REQ_NOTIFY)
            return
        }
        askBatteryExemption()
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == REQ_NOTIFY) askBatteryExemption()
    }

    /** 절전(Doze) 중에도 주기 확인이 되도록 배터리 최적화 예외를 요청한다. */
    private fun askBatteryExemption() {
        val pm = getSystemService(PowerManager::class.java)
        if (pm.isIgnoringBatteryOptimizations(packageName)) return
        AlertDialog.Builder(this)
            .setTitle("배터리 사용량 최적화 해제")
            .setMessage("화면이 꺼진 동안에도 새 메일을 확인하려면 이 앱을 배터리 최적화 대상에서 빼야 합니다.\n\n다음 화면에서 [허용]을 눌러 주세요.")
            .setPositiveButton("계속") { _, _ ->
                runCatching {
                    @Suppress("BatteryLife")
                    startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
                }
            }
            .setNegativeButton("나중에", null)
            .show()
    }

    // ───────────────────────── 첨부 파일 선택·본인 확인 결과 ─────────────────────────

    private fun launchFileChooser(params: WebChromeClient.FileChooserParams): Boolean = try {
        @Suppress("DEPRECATION")
        startActivityForResult(params.createIntent(), REQ_FILE)
        true
    } catch (_: Exception) {
        false
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION")
        super.onActivityResult(requestCode, resultCode, data)
        if (Auth.onActivityResult(requestCode, resultCode)) return
        if (requestCode != REQ_FILE) return
        val cb = WebHolder.pendingFileCallback ?: return
        WebHolder.pendingFileCallback = null
        val uris: Array<Uri>? = when {
            resultCode != RESULT_OK || data == null -> null
            data.clipData != null -> Array(data.clipData!!.itemCount) { data.clipData!!.getItemAt(it).uri }
            data.data != null -> arrayOf(data.data!!)
            else -> null
        }
        cb.onReceiveValue(uris)
    }

    // ───────────────────────── 메뉴 ─────────────────────────

    private fun showMenu(anchor: View) {
        val m = PopupMenu(this, anchor)
        m.menu.add(0, 1, 0, "알림 받을 메일함")
        m.menu.add(0, 2, 1, "알림 기준 다시 찾기")
        m.menu.add(0, 3, 2, "로그인 유지시간 연장")
        m.menu.add(0, 4, 3, "웹메일 처음 화면으로")
        m.menu.add(0, 6, 4, "읽기 진단")
        m.menu.add(0, 7, 5, "끊김 기록")
        m.menu.add(0, 5, 6, "로그아웃 후 종료")
        m.setOnMenuItemClickListener {
            when (it.itemId) {
                1 -> pickFolders()
                2 -> findCriteria()
                3 -> askExtend()
                4 -> confirm("웹메일 처음 화면으로 갈까요?\n공단 웹메일은 이 경우 로그아웃될 수 있습니다.") { WebHolder.loadHome(this); showTab(home = false) }
                5 -> confirm("웹메일에서 로그아웃하고 알림을 끝낼까요?\n앱이 들고 있던 메일 목록도 함께 지웁니다.") { logoutAndExit() }
                6 -> showDiagnosis()
                7 -> showBackgroundLog()
            }
            true
        }
        m.show()
    }

    private fun confirm(msg: String, ok: () -> Unit) {
        AlertDialog.Builder(this).setMessage(msg).setPositiveButton("확인") { _, _ -> ok() }.setNegativeButton("취소", null).show()
    }

    private suspend fun snapshot() = runCatching { MailAnalyzer.parseScriptResult(WebHolder.eval(Js.get(this, "extract"))) }.getOrNull()

    /** 웹메일 왼쪽 메일함 목록을 체크박스로 보여 주고, 새 메일 알림을 받을 메일함을 고른다. */
    private fun pickFolders() = scope.launch {
        val page = snapshot()
        val folderList = page?.let { MailAnalyzer.listFolders(it) }.orEmpty()
        if (folderList.isEmpty()) {
            AlertDialog.Builder(this@MainActivity).setMessage("메일함 목록을 찾지 못했습니다. 로그인 후 웹메일 첫 화면(메일함 목록이 보이는 화면)에서 다시 시도하세요.")
                .setPositiveButton("확인", null).show()
            return@launch
        }
        val inboxName = folderList.firstOrNull { Regex("""^받은\s*(메일|편지)함$""").matches(it.first) }?.first
        val current = prefs.folders.toSet()
        val names = folderList.map { it.first }.toTypedArray()
        val checked = BooleanArray(names.size) { i ->
            if (names[i] == inboxName) prefs.inboxAlerts
            else names[i] in current || current.any { c -> names[i].endsWith(" $c") || names[i] == c }
        }
        val labels = folderList.map { (n, c) -> if (c > 0) "$n  ($c)" else n }.toTypedArray()
        AlertDialog.Builder(this@MainActivity)
            .setTitle("새 메일 알림을 받을 메일함")
            .setMultiChoiceItems(labels, checked) { _, i, v -> checked[i] = v }
            .setPositiveButton("저장") { _, _ ->
                prefs.inboxAlerts = inboxName == null || checked[names.indexOf(inboxName)]
                prefs.folders = names.indices.filter { checked[it] && names[it] != inboxName }.map { names[it] }
                refreshUi()
            }
            .setNegativeButton("취소", null).show()
    }

    /** 화면에서 '안읽은 메일 수' 후보를 찾아 직접 고른다(자동으로 못 잡을 때). */
    private fun findCriteria() = scope.launch {
        val page = snapshot()
        val cands = page?.let { MailAnalyzer.findCandidates(it) }.orEmpty()
        if (cands.isEmpty()) {
            AlertDialog.Builder(this@MainActivity).setMessage("안읽은 메일 수로 보이는 숫자를 찾지 못했습니다. [웹메일] 탭에서 받은메일함 화면을 띄운 뒤 다시 시도하세요.")
                .setPositiveButton("확인", null).show()
            return@launch
        }
        val labels = cands.map { "${it.count}통 ← ${it.label}" }.toTypedArray()
        AlertDialog.Builder(this@MainActivity)
            .setTitle("받은메일함 안읽은 수는 어느 것인가요?")
            .setItems(labels) { _, i ->
                val c = cands[i]
                prefs.countRegex = c.pattern
                prefs.countIndex = c.index
                prefs.refreshFramePath = c.framePath
                prefs.refreshFrameUrl = c.frameUrl
                prefs.lastCount = -1
                checkNow()
            }
            .setNegativeButton("취소", null).show()
    }

    /**
     * 읽기 진단: 앱이 웹메일 화면을 어떻게 보고 있는지(구조만, 보낸 사람·제목은 가림) 보여 주고 복사할 수 있게 한다.
     * 홈 목록이 비거나 메일함·메일이 열리지 않을 때 원인을 찾는 데 쓴다.
     */
    private fun showDiagnosis() = scope.launch {
        subtitle.text = "읽기 진단 중…"
        val report = runCatching { Diagnose.report(this@MainActivity) }.getOrElse { "진단 중 오류: ${it.message ?: it.javaClass.simpleName}" }
        refreshUi()
        val view = TextView(this@MainActivity).apply {
            text = report
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f)
            typeface = Typeface.MONOSPACE
            setTextColor(TEXT)
            setTextIsSelectable(true)
            setPadding(dp(16), dp(8), dp(16), dp(8))
        }
        AlertDialog.Builder(this@MainActivity)
            .setTitle("읽기 진단")
            .setView(android.widget.ScrollView(this@MainActivity).apply { addView(view) })
            .setPositiveButton("복사") { _, _ ->
                getSystemService(android.content.ClipboardManager::class.java)
                    .setPrimaryClip(android.content.ClipData.newPlainText("읽기 진단", report))
                toast("복사했습니다. 대화창에 붙여 넣어 보내 주세요.")
            }
            .setNegativeButton("닫기", null).show()
    }

    /**
     * 끊김 기록: 앱을 열지 않은 동안 확인이 언제·왜 멈췄는지와 휴대폰의 배터리 설정 상태를 보여 주고 복사할 수 있게 한다.
     * 메일 내용은 들어 있지 않으며, 사용자가 직접 복사할 때만 앱 밖으로 나간다.
     */
    private fun showBackgroundLog() {
        val report = runCatching { Background.report(this) }.getOrElse { "기록을 읽는 중 오류: ${it.javaClass.simpleName}" }
        val view = TextView(this).apply {
            text = report
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f)
            typeface = Typeface.MONOSPACE
            setTextColor(TEXT)
            setTextIsSelectable(true)
            setPadding(dp(16), dp(8), dp(16), dp(8))
        }
        AlertDialog.Builder(this)
            .setTitle("끊김 기록")
            .setView(android.widget.ScrollView(this).apply { addView(view) })
            .setPositiveButton("복사") { _, _ ->
                getSystemService(android.content.ClipboardManager::class.java)
                    .setPrimaryClip(android.content.ClipData.newPlainText("끊김 기록", report))
                toast("복사했습니다. 대화창에 붙여 넣어 보내 주세요.")
            }
            .setNegativeButton("닫기", null).show()
    }

    private fun logoutAndExit() {
        subtitle.text = "로그아웃 중…"
        val svc = MailService.instance
        if (svc == null) { finishAndRemoveTask(); return }
        svc.launch {
            svc.logoutAndStop()
            finishAndRemoveTask()
        }
    }
}
