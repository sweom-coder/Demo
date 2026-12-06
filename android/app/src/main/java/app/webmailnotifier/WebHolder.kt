package app.webmailnotifier

import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.app.Dialog
import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.content.MutableContextWrapper
import android.graphics.Bitmap
import android.net.Uri
import android.os.Environment
import android.os.Message
import android.view.View
import android.view.ViewGroup
import android.webkit.CookieManager
import android.webkit.JsResult
import android.webkit.MimeTypeMap
import android.webkit.RenderProcessGoneDetail
import android.webkit.URLUtil
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Toast
import app.webmailnotifier.core.FileNames
import app.webmailnotifier.core.Rules
import kotlinx.coroutines.suspendCancellableCoroutine
import java.lang.ref.WeakReference
import kotlin.coroutines.resume

/**
 * 로그인한 웹메일 화면(WebView) 하나를 앱 전체에서 공유한다.
 * 화면(MainActivity)이 닫혀도 WebView 는 살아 있어 로그인 상태가 유지되고, 백그라운드 서비스가 이 WebView 로 확인한다.
 * 공단 웹메일은 최상위 페이지를 벗어나면 강제 로그아웃되므로, 최상위 페이지는 사용자가 직접 이동할 때 말고는 건드리지 않는다.
 */
@SuppressLint("StaticFieldLeak")
object WebHolder {
    private var web: WebView? = null
    private var ctxWrapper: MutableContextWrapper? = null
    private var activityRef: WeakReference<Activity>? = null

    /** 화면이 사용자 눈앞에 있는지(메일 작성 중일 수 있으므로 자동 새로고침을 피함). */
    @Volatile var activityResumed = false
    /** 앱 화면에서 [웹메일] 탭이 보이는 중인지(홈 목록 화면이면 false). */
    @Volatile var webTabVisible = false
    /** 열려 있는 웹메일 팝업 창(메일 쓰기 등) 수. */
    @Volatile var openPopups = 0
    /** 사용자가 웹메일 화면(탭이나 팝업)을 보고 있는지 — 이때는 자동으로 새로고침하거나 누르지 않는다. */
    val userOnWeb: Boolean get() = activityResumed && (webTabVisible || openPopups > 0)
    /** 사용자가 웹메일 화면을 마지막으로 보던 시각(들어갈 때·나올 때 찍는다). 그 뒤로는 화면이 그대로라고 볼 수 있다. */
    @Volatile var lastWebUseAt = 0L
    fun markWebUse() { lastWebUseAt = System.currentTimeMillis() }
    @Volatile var loggingOut = false
    @Volatile var topNavFailed = false
    @Volatile var lastPageFinishedAt = 0L

    /** 페이지 로드가 끝날 때(로그인 감지용). */
    var onPageFinished: (() -> Unit)? = null
    /** 렌더러가 죽어 WebView 를 버렸을 때(로그인 세션 끊김). */
    var onWebViewLost: (() -> Unit)? = null

    /** 파일 선택(첨부) 요청 — MainActivity 가 처리. */
    var pendingFileCallback: ValueCallback<Array<Uri>>? = null
    var fileChooserLauncher: ((WebChromeClient.FileChooserParams) -> Boolean)? = null

    val activity: Activity? get() = activityRef?.get()?.takeIf { !it.isFinishing && !it.isDestroyed }

    fun exists() = web != null

    fun get(context: Context): WebView {
        web?.let { return it }
        val wrapper = MutableContextWrapper(context.applicationContext)
        ctxWrapper = wrapper
        val w = WebView(wrapper)
        configure(w, Prefs(context))
        // 로그인 화면에서 입력한 아이디·비밀번호를 앱이 받는 통로(받기만 하고 내주지 않는다). 팝업 창에는 달지 않는다.
        w.addJavascriptInterface(LoginBridge, "WnLogin")
        web = w
        return w
    }

    fun peek(): WebView? = web

    /** 화면에 붙이기. 붙어 있는 동안 JS 대화상자·팝업이 그 화면 위에 뜬다. */
    fun attach(activity: Activity, container: ViewGroup) {
        val w = get(activity)
        ctxWrapper?.baseContext = activity
        activityRef = WeakReference(activity)
        (w.parent as? ViewGroup)?.removeView(w)
        container.addView(w, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
    }

    /** 화면에서 떼기. WebView 는 앱 컨텍스트로 옮겨 계속 살아 있다. */
    fun detach(activity: Activity) {
        if (activityRef?.get() !== activity) return
        val w = web ?: return
        val width = w.width
        val height = w.height
        (w.parent as? ViewGroup)?.removeView(w)
        ctxWrapper?.baseContext = activity.applicationContext
        activityRef = null
        // 화면 밖에서도 같은 크기로 배치를 유지(메일함 목록 글자를 계속 읽을 수 있게)
        if (width > 0 && height > 0) {
            w.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
            w.layout(0, 0, width, height)
        }
    }

    /** 화면에 한 번도 붙지 않은 WebView(서비스가 혼자 만든 경우)에 크기를 준다. */
    fun ensureLaidOut(width: Int = 1080, height: Int = 2000) {
        val w = web ?: return
        if (w.parent != null || w.width > 0) return
        w.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
        w.layout(0, 0, width, height)
    }

    /** WebView 를 완전히 버린다(로그아웃 후 종료). */
    fun destroy() {
        val w = web ?: return
        (w.parent as? ViewGroup)?.removeView(w)
        w.stopLoading()
        w.loadUrl("about:blank")
        w.destroy()
        web = null
    }

    suspend fun eval(js: String): String? {
        val w = web ?: return null
        return suspendCancellableCoroutine { cont ->
            try {
                w.evaluateJavascript(js) { r -> if (cont.isActive) cont.resume(r) }
            } catch (e: Exception) {
                if (cont.isActive) cont.resume(null)
            }
        }
    }

    fun loadHome(context: Context) {
        val p = Prefs(context)
        get(context).loadUrl(p.homeUrl)
    }

    fun desktopUserAgent(defaultUa: String): String {
        val chrome = Regex("""Chrome/[\d.]+""").find(defaultUa)?.value ?: "Chrome/130.0.0.0"
        return "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) $chrome Safari/537.36"
    }

    @SuppressLint("SetJavaScriptEnabled")
    fun configure(w: WebView, prefs: Prefs) {
        val s = w.settings
        s.javaScriptEnabled = true
        s.domStorageEnabled = true
        s.javaScriptCanOpenWindowsAutomatically = true
        s.setSupportMultipleWindows(true)
        s.builtInZoomControls = true
        s.displayZoomControls = false
        s.setSupportZoom(true)
        s.allowFileAccess = false
        s.allowContentAccess = false
        s.mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
        @Suppress("DEPRECATION")
        s.saveFormData = false
        s.textZoom = prefs.textZoom.coerceIn(WebTools.TEXT_MIN, WebTools.TEXT_MAX)
        if (prefs.desktopMode) {
            s.userAgentString = desktopUserAgent(WebSettings.getDefaultUserAgent(w.context))
            s.useWideViewPort = true
            s.loadWithOverviewMode = true
        }
        // 휴대폰의 비밀번호 관리자·자동완성(구글·삼성 계정 등 앱 밖)에는 아이디/비밀번호가 저장되지 않도록
        w.importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
        w.setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_IMPORTANT, false)
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(w, true)
        WebView.setWebContentsDebuggingEnabled(false)

        w.webViewClient = MainClient(prefs)
        w.webChromeClient = Chrome(prefs)
        w.setDownloadListener { url, userAgent, contentDisposition, mimeType, _ ->
            // 방금 누른 첨부 링크 글자를 먼저 읽어(파일명 마지막 대안) 받은 뒤 저장한다
            try {
                w.evaluateJavascript(Js.get(w.context, "active_link")) { r ->
                    val link = runCatching { org.json.JSONArray("[$r]").optString(0) }.getOrNull()
                    download(w.context, url, userAgent, contentDisposition, mimeType, link)
                }
            } catch (_: Exception) {
                download(w.context, url, userAgent, contentDisposition, mimeType, null)
            }
        }
    }

    private fun openExternal(ctx: Context, url: String) {
        try {
            val i = if (url.startsWith("intent:")) Intent.parseUri(url, Intent.URI_INTENT_SCHEME) else Intent(Intent.ACTION_VIEW, Uri.parse(url))
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            ctx.startActivity(i)
        } catch (_: Exception) {
        }
    }

    private fun download(ctx: Context, url: String, ua: String, cd: String?, mime: String?, linkText: String?) {
        try {
            // 한글 파일명을 직접 풀어 정한다(기본 추측은 octet-stream 이면 '.bin' 을 붙임)
            var name = FileNames.choose(url, cd, linkText)
            val generic = mime.isNullOrBlank() || mime.equals("application/octet-stream", true) ||
                mime.equals("application/x-msdownload", true) || mime.equals("application/force-download", true)
            if (!FileNames.hasExt(name)) {
                // 이름에 확장자가 없으면 파일 종류에서, 그것도 모르면 기본 추측을 따른다
                val e = if (!generic) MimeTypeMap.getSingleton().getExtensionFromMimeType(mime) else null
                name = if (e != null) "$name.$e" else FileNames.sanitize(URLUtil.guessFileName(url, cd, mime))
            }
            // 파일 종류가 막연하면 확장자로 정해, 받은 뒤 바로 열 수 있게(pptx → 파워포인트 등)
            val realMime = if (generic) MimeTypeMap.getSingleton().getMimeTypeFromExtension(FileNames.ext(name)) ?: mime else mime
            val req = DownloadManager.Request(Uri.parse(url))
                .setMimeType(realMime)
                .setTitle(name)
                .addRequestHeader("User-Agent", ua)
                .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
                .setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name)
            CookieManager.getInstance().getCookie(url)?.let { req.addRequestHeader("Cookie", it) }
            ctx.applicationContext.getSystemService(DownloadManager::class.java).enqueue(req)
            Toast.makeText(ctx.applicationContext, "다운로드: $name", Toast.LENGTH_SHORT).show()
        } catch (e: Exception) {
            Toast.makeText(ctx.applicationContext, "다운로드하지 못했습니다: ${e.message}", Toast.LENGTH_LONG).show()
        }
    }

    /** 사용자가 누른 외부 사이트 링크·전화·메일 링크는 기본 앱으로. 웹메일 안의 이동은 그대로. */
    private fun handleNavigation(view: WebView, request: WebResourceRequest, prefs: Prefs): Boolean {
        val url = request.url.toString()
        val scheme = request.url.scheme ?: return false
        if (scheme == "http" || scheme == "https") {
            if (request.hasGesture() && Rules.isExternal(url, prefs.homeUrl)) {
                openExternal(view.context, url)
                return true
            }
            return false
        }
        if (scheme == "about" || scheme == "javascript" || scheme == "data" || scheme == "blob") return false
        openExternal(view.context, url)
        return true
    }

    private class MainClient(private val prefs: Prefs) : WebViewClient() {
        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean =
            handleNavigation(view, request, prefs)

        override fun onPageStarted(view: WebView, url: String?, favicon: Bitmap?) {
            if (url != null && !url.startsWith("about:")) topNavFailed = false
        }

        override fun onPageFinished(view: WebView, url: String?) {
            lastPageFinishedAt = System.currentTimeMillis()
            onPageFinished?.invoke()
        }

        override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
            if (request.isForMainFrame) topNavFailed = true
        }

        override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
            // 메모리 부족 등으로 렌더러가 종료됨 → 이 WebView 는 더 쓸 수 없다(세션도 끊김)
            if (view === web) {
                (view.parent as? ViewGroup)?.removeView(view)
                view.destroy()
                web = null
                onWebViewLost?.invoke()
            }
            return true
        }
    }

    /** 팝업 창 닫기. 글을 쓰는 중이면(편집기가 열려 있으면) 실수로 닫지 않도록 한 번 묻는다. */
    private fun closePopup(a: Activity, popup: WebView, dialog: Dialog) {
        try {
            popup.evaluateJavascript(Js.call(a, "editing")) { r ->
                if (r != "true" || a.isFinishing || a.isDestroyed) { dialog.dismiss(); return@evaluateJavascript }
                AlertDialog.Builder(a).setMessage("작성 중인 내용이 있을 수 있습니다. 이 창을 닫을까요?")
                    .setPositiveButton("닫기") { _, _ -> dialog.dismiss() }
                    .setNegativeButton("계속 쓰기", null).show()
            }
        } catch (_: Exception) {
            dialog.dismiss()
        }
    }

    private class Chrome(private val prefs: Prefs) : WebChromeClient() {
        override fun onJsAlert(view: WebView, url: String?, message: String?, result: JsResult): Boolean {
            val a = activity
            if (a == null || loggingOut) { result.confirm(); return true }
            AlertDialog.Builder(a).setMessage(message).setPositiveButton("확인") { _, _ -> result.confirm() }
                .setOnCancelListener { result.cancel() }.show()
            return true
        }

        override fun onJsConfirm(view: WebView, url: String?, message: String?, result: JsResult): Boolean {
            // 로그아웃 중의 '로그아웃 하시겠습니까?'는 자동 수락, 화면이 없을 때(백그라운드)는 취소
            if (loggingOut) { result.confirm(); return true }
            val a = activity ?: run { result.cancel(); return true }
            AlertDialog.Builder(a).setMessage(message)
                .setPositiveButton("확인") { _, _ -> result.confirm() }
                .setNegativeButton("취소") { _, _ -> result.cancel() }
                .setOnCancelListener { result.cancel() }.show()
            return true
        }

        override fun onJsBeforeUnload(view: WebView, url: String?, message: String?, result: JsResult): Boolean {
            if (loggingOut) result.confirm() else {
                val a = activity ?: run { result.cancel(); return true }
                AlertDialog.Builder(a).setMessage("이 페이지를 나가면 웹메일에서 로그아웃될 수 있습니다. 나갈까요?")
                    .setPositiveButton("나가기") { _, _ -> result.confirm() }
                    .setNegativeButton("머무르기") { _, _ -> result.cancel() }
                    .setOnCancelListener { result.cancel() }.show()
            }
            return true
        }

        override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
            pendingFileCallback?.onReceiveValue(null)
            pendingFileCallback = callback
            val ok = fileChooserLauncher?.invoke(params) ?: false
            if (!ok) { pendingFileCallback = null; callback.onReceiveValue(null) }
            return true
        }

        /** 메일 쓰기·첨부 미리보기 등 웹메일 팝업은 전체 화면 창으로(window.opener 유지). 외부 링크면 브라우저로. */
        override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, resultMsg: Message): Boolean {
            val a = activity ?: return false
            val popup = WebView(a)
            configure(popup, prefs)
            val dialog = Dialog(a, android.R.style.Theme_Material_Light_NoActionBar)
            popup.webViewClient = object : WebViewClient() {
                override fun shouldOverrideUrlLoading(v: WebView, request: WebResourceRequest): Boolean {
                    val url = request.url.toString()
                    val scheme = request.url.scheme
                    if ((scheme == "http" || scheme == "https") && Rules.isExternal(url, prefs.homeUrl) && v.url.isNullOrEmpty()) {
                        openExternal(v.context, url) // 새 창으로 여는 외부 링크(메일 본문 링크 등)
                        dialog.dismiss()
                        return true
                    }
                    return handleNavigation(v, request, prefs)
                }
            }
            popup.webChromeClient = object : WebChromeClient() {
                override fun onCloseWindow(window: WebView) { dialog.dismiss() }
                override fun onJsAlert(view: WebView, url: String?, message: String?, result: JsResult) =
                    this@Chrome.onJsAlert(view, url, message, result)
                override fun onJsConfirm(view: WebView, url: String?, message: String?, result: JsResult) =
                    this@Chrome.onJsConfirm(view, url, message, result)
                override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams) =
                    this@Chrome.onShowFileChooser(view, callback, params)
                override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, resultMsg: Message) =
                    this@Chrome.onCreateWindow(view, isDialog, isUserGesture, resultMsg)
            }
            // 팝업(메일 쓰기·답장·전달 등)에도 맞춤 보기 도구 줄을 붙인다
            val frame = android.widget.LinearLayout(a).apply {
                orientation = android.widget.LinearLayout.VERTICAL
                fitsSystemWindows = true
                addView(WebTools.bar(a, prefs, closeLabel = "닫기", onClose = { closePopup(a, popup, dialog) }) { popup },
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
                addView(popup, android.widget.LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
            }
            dialog.setContentView(frame)
            if (prefs.secureScreen) dialog.window?.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
            dialog.window?.setSoftInputMode(android.view.WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
            openPopups++
            markWebUse()
            dialog.setOnDismissListener {
                openPopups = (openPopups - 1).coerceAtLeast(0)
                markWebUse()
                popup.destroy()
            }
            dialog.setOnKeyListener { d, keyCode, event ->
                if (keyCode == android.view.KeyEvent.KEYCODE_BACK && event.action == android.view.KeyEvent.ACTION_UP) {
                    if (popup.canGoBack()) popup.goBack() else closePopup(a, popup, dialog)
                    true
                } else false
            }
            dialog.show()
            (resultMsg.obj as WebView.WebViewTransport).webView = popup
            resultMsg.sendToTarget()
            return true
        }
    }
}
