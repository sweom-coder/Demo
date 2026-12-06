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
 * 설정과 확인 상태. 앱 전용 저장소(SharedPreferences)에만 있고 외부로 보내지 않는다.
 * 아이디·비밀번호는 여기에 두지 않고 LoginStore 가 Android Keystore 로 암호화해 따로 보관한다(OTP 는 저장하지 않음).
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
    /** 로그인 뒤 자동 로그아웃까지의 기본 시간(1~16시간). 연장은 sessionExtraHours. */
    var maxSessionHours: Int
        get() = sp.getInt("maxSessionHours", 10).let { if (it <= 0) 10 else it }.coerceIn(1, 16)
        set(v) = sp.edit().putInt("maxSessionHours", v.coerceIn(1, 16)).apply()
    var keepAlive by bool("keepAlive", true)
    var inboxAlerts by bool("inboxAlerts", true)
    /** 0 메일 수만, 1 보낸 사람까지, 2 보낸 사람 + 제목 */
    var detail by int("detail", 2)
    /** 잠금화면에서도 보낸 사람·제목을 바로 표시(기본 켬). */
    var showOnLockScreen by bool("lockScreenContent", true)
    /** 챙길 낱말(쉼표로 구분): 보낸 사람·제목에 있으면 '챙길 메일'로 따로 알린다. */
    var keywords by str("keywords", "국회, 의원실, 긴급, 의견조회")
    /** 조용한 시간: 이 시간에는 일반 메일을 소리 없이 알린다(챙길 메일은 그대로 울림). */
    var quietEnabled by bool("quietEnabled", true)
    var quietStartHour by int("quietStartHour", 22)
    var quietEndHour by int("quietEndHour", 7)
    /** 알림을 이 휴대폰에만 표시(연결된 시계 등으로 보내지 않음). */
    var localOnly by bool("localOnly", false)
    /** 화면 캡처·최근 앱 미리보기에 메일 내용이 보이지 않게 함. */
    var secureScreen by bool("secureScreen", false)
    /** 로그인 화면에서 넣은 아이디·비밀번호를 휴대폰 안에 암호화해 저장하고 다음 로그인 화면에 채운다. */
    var saveLogin by bool("saveLogin", true)
    /** 로그인 정보를 새로 저장했음을 화면에 한 번 알려야 하는지 */
    var loginSavedNotice by bool("loginSavedNotice", false)
    /** 메일을 열면 휴대폰 폭에 맞춰 보여 준다(읽기 맞춤). 웹메일 화면의 배치만 잠시 바꾸며 본문을 앱으로 가져오지 않는다. */
    var readerFit by bool("readerFit", true)
    /** 이 웹메일이 메일 목록 표(table#mailList…)를 쓴다는 것을 확인했는지. 확인한 뒤에는 그 표 안에서만 목록을 읽는다(로그아웃하면 다시 확인). */
    var listTableSeen by bool("listTableSeen", false)
    /** 홈 목록·알림에서 누른 메일을 앱 읽기 화면으로 보여 주기(끄면 웹메일 화면에서 연다) */
    var readInApp by bool("readInApp", true)
    /** 앱 읽기 화면의 본문 글자 크기(%) */
    var readTextZoom by int("readTextZoom", 100)
    /** 웹메일 화면 글자 크기(%) */
    var textZoom by int("textZoom", 100)
    /** 홈 목록에서 안읽은 메일만 보기 */
    var unreadOnly by bool("unreadOnly", false)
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
    /** 본인 확인으로 늘린 로그인 유지시간(시간). 로그인·로그아웃 때 0으로. */
    var sessionExtraHours by int("sessionExtraHours", 0)
    /** 자동 로그아웃 예고를 이미 띄운 유지시간(같은 예고를 되풀이하지 않게). */
    var expiryWarnedFor by int("expiryWarnedFor", 0)
    /** 홈 목록을 마지막으로 본 시각(ms). 그 뒤에 처음 보인 메일에 NEW 표시. */
    var homeViewedAt: Long by long("homeViewedAt", 0L)

    var loginAt: LocalDateTime?
        get() = sp.getLong("loginAt", 0L).takeIf { it > 0 }?.let { LocalDateTime.ofInstant(Instant.ofEpochMilli(it), ZoneId.systemDefault()) }
        set(v) = sp.edit().putLong("loginAt", v?.atZone(ZoneId.systemDefault())?.toInstant()?.toEpochMilli() ?: 0L).apply()

    var lastCheckAt: Long by long("lastCheckAt", 0L)

    /** 끊김 기록(언제·왜 확인이 멈췄는지, 한 줄에 하나). 메일 내용은 담지 않는다. */
    var eventLog: String
        get() = sp.getString("eventLog", "") ?: ""
        set(v) = sp.edit().putString("eventLog", v).apply()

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
