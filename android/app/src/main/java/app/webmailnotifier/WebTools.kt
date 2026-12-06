package app.webmailnotifier

import android.app.Activity
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.webkit.WebView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import org.json.JSONObject
import kotlin.math.abs

/**
 * 웹메일 화면(원래 화면 그대로)을 휴대폰에서 보기 편하게 하는 도구 줄.
 * [원래 화면] 전체가 보이게 축소, [읽기 맞춤] 열어 둔 메일을 휴대폰 폭에 맞춤, [입력 칸 맞춤] 글 쓰는 칸이 화면 폭에 차게 확대, [가−][가＋] 글자 크기.
 * 화면 배율·글자 크기와 화면 배치(읽기 맞춤)만 바꾼다. 웹메일의 내용·버튼은 건드리지 않으며, 보내기는 항상 사용자가 직접 누른다.
 * 읽기 맞춤은 메일함 목록 등을 잠시 가리고 메일 영역을 키우는 것으로, 본문을 앱으로 가져오지 않고 [원래 화면]으로 되돌린다.
 */
object WebTools {
    const val TEXT_MIN = 80
    const val TEXT_MAX = 200
    private const val TEXT_STEP = 10

    /** 주 화면(웹메일 탭)에 읽기 맞춤이 켜져 있는지 */
    @Volatile var readerOn = false
    /** 사용자가 [원래 화면]을 눌러, 지금 열어 둔 메일은 자동으로 다시 맞추지 않기로 했는지 */
    @Volatile var readerPaused = false

    private fun dp(v: View, n: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, n.toFloat(), v.resources.displayMetrics).toInt()

    /** 도구 줄을 만든다. web: 지금 다룰 WebView. onClose 가 있으면 오른쪽에 닫기 버튼을 둔다(팝업 창). */
    fun bar(a: Activity, prefs: Prefs, closeLabel: String? = null, onClose: (() -> Unit)? = null, web: () -> WebView?): View {
        val row = LinearLayout(a).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(0xFFF3F5F9.toInt())
        }
        val pad = dp(row, 6)
        row.setPadding(pad, pad / 2, pad, pad / 2)

        fun button(label: String, weight: Float, onClick: () -> Unit): TextView {
            val t = TextView(a).apply {
                text = label
                gravity = Gravity.CENTER
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f)
                maxLines = 1
                setTextColor(0xFF1F3864.toInt())
                typeface = Typeface.DEFAULT_BOLD
                minHeight = dp(row, 40)
                background = GradientDrawable().apply {
                    setColor(0xFFFFFFFF.toInt())
                    cornerRadius = dp(row, 8).toFloat()
                    setStroke(dp(row, 1), 0xFFC9D3E3.toInt())
                }
                isClickable = true
                setOnClickListener { onClick() }
            }
            row.addView(t, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, weight).apply { setMargins(pad / 2, 0, pad / 2, 0) })
            return t
        }

        button("원래 화면", 2.7f) { web()?.let { original(a, it, prefs) } }
        button("읽기 맞춤", 2.7f) { web()?.let { readerPaused = false; readerApply(a, it, quiet = false) } }
        button("입력 칸 맞춤", 3.2f) { web()?.let { fitEditor(a, it) } }
        button("가−", 1.3f) { web()?.let { changeText(a, it, prefs, -TEXT_STEP) } }
        button("가＋", 1.3f) { web()?.let { changeText(a, it, prefs, TEXT_STEP) } }
        if (closeLabel != null && onClose != null) button(closeLabel, 1.8f) { onClose() }
        return row
    }

    /** 읽기 맞춤에 쓸 폭(CSS 픽셀): 휴대폰 화면 폭보다 조금 좁게 잡아 글자가 조금 크게 보이게 한다. */
    fun readerTarget(w: WebView): String = (w.width / w.resources.displayMetrics.density / 1.1f).toInt().coerceAtLeast(240).toString()

    /**
     * 읽기 맞춤을 켠다: 열어 둔 메일이 있으면 메일함 목록 등을 가리고 메일 영역을 화면 폭에 맞춘다.
     * quiet 가 아니면 못 켰을 때 까닭을 알려 준다(사용자가 버튼을 눌렀을 때).
     */
    fun readerApply(a: Activity, w: WebView, quiet: Boolean, done: (Boolean) -> Unit = {}) {
        val js = try { Js.call(a, "reader_on", readerTarget(w)) } catch (_: Exception) { done(false); return }
        w.evaluateJavascript(js) { r ->
            val res = r?.trim('"')
            if (res == "ok") {
                if (w === WebHolder.peek()) readerOn = true
                runCatching { w.zoomBy(0.02f) }   // 화면 배율은 전체 보기로(맞춘 메일이 화면 폭에 찬다)
                w.scrollTo(0, 0)
            } else if (!quiet) {
                Toast.makeText(a, if (res == "editing") "쓰고 있는 글 칸이 있어 화면을 바꾸지 않았습니다." else "열어 둔 메일을 찾지 못했습니다. 메일을 연 화면에서 눌러 주세요.", Toast.LENGTH_LONG).show()
            }
            done(res == "ok")
        }
    }

    /** 읽기 맞춤을 끈다(가렸던 것을 다시 보이게 하고 원래 배치로). */
    fun readerOff(a: Activity, w: WebView) {
        if (w === WebHolder.peek()) readerOn = false
        runCatching { w.evaluateJavascript(Js.call(a, "reader_off"), null) }
    }

    /** 전체 화면이 보이도록 가장 작게 줄이고 글자 크기도 처음대로. 읽기 맞춤도 끈다. */
    fun original(a: Activity, w: WebView, prefs: Prefs) {
        readerPaused = true
        readerOff(a, w)
        prefs.textZoom = 100
        w.settings.textZoom = 100
        runCatching { w.zoomBy(0.02f) }   // 최소 배율(전체 보기)까지 줄어든다
    }

    fun changeText(a: Activity, w: WebView, prefs: Prefs, delta: Int) {
        val z = (w.settings.textZoom + delta).coerceIn(TEXT_MIN, TEXT_MAX)
        w.settings.textZoom = z
        prefs.textZoom = z
        Toast.makeText(a, "글자 크기 $z%", Toast.LENGTH_SHORT).show()
    }

    /** 가장 큰 글 입력 칸(메일 본문 편집기)이 화면 폭에 차도록 확대하고 그 위치로 옮긴다. */
    fun fitEditor(a: Activity, w: WebView) {
        val js = try { Js.call(a, "find_editor") } catch (_: Exception) { return }
        w.evaluateJavascript(js) { json ->
            val o = runCatching { JSONObject(json) }.getOrNull()
            val cssW = o?.optDouble("w", 0.0) ?: 0.0
            @Suppress("DEPRECATION")
            val scale = w.scale.toDouble()
            if (o == null || cssW <= 0.0 || scale <= 0.0 || w.width <= 0) {
                Toast.makeText(a, "글 쓰는 칸을 찾지 못했습니다. 답장·전달·메일쓰기 화면에서 눌러 주세요.", Toast.LENGTH_LONG).show()
                return@evaluateJavascript
            }
            val margin = 10.0                                   // 칸 좌우 여백(CSS 픽셀)
            val target = w.width / (cssW + margin * 2)          // 칸이 화면 폭에 차는 배율
            val factor = (target / scale).toFloat().coerceIn(0.02f, 50f)
            if (abs(factor - 1f) > 0.03f) runCatching { w.zoomBy(factor) }
            val x = o.optDouble("x", 0.0)
            val y = o.optDouble("y", 0.0)
            w.postDelayed({
                @Suppress("DEPRECATION")
                val s2 = w.scale.toDouble()
                w.scrollTo(((x - margin) * s2).toInt().coerceAtLeast(0), ((y - margin) * s2).toInt().coerceAtLeast(0))
            }, 350)
        }
    }
}
