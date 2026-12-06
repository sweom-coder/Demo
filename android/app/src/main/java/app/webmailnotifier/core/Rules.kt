package app.webmailnotifier.core

import java.net.URI
import java.time.Duration
import java.time.LocalDateTime

/** 확인 시간대·로그인 유지시간·도메인 비교·알림 문구 등 순수 규칙. */
object Rules {

    /** 확인 시간대 안인지. 시작==끝 이거나 0~24 이면 항상. */
    fun inActiveHours(startHour: Int, endHour: Int, now: LocalDateTime): Boolean {
        val s = startHour.coerceIn(0, 24)
        val e = endHour.coerceIn(0, 24)
        if (s == e || (s == 0 && e == 24)) return true
        val h = now.hour
        return if (s < e) h in s until e else (h >= s || h < e)
    }

    fun sessionExpired(maxSessionHours: Int, loginAt: LocalDateTime?, now: LocalDateTime): Boolean =
        maxSessionHours > 0 && loginAt != null && Duration.between(loginAt, now) > Duration.ofHours(maxSessionHours.toLong())

    // ── 로그인 유지시간과 연장 ──
    /** 본인 확인(지문 등) 한 번에 늘리는 시간. */
    const val EXTEND_STEP_HOURS = 4
    /** 연장을 포함해 로그인 뒤 가장 길게 유지할 수 있는 시간. */
    const val MAX_TOTAL_HOURS = 16
    /** 자동 로그아웃 예고를 띄우는 남은 시간(분). */
    const val EXPIRY_WARN_MINUTES = 30L

    /** 지금 적용되는 로그인 유지시간(기본 + 연장분, 최대 16시간). 0이면 제한 없음. */
    fun sessionLimitHours(baseHours: Int, extraHours: Int): Int =
        if (baseHours <= 0) 0 else minOf(baseHours + extraHours.coerceAtLeast(0), maxOf(baseHours, MAX_TOTAL_HOURS))

    /** 한 번 더 연장했을 때의 연장분(더 늘릴 수 없으면 그대로). */
    fun extendedExtra(baseHours: Int, extraHours: Int): Int =
        if (baseHours <= 0) extraHours
        else (extraHours.coerceAtLeast(0) + EXTEND_STEP_HOURS).coerceAtMost((MAX_TOTAL_HOURS - baseHours).coerceAtLeast(0)).coerceAtLeast(extraHours)

    fun canExtend(baseHours: Int, extraHours: Int): Boolean = extendedExtra(baseHours, extraHours) > extraHours

    /** 자동 로그아웃까지 남은 시간. 제한이 없거나 로그인 전이면 null. */
    fun sessionRemaining(baseHours: Int, extraHours: Int, loginAt: LocalDateTime?, now: LocalDateTime): Duration? {
        val limit = sessionLimitHours(baseHours, extraHours)
        if (limit <= 0 || loginAt == null) return null
        return Duration.between(now, loginAt.plusHours(limit.toLong()))
    }

    /** 조용한 시간(기본 22~07시)인지. 이 시간에는 일반 메일을 소리 없이 알린다. */
    fun inQuietHours(enabled: Boolean, startHour: Int, endHour: Int, now: LocalDateTime): Boolean {
        if (!enabled) return false
        val s = startHour.coerceIn(0, 23)
        val e = endHour.coerceIn(0, 23)
        if (s == e) return false
        val h = now.hour
        return if (s < e) h in s until e else (h >= s || h < e)
    }

    /** "3시간 20분", "27분" 꼴. */
    fun durationText(d: Duration): String {
        val m = d.toMinutes().coerceAtLeast(0)
        return if (m >= 60) "${m / 60}시간" + (if (m % 60 > 0) " ${m % 60}분" else "") else "${m}분"
    }

    /** 웹메일과 다른 도메인인지. 기관 도메인(.or.kr/.go.kr 등)은 뒤 3마디, 그 외는 뒤 2마디로 비교. */
    fun isExternal(url: String, homeUrl: String): Boolean {
        val u = runCatching { URI(url) }.getOrNull() ?: return false
        if (u.scheme != "http" && u.scheme != "https") return false
        val h = runCatching { URI(homeUrl) }.getOrNull() ?: return false
        val uh = u.host ?: return false
        val hh = h.host ?: return false
        return !baseDomain(uh).equals(baseDomain(hh), ignoreCase = true)
    }

    fun baseDomain(host: String): String {
        val parts = host.split('.')
        if (parts.size <= 2 || host.all { it.isDigit() || it == '.' } || host.contains(':')) return host
        val secondLevel = setOf("or", "go", "co", "ac", "re", "ne", "pe", "mil")
        val take = if (parts.size >= 3 && parts.last() == "kr" && parts[parts.size - 2] in secondLevel) 3 else 2
        return parts.takeLast(take).joinToString(".")
    }

    /** 알림 상세 수준: 0 메일 수만, 1 보낸 사람까지, 2 보낸 사람 + 제목. */
    const val DETAIL_COUNT = 0
    const val DETAIL_SENDER = 1
    const val DETAIL_SUBJECT = 2

    data class Notice(val title: String, val text: String, val lines: List<String>)

    /** 앱 홈 화면 위쪽에 보여 줄 상태. */
    enum class HomeState { Ok, Expiring, LoginNeeded, Disconnected }

    fun homeState(loggedIn: Boolean, disconnected: Boolean, remaining: Duration?): HomeState = when {
        !loggedIn -> HomeState.LoginNeeded
        disconnected -> HomeState.Disconnected
        remaining != null && remaining.toMinutes() <= EXPIRY_WARN_MINUTES -> HomeState.Expiring
        else -> HomeState.Ok
    }

    /** 새 메일 확인이 실패한 까닭: 휴대폰에 인터넷이 없음 / 웹메일 서버에 접속하지 못함 / 화면에서 메일함을 읽지 못함 / 그 밖. */
    enum class FailKind { NoNetwork, Server, Page, Other }

    /**
     * 홈 화면의 '연결하지 못함' 배너 글. since: 실패가 시작된 시각("16:40", 모르면 ""), checking: 지금 다시 확인하는 중인지,
     * batteryRestricted: 이 앱이 배터리 최적화(절전) 대상인지 — 절전 중에는 앱의 인터넷이 막혀 '인터넷 없음'으로 실패할 수 있다.
     */
    fun disconnectText(kind: FailKind, since: String, checking: Boolean, batteryRestricted: Boolean): String {
        if (checking) return "웹메일에 다시 연결해 확인하는 중입니다…"
        val from = if (since.isBlank()) "" else "${since.trim()}부터 "
        return when (kind) {
            FailKind.NoNetwork -> "휴대폰이 인터넷에 연결되지 않아 ${from}새 메일을 확인하지 못했습니다. 연결되면 바로 다시 확인합니다." +
                if (batteryRestricted) " 화면을 꺼 둔 동안 자주 생기면 [설정]의 배터리 최적화 예외를 확인해 주세요." else ""
            FailKind.Server -> "웹메일 서버에 접속하지 못해 ${from}새 메일을 확인하지 못했습니다. 자동으로 다시 접속합니다."
            FailKind.Page -> "웹메일 화면에서 메일함을 읽지 못해 ${from}새 메일을 확인하지 못했습니다. [웹메일] 탭에서 화면을 확인해 주세요."
            FailKind.Other -> "${from}새 메일을 확인하지 못했습니다. 연결되면 자동으로 다시 확인합니다."
        }
    }

    /**
     * 챙길 메일 한 통의 알림 문구. label: 메일함 이름이나 걸린 낱말("국토부", "의원실").
     * 상세 수준(메일 수만·보낸 사람까지·제목까지)은 일반 알림과 같게 지킨다.
     */
    fun importantNotice(label: String, mail: MailRow?, detail: Int, count: Int = 1): Notice {
        if (mail == null || detail <= DETAIL_COUNT) {
            val t = "[$label] 챙길 메일" + if (count > 0) " ${count}통" else ""
            return Notice(t, "새 메일이 왔습니다", emptyList())
        }
        val title = "[$label] ${MailList.nameOnly(mail.sender)}"
        val text = if (detail >= DETAIL_SUBJECT) MailList.short(mail.subject, 120) else "챙길 메일이 왔습니다"
        return Notice(title, text, emptyList())
    }

    /**
     * 새 메일 알림 문구. 휴대폰 안에서만 표시되며(외부 서버 경유 없음) 잠금화면에는 별도 공개용 문구를 쓴다.
     * folderHits: 늘어난 감시 메일함, parts: "받은메일함 +1" 같은 증가분, inboxCount: 받은메일함 안읽음 수.
     */
    fun newMailNotice(
        folderHits: List<String>,
        parts: List<String>,
        inboxCount: Int,
        newMails: List<MailRow>,
        detail: Int,
    ): Notice {
        val prefix = if (folderHits.isNotEmpty()) "[${folderHits.joinToString(", ")}] " else ""
        val countLine = if (inboxCount >= 0) "받은메일함 안읽음 ${inboxCount}통" else ""
        if (detail <= DETAIL_COUNT || newMails.isEmpty()) {
            val total = Regex("""\+(\d+)""").findAll(parts.joinToString(" ")).sumOf { it.groupValues[1].toInt() }
            val title = prefix + if (total > 0) "새 업무메일 ${total}통" else "새 업무메일"
            val text = listOf(parts.joinToString(", "), countLine).filter { it.isNotEmpty() }.joinToString(" · ")
            return Notice(title, text, emptyList())
        }
        fun line(m: MailRow) = if (detail >= DETAIL_SUBJECT)
            "${MailList.nameOnly(m.sender)}: ${MailList.short(m.subject, 80)}" else "• ${MailList.nameOnly(m.sender)}"
        if (newMails.size == 1) {
            val m = newMails[0]
            val title = prefix + MailList.nameOnly(m.sender)
            val text = if (detail >= DETAIL_SUBJECT) MailList.short(m.subject, 120) else "새 업무메일"
            val extra = listOf(if (folderHits.isNotEmpty()) parts.joinToString(", ") else "", countLine).filter { it.isNotEmpty() }
            return Notice(title, text, listOf(text) + extra)
        }
        val title = prefix + "새 업무메일 ${newMails.size}통"
        val lines = newMails.map { line(it) } + listOf(countLine).filter { it.isNotEmpty() }
        return Notice(title, lines.first(), lines)
    }
}
