package app.webmailnotifier

import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.net.Uri
import android.text.SpannableString
import android.text.Spanned
import android.text.TextUtils
import android.text.style.ForegroundColorSpan
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import app.webmailnotifier.core.MailList
import app.webmailnotifier.core.ReaderPage
import java.io.ByteArrayInputStream

/**
 * 앱 읽기 화면: 홈 목록·알림에서 누른 메일의 보낸 사람·제목·본문을 앱 화면으로 보여 준다.
 *
 * 본문은 웹메일 화면에서 읽어 온 것을 메모리에서만 다룬다. 저장하지 않고 밖으로 보내지 않으며, 화면을 닫으면 버린다.
 * 본문을 그리는 WebView 는 스크립트를 실행하지 않고, 웹메일 서버(https)에 있는 그림 말고는 아무것도 받아 오지 않는다
 * (웹메일 화면에서 메일을 열 때와 같은 그림이다). 본문 안의 링크는 바로 열지 않고, 바깥 사이트면 브라우저로 열지 물어본다.
 * 답장·전달은 웹메일의 쓰기 화면으로 넘긴다(쓰기·보내기는 사용자가 직접).
 */
class ReadPane(
    private val a: Activity,
    private val prefs: Prefs,
    private val onClose: () -> Unit,
    private val onAction: (String) -> Unit,
) {
    companion object {
        const val REPLY = "답장"
        const val FORWARD = "전달"
        const val ON_WEB = "check"

        private const val NAVY = 0xFF1F3864.toInt()
        private const val ACCENT = 0xFF0070C0.toInt()
        private const val TEXT = 0xFF1B2330.toInt()
        private const val TEXT_SUB = 0xFF5B6675.toInt()
        private const val TEXT_FAINT = 0xFF8A94A3.toInt()
        private const val CHIP = 0xFFE8EEF8.toInt()
        private const val LINE = 0xFFE3E7EE.toInt()
        private const val WHITE = 0xFFFFFFFF.toInt()
        private const val ZOOM_STEP = 10
        private const val ZOOM_MIN = 70
        private const val ZOOM_MAX = 200
    }

    val view: LinearLayout
    private val folder: TextView
    private val subject: TextView
    private val avatar: TextView
    private val from: TextView
    private val address: TextView
    private val date: TextView
    private val to: TextView
    private val cc: TextView
    private val loading: LinearLayout
    private val bodyBox: FrameLayout
    private val actions = ArrayList<TextView>()
    private var web: WebView? = null
    private var host = ""

    private fun dp(v: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), a.resources.displayMetrics).toInt()

    private fun label(sp: Float, color: Int, bold: Boolean = false) = TextView(a).apply {
        setTextSize(TypedValue.COMPLEX_UNIT_SP, sp)
        setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
    }

    private fun round(color: Int, radiusDp: Int, strokeColor: Int? = null) = GradientDrawable().apply {
        setColor(color)
        cornerRadius = dp(radiusDp).toFloat()
        if (strokeColor != null) setStroke(dp(1), strokeColor)
    }

    /** 누르면 물결이 번지는 바탕(둥근 모서리 안에서만). */
    private fun pressable(shape: GradientDrawable): Drawable =
        RippleDrawable(ColorStateList.valueOf(0x331F3864), shape, round(WHITE, 10))

    private fun line() = View(a).apply { setBackgroundColor(LINE) }

    init {
        view = LinearLayout(a).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(WHITE)
            isClickable = true            // 아래에 깔린 홈 목록·웹메일 화면으로 터치가 새지 않게
            visibility = View.GONE
        }

        // ── 위 줄: ‹ 목록 · 메일함 이름 · 글자 크기 ──
        val top = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(4), dp(4), dp(12), dp(4)) }
        top.addView(label(15f, ACCENT, bold = true).apply {
            text = "‹ 목록"
            contentDescription = "목록으로 돌아가기"
            gravity = Gravity.CENTER
            setPadding(dp(12), 0, dp(12), 0)
            minHeight = dp(40)
            background = pressable(round(WHITE, 10))
            isClickable = true
            setOnClickListener { onClose() }
        })
        folder = label(12f, NAVY, bold = true).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            setPadding(dp(10), dp(3), dp(10), dp(3))
            background = round(CHIP, 12)
        }
        top.addView(folder, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginStart = dp(2) })
        top.addView(View(a), LinearLayout.LayoutParams(0, 1, 1f))
        fun zoomButton(text: String, description: String, step: Int) = label(12.5f, NAVY, bold = true).apply {
            this.text = text
            contentDescription = description
            gravity = Gravity.CENTER
            minWidth = dp(42)
            minHeight = dp(32)
            background = pressable(round(WHITE, 8, 0xFFC9D3E3.toInt()))
            isClickable = true
            setOnClickListener { changeZoom(step) }
        }
        top.addView(zoomButton("가−", "본문 글자 작게", -ZOOM_STEP), LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = dp(6) })
        top.addView(zoomButton("가＋", "본문 글자 크게", ZOOM_STEP))
        view.addView(top)
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))

        // ── 머리 부분: 제목 / (얼굴 동그라미) 보낸 사람·주소 · 날짜 / 받는 사람 · 참조 ──
        val head = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), dp(12)) }
        subject = label(18f, TEXT, bold = true).apply { maxLines = 4; ellipsize = TextUtils.TruncateAt.END; setLineSpacing(dp(2).toFloat(), 1f) }
        head.addView(subject)
        val who = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(0, dp(12), 0, 0) }
        avatar = label(16f, NAVY, bold = true).apply {
            gravity = Gravity.CENTER
            background = GradientDrawable().apply { shape = GradientDrawable.OVAL; setColor(CHIP) }
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }
        who.addView(avatar, LinearLayout.LayoutParams(dp(38), dp(38)).apply { marginEnd = dp(10) })
        val names = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL }
        val nameRow = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        from = label(15f, TEXT, bold = true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        nameRow.addView(from, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        date = label(12f, TEXT_FAINT).apply { maxLines = 1; setPadding(dp(8), 0, 0, 0) }
        nameRow.addView(date)
        names.addView(nameRow)
        address = label(12.5f, TEXT_SUB).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.MIDDLE; setPadding(0, dp(1), 0, 0) }
        names.addView(address)
        who.addView(names, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        head.addView(who)
        fun fold() = label(12.5f, TEXT_SUB).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            setPadding(dp(48), dp(6), 0, 0)
            visibility = View.GONE
            setOnClickListener { maxLines = if (maxLines == 1) 30 else 1 }      // 누르면 전체를 펼치고, 다시 누르면 접는다
        }
        to = fold(); cc = fold()
        cc.setPadding(dp(48), dp(2), 0, 0)
        head.addView(to); head.addView(cc)
        view.addView(head)
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))

        // ── 본문 ──
        bodyBox = FrameLayout(a).apply { setBackgroundColor(WHITE) }
        loading = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER_HORIZONTAL; setPadding(dp(24), dp(24), dp(24), dp(24)) }
        loading.addView(ProgressBar(a).apply { isIndeterminate = true; indeterminateTintList = ColorStateList.valueOf(ACCENT) }, LinearLayout.LayoutParams(dp(30), dp(30)))
        loading.addView(label(13.5f, TEXT_SUB).apply { text = "본문을 불러오는 중…"; gravity = Gravity.CENTER; setPadding(0, dp(10), 0, 0) })
        bodyBox.addView(loading, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER))
        view.addView(bodyBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        // ── 아래 줄: [답장](채운 단추) [전달](테두리 단추) 웹메일에서 보기(글자 단추) ──
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))
        val bottom = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(12), dp(8), dp(8), dp(8)) }
        fun action(text: String, kind: String, weight: Float, color: Int, shape: GradientDrawable) {
            val t = label(14f, color, bold = true).apply {
                this.text = text
                gravity = Gravity.CENTER
                maxLines = 1
                minHeight = dp(44)
                background = pressable(shape)
                isClickable = true
                setOnClickListener { onAction(kind) }
            }
            bottom.addView(t, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, weight).apply { marginEnd = dp(8) })
            actions.add(t)
        }
        action("답장", REPLY, 1f, WHITE, round(NAVY, 10))
        action("전달", FORWARD, 1f, NAVY, round(WHITE, 10, NAVY))
        action("웹메일에서 보기", ON_WEB, 1.5f, ACCENT, round(WHITE, 10))
        view.addView(bottom)
    }

    val shown: Boolean get() = view.visibility == View.VISIBLE

    /** 보낸 사람을 이름·주소로 나눠 보여 준다("이름 <주소|나라>" → 이름 / 주소). */
    private fun putSender(sender: String) {
        val name = MailList.nameOnly(sender)
        val addr = MailList.addressOnly(sender)
        from.text = name
        avatar.text = name.trim().take(1).uppercase()
        address.text = addr
        address.visibility = if (addr.isEmpty() || addr.equals(name, ignoreCase = true)) View.GONE else View.VISIBLE
    }

    /** "받는 사람  값" 한 줄(이름표는 옅게). 값이 없으면 줄을 숨긴다. */
    private fun putLine(t: TextView, name: String, value: String) {
        t.text = SpannableString("$name  $value").apply { setSpan(ForegroundColorSpan(TEXT_FAINT), 0, name.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE) }
        t.visibility = if (value.isBlank()) View.GONE else View.VISIBLE
        t.maxLines = 1
    }

    /** 목록에서 누른 줄의 정보로 먼저 화면을 띄우고, 본문은 불러오는 중으로 둔다. */
    fun showLoading(folderName: String, subjectText: String, sender: String, dateText: String) {
        dropWeb()
        folder.text = folderName
        subject.text = subjectText
        putSender(sender)
        date.text = dateText
        putLine(to, "받는 사람", "")
        putLine(cc, "참조", "")
        loading.visibility = View.VISIBLE
        setBusy(false)
        view.visibility = View.VISIBLE
    }

    /** 읽어 온 본문을 보여 준다. */
    @SuppressLint("SetJavaScriptEnabled")
    fun showBody(c: MailContent) {
        dropWeb()
        if (c.from.isNotBlank()) putSender(c.from)
        putLine(to, "받는 사람", c.to)
        putLine(cc, "참조", c.cc)
        host = ReaderPage.hostOf(c.base)
        val base = if (host.isEmpty()) null else "https://$host/"
        val w = WebView(a)
        w.settings.apply {
            javaScriptEnabled = false                 // 본문 화면은 스크립트를 실행하지 않는다
            domStorageEnabled = false
            allowFileAccess = false
            allowContentAccess = false
            cacheMode = WebSettings.LOAD_NO_CACHE
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setGeolocationEnabled(false)
            setSupportMultipleWindows(false)
            setSupportZoom(true)
            builtInZoomControls = true                // 두 손가락으로 확대·축소
            displayZoomControls = false
            useWideViewPort = true
            loadWithOverviewMode = false
            textZoom = prefs.readTextZoom.coerceIn(ZOOM_MIN, ZOOM_MAX)
            WebHolder.peek()?.settings?.userAgentString?.let { userAgentString = it }   // 그림을 받을 때 웹메일 화면과 같은 브라우저로 보이게
        }
        w.setBackgroundColor(WHITE)
        w.webViewClient = object : WebViewClient() {
            // 받아 오는 것은 웹메일 서버(https)의 그림(GET)뿐. 그 밖의 요청은 빈 응답으로 막는다(문서 규칙 CSP 와 이중)
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                val url = request.url.toString()
                if (request.isForMainFrame) {
                    if (url.startsWith("data:") || url == "about:blank" || url == base) return null    // 이 화면에 넣어 준 본문 자신
                } else if (request.method.equals("GET", ignoreCase = true) && ReaderPage.allowed(url, host)) return null
                return WebResourceResponse("text/plain", "utf-8", ByteArrayInputStream(ByteArray(0)))
            }

            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                openLink(request.url.toString())
                return true                            // 이 화면 안에서는 어디로도 넘어가지 않는다
            }
        }
        bodyBox.addView(w, 0, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        w.loadDataWithBaseURL(base, ReaderPage.wrap(c.html, host, c.cut), "text/html", "UTF-8", null)
        web = w
        loading.visibility = View.GONE
    }

    /** 답장·전달로 넘기는 동안 버튼을 잠시 막는다. */
    fun setBusy(busy: Boolean) {
        actions.forEach { it.isEnabled = !busy; it.alpha = if (busy) 0.4f else 1f }
    }

    /** 화면을 닫고 본문을 버린다. */
    fun hide() {
        view.visibility = View.GONE
        dropWeb()
        subject.text = ""; from.text = ""; avatar.text = ""; address.text = ""; date.text = ""; to.text = ""; cc.text = ""
    }

    private fun dropWeb() {
        val w = web ?: return
        web = null
        bodyBox.removeView(w)
        runCatching {
            w.stopLoading()
            w.loadUrl("about:blank")
            w.clearHistory()
            w.destroy()
        }
    }

    private fun changeZoom(step: Int) {
        val z = (prefs.readTextZoom + step).coerceIn(ZOOM_MIN, ZOOM_MAX)
        prefs.readTextZoom = z
        web?.settings?.textZoom = z
    }

    private fun toast(msg: String) = Toast.makeText(a, msg, Toast.LENGTH_LONG).show()

    private fun openLink(url: String) {
        when (ReaderPage.linkKind(url, host)) {
            ReaderPage.Link.External -> AlertDialog.Builder(a)
                .setMessage("이 링크를 휴대폰 브라우저로 엽니다.\n\n" + (if (url.length > 300) url.take(300) + "…" else url))
                .setPositiveButton("열기") { _, _ ->
                    runCatching { a.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addCategory(Intent.CATEGORY_BROWSABLE)) }
                        .onFailure { toast("이 링크를 열 수 있는 앱이 없습니다.") }
                }
                .setNegativeButton("취소", null)
                .show()
            ReaderPage.Link.Webmail -> toast("첨부파일과 웹메일 안의 링크는 아래 [웹메일에서 보기]에서 열어 주세요.")
            ReaderPage.Link.Other -> toast("이 링크는 아래 [웹메일에서 보기]에서 열어 주세요.")
        }
    }
}
