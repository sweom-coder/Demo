package app.webmailnotifier

import android.content.Context
import android.content.SharedPreferences
import app.webmailnotifier.core.Criteria
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * 설정과 확인 상태. 아이디·비밀번호·OTP 는 저장하지 않는다(웹뷰의 비밀번호 저장·자동완성도 끔).
 * 앱 전용 저장소(SharedPreferences)에만 있고 외부로 보내지 않는다.
 */
class Prefs(context: Context) {
    private val sp: SharedPreferences = context.applicationContext.getSharedPreferences("settings", Context.MODE_PRIVATE)

    companion object {
        const val DEFAULT_HOME_URL = "https://webmail.kotsa.or.kr/"
    }

    // ── 설정 ──
    var homeUrl: String
        get() = sp.getString("homeUrl", DEFAULT_HOME_URL)!!.ifBlank { DEFAULT_HOME_URL }
        set(v) = sp.edit().putString("homeUrl", v.trim()).apply()
    var enabled by bool("enabled", true)
    var intervalMin by int("intervalMin", 5)
    var activeStartHour by int("activeStartHour", 0)
    var activeEndHour by int("activeEndHour", 24)
    var renderWaitSec by int("renderWaitSec", 5)
    var missingAsZero by bool("missingAsZero", true)
    var maxSessionHours by int("maxSessionHours", 10)
    var keepAlive by bool("keepAlive", true)
    var inboxAlerts by bool("inboxAlerts", true)
    /** 0 메일 수만, 1 보낸 사람까지, 2 보낸 사람 + 제목 */
    var detail by int("detail", 2)
    /** 잠금화면에서도 보낸 사람·제목 표시 */
    var showOnLockScreen by bool("showOnLockScreen", false)
    /** PC 화면(데스크톱 사이트)으로 열기 — Windows 버전과 같은 화면 구조를 읽기 위함 */
    var desktopMode by bool("desktopMode", true)
    var loginUrlKeyword by str("loginUrlKeyword", "")

    /** 따로 알릴 메일함 이름들 */
    var folders: List<String>
        get() = sp.getString("folders", "국토부")!!.split(',').map { it.trim() }.filter { it.isNotEmpty() }
        set(v) {
            sp.edit().putString("folders", v.joinToString(",")).apply()
            val counts = folderCounts.filterKeys { it in v }
            folderCounts = counts
        }

    // ── 알림 기준(자동으로 잡음) ──
    var countRegex by str("countRegex", "")
    var countIndex by int("countIndex", 0)
    var refreshFramePath by str("refreshFramePath", "")
    var refreshFrameUrl by str("refreshFrameUrl", "")

    fun criteria() = Criteria(countRegex, countIndex, missingAsZero, loginUrlKeyword)

    fun resetCriteria() {
        countRegex = ""; countIndex = 0; refreshFramePath = ""; refreshFrameUrl = ""; lastCount = -1
    }

    // ── 상태 ──
    var lastCount by int("lastCount", -1)
    var lastStatus by str("lastStatus", "")
    var sessionNotified by bool("sessionNotified", false)
    var disconnectNotified by bool("disconnectNotified", false)
    var notificationSeq by int("notificationSeq", 100)

    var loginAt: LocalDateTime?
        get() = sp.getLong("loginAt", 0L).takeIf { it > 0 }?.let { LocalDateTime.ofInstant(Instant.ofEpochMilli(it), ZoneId.systemDefault()) }
        set(v) = sp.edit().putLong("loginAt", v?.atZone(ZoneId.systemDefault())?.toInstant()?.toEpochMilli() ?: 0L).apply()

    var lastCheckAt: Long by long("lastCheckAt", 0L)

    var folderCounts: Map<String, Int>
        get() {
            val o = runCatching { JSONObject(sp.getString("folderCounts", "{}")!!) }.getOrElse { JSONObject() }
            return o.keys().asSequence().associateWith { o.optInt(it, -1) }
        }
        set(v) = sp.edit().putString("folderCounts", JSONObject(v as Map<*, *>).toString()).apply()

    var seenMailKeys: List<String>
        get() {
            val a = runCatching { JSONArray(sp.getString("seenMailKeys", "[]")!!) }.getOrElse { JSONArray() }
            return (0 until a.length()).map { a.optString(it) }
        }
        set(v) = sp.edit().putString("seenMailKeys", JSONArray(v).toString()).apply()

    // ── 위임 도우미 ──
    private fun bool(k: String, d: Boolean) = object : kotlin.properties.ReadWriteProperty<Any?, Boolean> {
        override fun getValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>) = sp.getBoolean(k, d)
        override fun setValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>, value: Boolean) = sp.edit().putBoolean(k, value).apply()
    }

    private fun int(k: String, d: Int) = object : kotlin.properties.ReadWriteProperty<Any?, Int> {
        override fun getValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>) = sp.getInt(k, d)
        override fun setValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>, value: Int) = sp.edit().putInt(k, value).apply()
    }

    private fun long(k: String, d: Long) = object : kotlin.properties.ReadWriteProperty<Any?, Long> {
        override fun getValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>) = sp.getLong(k, d)
        override fun setValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>, value: Long) = sp.edit().putLong(k, value).apply()
    }

    private fun str(k: String, d: String) = object : kotlin.properties.ReadWriteProperty<Any?, String> {
        override fun getValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>) = sp.getString(k, d) ?: d
        override fun setValue(thisRef: Any?, property: kotlin.reflect.KProperty<*>, value: String) = sp.edit().putString(k, value).apply()
    }
}
