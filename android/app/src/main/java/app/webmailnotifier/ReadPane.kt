package app.webmailnotifier

import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.text.TextUtils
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
import android.widget.TextView
import android.widget.Toast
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
        private const val LINE = 0xFFE3E7EE.toInt()
        private const val WHITE = 0xFFFFFFFF.toInt()
        private const val ZOOM_STEP = 10
        private const val ZOOM_MIN = 70
        private const val ZOOM_MAX = 200
    }

    val view: LinearLayout
    private val folder: TextView
    private val subject: TextView
    private val from: TextView
    private val date: TextView
    private val to: TextView
    private val cc: TextView
    private val status: TextView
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

    private fun ripple(): android.graphics.drawable.Drawable? {
        val tv = TypedValue()
        if (!a.theme.resolveAttribute(android.R.attr.selectableItemBackground, tv, true) || tv.resourceId == 0) return null
        return runCatching { a.getDrawable(tv.resourceId) }.getOrNull()
    }

    private fun line() = View(a).apply { setBackgroundColor(LINE) }

    init {
        view = LinearLayout(a).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(WHITE)
            isClickable = true            // 아래에 깔린 홈 목록·웹메일 화면으로 터치가 새지 않게
            visibility = View.GONE
        }

        // ── 위 줄: ‹ 목록 · 메일함 이름 · 글자 크기 ──
        val top = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(2), 0, dp(8), 0) }
        top.addView(label(15f, ACCENT, bold = true).apply {
            text = "‹ 목록"
            contentDescription = "목록으로 돌아가기"
            gravity = Gravity.CENTER
            setPadding(dp(14), 0, dp(14), 0)
            minHeight = dp(46)
            background = ripple()
            isClickable = true
            setOnClickListener { onClose() }
        })
        folder = label(13f, TEXT_SUB).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        top.addView(folder, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        fun zoomButton(text: String, description: String, step: Int) = label(13f, NAVY, bold = true).apply {
            this.text = text
            contentDescription = description
            gravity = Gravity.CENTER
            minWidth = dp(44)
            minHeight = dp(36)
            background = GradientDrawable().apply { setColor(WHITE); cornerRadius = dp(8).toFloat(); setStroke(dp(1), 0xFFC9D3E3.toInt()) }
            isClickable = true
            setOnClickListener { changeZoom(step) }
        }
        top.addView(zoomButton("가−", "본문 글자 작게", -ZOOM_STEP), LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = dp(6) })
        top.addView(zoomButton("가＋", "본문 글자 크게", ZOOM_STEP))
        view.addView(top)
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))

        // ── 머리 부분: 제목 · 보낸 사람 · 날짜 · 받는 사람 · 참조 ──
        val head = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(12), dp(16), dp(10)) }
        subject = label(17f, TEXT, bold = true).apply { maxLines = 4; ellipsize = TextUtils.TruncateAt.END }
        head.addView(subject)
        val who = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.TOP; setPadding(0, dp(8), 0, 0) }
        from = label(14f, TEXT).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.END }
        who.addView(from, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        date = label(12f, TEXT_SUB).apply { maxLines = 1; setPadding(dp(10), dp(2), 0, 0) }
        who.addView(date)
        head.addView(who)
        fun fold() = label(12f, TEXT_SUB).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            setPadding(0, dp(4), 0, 0)
            visibility = View.GONE
            setOnClickListener { maxLines = if (maxLines == 1) 30 else 1 }      // 누르면 전체를 펼치고, 다시 누르면 접는다
        }
        to = fold(); cc = fold()
        head.addView(to); head.addView(cc)
        view.addView(head)
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))

        // ── 본문 ──
        bodyBox = FrameLayout(a).apply { setBackgroundColor(WHITE) }
        status = label(14f, TEXT_SUB).apply { gravity = Gravity.CENTER; setPadding(dp(24), dp(24), dp(24), dp(24)) }
        bodyBox.addView(status, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER))
        view.addView(bodyBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        // ── 아래 줄: 답장 · 전달 · 웹메일에서 보기 ──
        view.addView(line(), ViewGroup.LayoutParams.MATCH_PARENT, dp(1))
        val bottom = LinearLayout(a).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        fun action(text: String, kind: String, weight: Float) {
            val t = label(14f, NAVY, bold = true).apply {
                this.text = text
                gravity = Gravity.CENTER
                maxLines = 1
                minHeight = dp(50)
                background = ripple()
                isClickable = true
                setOnClickListener { onAction(kind) }
            }
            if (actions.isNotEmpty()) bottom.addView(line(), dp(1), dp(22))
            bottom.addView(t, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, weight))
            actions.add(t)
        }
        action("답장", REPLY, 1f)
        action("전달", FORWARD, 1f)
        action("웹메일에서 보기", ON_WEB, 1.6f)
        view.addView(bottom)
    }

    val shown: Boolean get() = view.visibility == View.VISIBLE

    /** 목록에서 누른 줄의 정보로 먼저 화면을 띄우고, 본문은 불러오는 중으로 둔다. */
    fun showLoading(folderName: String, subjectText: String, sender: String, dateText: String) {
        dropWeb()
        folder.text = folderName
        subject.text = subjectText
        from.text = sender
        date.text = dateText
        to.visibility = View.GONE; to.maxLines = 1
        cc.visibility = View.GONE; cc.maxLines = 1
        status.text = "본문을 불러오는 중…"
        status.visibility = View.VISIBLE
        setBusy(false)
        view.visibility = View.VISIBLE
    }

    /** 읽어 온 본문을 보여 준다. */
    @SuppressLint("SetJavaScriptEnabled")
    fun showBody(c: MailContent) {
        dropWeb()
        if (c.from.isNotBlank()) from.text = c.from
        fun put(t: TextView, name: String, value: String) {
            t.text = "$name  $value"
            t.visibility = if (value.isBlank()) View.GONE else View.VISIBLE
        }
        put(to, "받는 사람", c.to)
        put(cc, "참조", c.cc)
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
        status.visibility = View.GONE
    }

    /** 답장·전달로 넘기는 동안 버튼을 잠시 막는다. */
    fun setBusy(busy: Boolean) {
        actions.forEach { it.isEnabled = !busy; it.alpha = if (busy) 0.4f else 1f }
    }

    /** 화면을 닫고 본문을 버린다. */
    fun hide() {
        view.visibility = View.GONE
        dropWeb()
        subject.text = ""; from.text = ""; date.text = ""; to.text = ""; cc.text = ""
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
