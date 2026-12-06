package app.webmailnotifier

import android.app.ActivityManager
import android.app.usage.UsageStatsManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.PowerManager
import android.provider.Settings
import app.webmailnotifier.core.EventLog
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * 앱을 열지 않은 동안에도 확인이 이어지게 하는 데 필요한 것들: 휴대폰의 배터리 설정 상태 읽기, 끊김 기록 남기기·보여 주기,
 * 휴대폰을 다시 켰거나 앱을 업데이트한 뒤 확인을 다시 시작하기.
 */
object Background {
    private val stamp = DateTimeFormatter.ofPattern("MM/dd HH:mm")

    /** 배터리 최적화 예외(제한 없음)인지. 예외가 아니면 절전(Doze) 중에 앱의 인터넷과 알람이 막힌다. */
    fun exempt(ctx: Context): Boolean =
        runCatching { ctx.getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(ctx.packageName) }.getOrDefault(true)

    /** 휴대폰 설정에서 이 앱의 백그라운드 사용을 '제한'해 두었는지. */
    fun restricted(ctx: Context): Boolean =
        Build.VERSION.SDK_INT >= 28 && runCatching { ctx.getSystemService(ActivityManager::class.java).isBackgroundRestricted }.getOrDefault(false)

    /** 홈 화면에 띄울 배터리 설정 안내(문제가 없으면 null). */
    fun note(ctx: Context): String? = EventLog.batteryNote(exempt(ctx), restricted(ctx))

    /** 배터리 설정을 고치는 화면을 연다: '제한'이면 앱 정보 화면, 최적화 대상이면 예외 요청 창. */
    fun openBatterySettings(ctx: Context) {
        val pkg = Uri.parse("package:${ctx.packageName}")
        val first = if (restricted(ctx)) Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, pkg)
        else @Suppress("BatteryLife") Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, pkg)
        val ok = runCatching { ctx.startActivity(first.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }.isSuccess
        if (!ok) runCatching { ctx.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, pkg).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
    }

    fun log(ctx: Context, text: String) { put(ctx, text, null) }

    /** 한 줄을 남기고 그 줄을 돌려준다. 기록의 마지막 줄이 replace 와 같으면 그 줄을 새 줄로 바꾼다. */
    fun put(ctx: Context, text: String, replace: String?): String {
        val prefs = Prefs(ctx)
        val line = EventLog.line(LocalDateTime.now().format(stamp), text)
        prefs.eventLog = EventLog.put(prefs.eventLog, line, replace)
        return line
    }

    private fun bucketText(ctx: Context): String {
        if (Build.VERSION.SDK_INT < 28) return "알 수 없음"
        val b = runCatching { ctx.getSystemService(UsageStatsManager::class.java).appStandbyBucket }.getOrNull() ?: return "알 수 없음"
        return when {
            b <= 5 -> "예외"
            b <= 10 -> "사용 중"
            b <= 20 -> "자주 사용"
            b <= 30 -> "가끔 사용"
            b <= 40 -> "드물게 사용(확인이 늦어질 수 있음)"
            else -> "제한됨(확인이 멈출 수 있음)"
        } + "($b)"
    }

    /** 끊김 기록 화면에 보여 줄 글. 메일 내용은 들어가지 않는다. */
    fun report(ctx: Context): String {
        val prefs = Prefs(ctx)
        val pm = ctx.getSystemService(PowerManager::class.java)
        val sb = StringBuilder()
        fun line(s: String = "") { sb.append(s).append('\n') }
        val version = runCatching { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName }.getOrNull() ?: "?"
        line("[업무메일 알리미 끊김 기록] $version · Android ${Build.VERSION.RELEASE} · ${Build.MANUFACTURER} ${Build.MODEL}")
        line("(메일 내용은 들어 있지 않습니다)")
        line()
        line("■ 지금 휴대폰 설정")
        line("  배터리 최적화: " + if (exempt(ctx)) "예외(제한 없음)" else "대상 → 화면을 꺼 두면 확인이 멈출 수 있음")
        line("  백그라운드 사용 제한: " + if (restricted(ctx)) "있음 → 앱을 닫으면 확인이 멈춤" else "없음")
        line("  앱 대기 등급: " + bucketText(ctx))
        line("  절전 모드: " + (if (runCatching { pm.isPowerSaveMode }.getOrDefault(false)) "켜짐" else "꺼짐") +
            " · 알림 권한: " + if (Notifications.canNotify(ctx)) "허용" else "꺼짐 → 새 메일 알림이 오지 않음")
        line()
        line("■ 앱 상태")
        val login = prefs.loginAt
        line("  " + (if (login != null) "로그인됨(${login.format(stamp)}, 유지 ${prefs.maxSessionHours + prefs.sessionExtraHours}시간)" else "로그인 안 됨") +
            " · 확인 간격 ${prefs.intervalMin}분 · 새 메일 확인 " + (if (prefs.enabled) "켜짐" else "꺼짐"))
        if (prefs.lastCheckAt > 0) {
            val t = java.time.Instant.ofEpochMilli(prefs.lastCheckAt).atZone(java.time.ZoneId.systemDefault())
            line("  마지막 확인 ${t.format(stamp)} · 확인 서비스 " + if (MailService.instance != null) "실행 중" else "꺼져 있음")
        }
        line()
        line("■ 기록(오래된 것부터, 최근 ${EventLog.MAX_LINES}줄)")
        val log = prefs.eventLog
        if (log.isBlank()) line("  (아직 없음)") else log.split('\n').forEach { line("  $it") }
        return sb.toString()
    }
}

/**
 * 휴대폰을 다시 켰거나 앱을 업데이트한 뒤, 로그인해 쓰던 상태였으면 확인 서비스를 다시 띄운다.
 * 로그인이 남아 있으면 그대로 확인을 잇고, 끊겼으면 첫 확인에서 '로그인이 필요합니다'를 알린다.
 */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val what = when (intent.action) {
            Intent.ACTION_BOOT_COMPLETED -> "휴대폰이 다시 켜짐"
            Intent.ACTION_MY_PACKAGE_REPLACED -> "앱이 업데이트됨"
            else -> return
        }
        val prefs = Prefs(context)
        if (prefs.loginAt == null) { Background.log(context, "$what · 로그인 전이라 확인을 시작하지 않음"); return }
        if (MailService.instance != null) { Background.log(context, "$what · 확인 서비스는 이미 실행 중"); return }
        Background.log(context, "$what · 확인 서비스를 다시 시작")
        try {
            MailService.start(context)
        } catch (e: Exception) {
            Background.log(context, "확인 서비스를 시작하지 못함(${e.javaClass.simpleName})")
            Notifications.createChannels(context)
            Notifications.alert(context, "로그인이 필요합니다", "$what 뒤 새 메일 확인을 다시 시작하지 못했습니다. 앱을 열어 주세요.")
        }
    }
}
