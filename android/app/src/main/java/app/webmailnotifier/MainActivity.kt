package app.webmailnotifier

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.view.View
import android.view.WindowInsets
import android.webkit.WebChromeClient
import android.widget.Button
import android.widget.FrameLayout
import android.widget.PopupMenu
import android.widget.TextView
import app.webmailnotifier.core.CheckStatus
import app.webmailnotifier.core.MailAnalyzer
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/**
 * 웹메일 화면. 로그인은 항상 사용자가 직접 한다(아이디·비밀번호·OTP 저장 안 함).
 * 화면을 닫아도(뒤로 가기) 웹메일은 로그인 상태로 남아 백그라운드 확인이 계속된다.
 */
class MainActivity : Activity() {
    private val scope = MainScope()
    private lateinit var prefs: Prefs
    private lateinit var status: TextView

    companion object {
        private const val REQ_FILE = 11
        private const val REQ_NOTIFY = 12
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        prefs = Prefs(this)
        status = findViewById(R.id.status)
        applyInsets(findViewById(R.id.root))

        Notifications.createChannels(this)
        val fresh = !WebHolder.exists()
        WebHolder.attach(this, findViewById<FrameLayout>(R.id.webContainer))
        if (fresh || WebHolder.peek()?.url.isNullOrEmpty()) WebHolder.loadHome(this)
        MailService.start(this)

        WebHolder.fileChooserLauncher = { params -> launchFileChooser(params) }
        findViewById<Button>(R.id.btnCheck).setOnClickListener { checkNow() }
        findViewById<Button>(R.id.btnMenu).setOnClickListener { showMenu(it) }

        askPermissions()
    }

    override fun onResume() {
        super.onResume()
        WebHolder.activityResumed = true
        MailService.instance?.onStatusChanged = { runOnUiThread { refreshStatus() } }
        refreshStatus()
    }

    override fun onPause() {
        WebHolder.activityResumed = false
        super.onPause()
    }

    override fun onDestroy() {
        MailService.instance?.onStatusChanged = null
        WebHolder.fileChooserLauncher = null
        WebHolder.detach(this)
        scope.cancel()
        super.onDestroy()
    }

    /** 뒤로 가기: 웹메일 최상위 화면을 벗어나면 강제 로그아웃되므로, 페이지를 뒤로 넘기지 않고 앱만 내린다. */
    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        moveTaskToBack(true)
    }

    private fun applyInsets(root: View) {
        root.setOnApplyWindowInsetsListener { v, insets ->
            if (Build.VERSION.SDK_INT >= 30) {
                val bars = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.ime() or WindowInsets.Type.displayCutout())
                v.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            } else {
                @Suppress("DEPRECATION")
                v.setPadding(insets.systemWindowInsetLeft, insets.systemWindowInsetTop, insets.systemWindowInsetRight, insets.systemWindowInsetBottom)
            }
            insets
        }
    }

    private fun refreshStatus() {
        status.text = MailService.instance?.statusText() ?: getString(R.string.starting)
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

    // ───────────────────────── 첨부 파일 선택 ─────────────────────────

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
        m.menu.add(0, 3, 2, "설정")
        m.menu.add(0, 4, 3, "웹메일 처음 화면으로")
        m.menu.add(0, 5, 4, "로그아웃 후 종료")
        m.setOnMenuItemClickListener {
            when (it.itemId) {
                1 -> pickFolders()
                2 -> findCriteria()
                3 -> startActivity(Intent(this, SettingsActivity::class.java))
                4 -> confirm("웹메일 처음 화면으로 갈까요?\n공단 웹메일은 이 경우 로그아웃될 수 있습니다.") { WebHolder.loadHome(this) }
                5 -> confirm("웹메일에서 로그아웃하고 알림을 끝낼까요?") { logoutAndExit() }
            }
            true
        }
        m.show()
    }

    private fun confirm(msg: String, ok: () -> Unit) {
        AlertDialog.Builder(this).setMessage(msg).setPositiveButton("확인") { _, _ -> ok() }.setNegativeButton("취소", null).show()
    }

    private fun checkNow() {
        val svc = MailService.instance ?: run { MailService.start(this); return }
        status.text = "새 메일 확인 중…"
        scope.launch {
            val r = svc.runCheck(manual = true)
            refreshStatus()
            if (r == null) return@launch
            val folders = prefs.folderCounts.let { fc ->
                prefs.folders.joinToString("") { f -> "\n· $f: " + (fc[f]?.takeIf { it >= 0 }?.let { "${it}통" } ?: "확인 안 됨") }
            }
            AlertDialog.Builder(this@MainActivity)
                .setTitle("확인 결과")
                .setMessage(r.message + folders + if (r.status == CheckStatus.NotFound) "\n\n받은메일함 화면에서 메뉴 → [알림 기준 다시 찾기]를 실행하세요." else "")
                .setPositiveButton("확인", null).show()
        }
    }

    private suspend fun snapshot() = runCatching { MailAnalyzer.parseScriptResult(WebHolder.eval(Js.get(this, "extract"))) }.getOrNull()

    /** 웹메일 왼쪽 메일함 목록을 체크박스로 보여 주고, 새 메일 알림을 받을 메일함을 고른다. */
    private fun pickFolders() = scope.launch {
        val page = snapshot()
        val list = page?.let { MailAnalyzer.listFolders(it) }.orEmpty()
        if (list.isEmpty()) {
            AlertDialog.Builder(this@MainActivity).setMessage("메일함 목록을 찾지 못했습니다. 로그인 후 웹메일 첫 화면(메일함 목록이 보이는 화면)에서 다시 시도하세요.")
                .setPositiveButton("확인", null).show()
            return@launch
        }
        val inboxName = list.firstOrNull { Regex("""^받은\s*(메일|편지)함$""").matches(it.first) }?.first
        val current = prefs.folders.toSet()
        val names = list.map { it.first }.toTypedArray()
        val checked = BooleanArray(names.size) { i ->
            if (names[i] == inboxName) prefs.inboxAlerts
            else names[i] in current || current.any { c -> names[i].endsWith(" $c") || names[i] == c }
        }
        val labels = list.map { (n, c) -> if (c > 0) "$n  ($c)" else n }.toTypedArray()
        AlertDialog.Builder(this@MainActivity)
            .setTitle("새 메일 알림을 받을 메일함")
            .setMultiChoiceItems(labels, checked) { _, i, v -> checked[i] = v }
            .setPositiveButton("저장") { _, _ ->
                prefs.inboxAlerts = inboxName == null || checked[names.indexOf(inboxName)]
                prefs.folders = names.indices.filter { checked[it] && names[it] != inboxName }.map { names[it] }
                refreshStatus()
            }
            .setNegativeButton("취소", null).show()
    }

    /** 화면에서 '안읽은 메일 수' 후보를 찾아 직접 고른다(자동으로 못 잡을 때). */
    private fun findCriteria() = scope.launch {
        val page = snapshot()
        val cands = page?.let { MailAnalyzer.findCandidates(it) }.orEmpty()
        if (cands.isEmpty()) {
            AlertDialog.Builder(this@MainActivity).setMessage("안읽은 메일 수로 보이는 숫자를 찾지 못했습니다. 받은메일함 화면에서 다시 시도하세요.")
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

    private fun logoutAndExit() {
        status.text = "로그아웃 중…"
        val svc = MailService.instance
        if (svc == null) { finishAndRemoveTask(); return }
        svc.launch {
            svc.logoutAndStop()
            finishAndRemoveTask()
        }
    }
}
