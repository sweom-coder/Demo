package app.webmailnotifier

import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.drawable.Drawable
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin

/** 앱 화면에 쓰는 간단한 선 아이콘(홈·웹메일·설정·새로고침·더보기). 그림 파일 없이 직접 그린다. */
class IconDrawable(private val kind: Kind, color: Int, private val sizePx: Int) : Drawable() {
    enum class Kind { Home, Web, Settings, Refresh, More }

    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        this.color = color
    }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.FILL; this.color = color }

    fun setColor(color: Int) {
        stroke.color = color
        fill.color = color
        invalidateSelf()
    }

    override fun getIntrinsicWidth() = sizePx
    override fun getIntrinsicHeight() = sizePx

    override fun draw(canvas: Canvas) {
        val b = bounds
        val s = min(b.width(), b.height()).toFloat()
        if (s <= 0f) return
        canvas.save()
        canvas.translate(b.left + (b.width() - s) / 2f, b.top + (b.height() - s) / 2f)
        val u = s / 24f                      // 24칸 기준 좌표
        stroke.strokeWidth = 1.9f * u
        when (kind) {
            Kind.Home -> {
                val p = Path()
                p.moveTo(3.5f * u, 11.5f * u); p.lineTo(12f * u, 4f * u); p.lineTo(20.5f * u, 11.5f * u)
                canvas.drawPath(p, stroke)
                val h = Path()
                h.moveTo(6f * u, 10.5f * u); h.lineTo(6f * u, 19.5f * u); h.lineTo(18f * u, 19.5f * u); h.lineTo(18f * u, 10.5f * u)
                canvas.drawPath(h, stroke)
                canvas.drawLine(12f * u, 19.5f * u, 12f * u, 14.5f * u, stroke)
            }
            Kind.Web -> {
                canvas.drawCircle(12f * u, 12f * u, 8.5f * u, stroke)
                canvas.drawOval(RectF(8.2f * u, 3.5f * u, 15.8f * u, 20.5f * u), stroke)
                canvas.drawLine(3.5f * u, 12f * u, 20.5f * u, 12f * u, stroke)
            }
            Kind.Settings -> {
                // 조절 막대 세 줄
                val ys = floatArrayOf(6.5f, 12f, 17.5f)
                val xs = floatArrayOf(15f, 8.5f, 13f)
                for (i in 0..2) {
                    canvas.drawLine(4f * u, ys[i] * u, 20f * u, ys[i] * u, stroke)
                    canvas.drawCircle(xs[i] * u, ys[i] * u, 2.4f * u, fill)
                }
            }
            Kind.Refresh -> {
                val r = 7.5f * u
                canvas.drawArc(RectF(12f * u - r, 12f * u - r, 12f * u + r, 12f * u + r), -50f, 300f, false, stroke)
                // 화살촉(호의 시작점)
                val a = Math.toRadians(-50.0)
                val ex = 12f * u + r * cos(a).toFloat()
                val ey = 12f * u + r * sin(a).toFloat()
                val p = Path()
                p.moveTo(ex - 4.2f * u, ey - 0.6f * u); p.lineTo(ex + 0.4f * u, ey + 0.2f * u); p.lineTo(ex + 0.6f * u, ey - 4.6f * u)
                canvas.drawPath(p, stroke)
            }
            Kind.More -> {
                for (y in floatArrayOf(5.5f, 12f, 18.5f)) canvas.drawCircle(12f * u, y * u, 1.9f * u, fill)
            }
        }
        canvas.restore()
    }

    override fun setAlpha(alpha: Int) { stroke.alpha = alpha; fill.alpha = alpha }
    override fun setColorFilter(colorFilter: ColorFilter?) { stroke.colorFilter = colorFilter; fill.colorFilter = colorFilter }
    @Deprecated("Deprecated in Java")
    override fun getOpacity() = PixelFormat.TRANSLUCENT
}
