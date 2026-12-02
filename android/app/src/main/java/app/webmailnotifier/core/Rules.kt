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
