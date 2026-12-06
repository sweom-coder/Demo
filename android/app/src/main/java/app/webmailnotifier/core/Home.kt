package app.webmailnotifier.core

import java.time.LocalDate
import java.time.LocalDateTime

/*
 * 앱 홈 화면(챙길 메일·메일함별 목록)에 쓰는 순수 로직. 안드로이드 API 를 쓰지 않는다(JVM 단위 테스트 대상).
 * 목록은 웹메일 화면에 떠 있던 줄(보낸 사람·제목·날짜)을 휴대폰 메모리에만 잠시 들고 있는 것이며,
 * 로그아웃하면 지운다. 외부로 보내지 않는다.
 */

/** 홈 화면 목록의 한 줄. folder: ""이면 받은메일함, 아니면 감시 메일함 이름. firstSeenAt: 처음 본 시각(ms), 0이면 처음 읽을 때부터 있던 줄. */
data class MailItem(val row: MailRow, val folder: String, val firstSeenAt: Long, val order: Int) {
    val id: String get() = "$folder|${row.key}"
}

/** 메일함별로 마지막에 읽은 목록(웹메일 첫 화면에 보이는 만큼). */
class MailStore {
    private val byFolder = LinkedHashMap<String, List<MailItem>>()

    /**
     * 한 메일함의 목록을 방금 읽은 줄로 바꾼다. 이전에 없던 줄(새로 온 메일)을 돌려준다.
     * 그 메일함을 처음 읽는 경우에는 모두 '원래 있던 줄'로 보고 빈 목록을 돌려준다.
     */
    @Synchronized
    fun update(folder: String, rows: List<MailRow>, now: Long): List<MailRow> {
        val old = byFolder[folder]
        val oldByKey = old?.associateBy { it.row.key }.orEmpty()
        val fresh = mutableListOf<MailRow>()
        val seen = HashSet<String>()
        val items = ArrayList<MailItem>(rows.size)
        for (r in rows) {
            if (!seen.add(r.key)) continue
            val prev = oldByKey[r.key]
            val first = when {
                prev != null -> prev.firstSeenAt
                old == null -> 0L
                else -> now
            }
            if (old != null && prev == null) fresh.add(r)
            items.add(MailItem(r, folder, first, items.size))
        }
        byFolder[folder] = items
        return fresh
    }

    @Synchronized fun has(folder: String): Boolean = byFolder.containsKey(folder)

    @Synchronized fun items(folder: String): List<MailItem> = byFolder[folder].orEmpty()

    @Synchronized fun all(): List<MailItem> = byFolder.values.flatten()

    @Synchronized fun find(id: String): MailItem? = byFolder.values.asSequence().flatten().firstOrNull { it.id == id }

    /** 감시 대상에서 빠진 메일함의 목록을 버린다. */
    @Synchronized
    fun retain(folders: Collection<String>) {
        byFolder.keys.retainAll { it.isEmpty() || it in folders }
    }

    @Synchronized fun clear() = byFolder.clear()

    @Synchronized fun isEmpty(): Boolean = byFolder.values.all { it.isEmpty() }
}

/** 목록의 날짜 글자("2026/12/02 09:35", "12/02 09:35", "26.12.02", "09:35", "오후 3:05")를 시각으로. */
object MailDates {
    private val full = Regex("""(\d{2,4})[/.\-](\d{1,2})[/.\-](\d{1,2})""")
    private val monthDay = Regex("""(?<!\d)(\d{1,2})[/.\-](\d{1,2})(?!\d)""")
    private val time = Regex("""(오전|오후|AM|PM)?\s*(\d{1,2}):(\d{2})""", RegexOption.IGNORE_CASE)

    fun parse(text: String, now: LocalDateTime): LocalDateTime? {
        var hour = 0
        var minute = 0
        var hasTime = false
        // 날짜 부분을 뺀 나머지에서 시각을 찾는다("26.12.02" 의 숫자를 시각으로 오인하지 않게)
        val fm = full.find(text)
        val rest = if (fm != null) text.removeRange(fm.range) else text
        time.find(rest)?.let { m ->
            var h = m.groupValues[2].toInt()
            val ap = m.groupValues[1].uppercase()
            if ((ap == "오후" || ap == "PM") && h < 12) h += 12
            if ((ap == "오전" || ap == "AM") && h == 12) h = 0
            if (h in 0..23 && m.groupValues[3].toInt() in 0..59) {
                hour = h; minute = m.groupValues[3].toInt(); hasTime = true
            }
        }
        val date: LocalDate? = when {
            fm != null -> {
                var y = fm.groupValues[1].toInt()
                if (y < 100) y += 2000
                runCatching { LocalDate.of(y, fm.groupValues[2].toInt(), fm.groupValues[3].toInt()) }.getOrNull()
            }
            else -> {
                val md = monthDay.find(time.replace(text, " "))
                if (md != null) {
                    val d = runCatching { LocalDate.of(now.year, md.groupValues[1].toInt(), md.groupValues[2].toInt()) }.getOrNull()
                    // 연도가 없는 날짜가 내일 이후로 나오면 작년 메일
                    if (d != null && d.isAfter(now.toLocalDate().plusDays(1))) d.minusYears(1) else d
                } else if (hasTime) now.toLocalDate().minusDays(if (text.contains("그제")) 2 else if (text.contains("어제")) 1 else 0) else null
            }
        }
        return date?.atTime(hour, minute)
    }

    /** 목록에 보일 짧은 시각: 오늘·어제는 "HH:mm", 그 전은 "M/d". 읽지 못한 날짜는 원래 글자. */
    fun short(text: String, now: LocalDateTime): String {
        val t = parse(text, now) ?: return text
        val days = java.time.temporal.ChronoUnit.DAYS.between(t.toLocalDate(), now.toLocalDate())
        return if (days in 0..1) "%02d:%02d".format(t.hour, t.minute) else "${t.monthValue}/${t.dayOfMonth}"
    }
}

/** 홈 화면에 그릴 한 줄(구분 머리글 또는 메일). */
sealed class HomeEntry {
    data class Header(val title: String, val count: Int, val important: Boolean) : HomeEntry()
    data class Mail(val item: MailItem, val isNew: Boolean, val reason: String?, val time: String, val pinned: Boolean) : HomeEntry()
}

object Home {
    /** 쉼표로 적은 낱말 목록을 정리한다. */
    fun parseKeywords(text: String): List<String> =
        text.split(',', '，', '\n').map { it.trim() }.filter { it.isNotEmpty() }.distinct()

    private fun squash(s: String) = s.filter { !it.isWhitespace() }.lowercase()

    /**
     * 챙길 메일인 이유. 감시 메일함에 온 메일이면 그 메일함 이름, 보낸 사람·제목에 챙길 낱말이 있으면 "낱말: …".
     * 해당 없으면 null.
     */
    fun importantReason(row: MailRow, folder: String, keywords: List<String>): String? {
        if (folder.isNotEmpty()) return folder
        val hay = squash(row.sender + " " + row.subject)
        val hit = keywords.firstOrNull { k -> squash(k).let { it.isNotEmpty() && hay.contains(it) } } ?: return null
        return "낱말: $hit"
    }

    /** 감시 메일함 이름을 화면용으로 줄인다("1 국토부" → "국토부"). */
    fun folderLabel(name: String): String =
        name.replace(Regex("""^[\-·•\s]*\d{1,2}[.)\s]+"""), "").trim().ifEmpty { name }

    /**
     * 홈 화면 목록을 만든다.
     * filter: null 전체, "" 받은메일함, 그 외 감시 메일함 이름. unreadOnly: 안읽은 메일만.
     * lastViewedAt: 홈 화면을 마지막으로 본 시각(ms) — 그 뒤에 처음 본 줄이 NEW.
     * 맨 위 '챙길 메일'에는 챙길 이유가 있는 메일 중 안읽었거나 새로 온 것을 모은다.
     */
    fun build(
        items: List<MailItem>,
        filter: String?,
        unreadOnly: Boolean,
        keywords: List<String>,
        lastViewedAt: Long,
        now: LocalDateTime,
    ): List<HomeEntry> {
        data class Row(val item: MailItem, val at: LocalDateTime?, val isNew: Boolean, val reason: String?)

        val rows = items
            .filter { filter == null || it.folder == filter }
            .filter { !unreadOnly || it.row.unread }
            .map { Row(it, MailDates.parse(it.row.date, now), it.firstSeenAt > lastViewedAt, importantReason(it.row, it.folder, keywords)) }
            // 최신 순. 날짜를 못 읽은 줄은 뒤로, 같은 시각이면 웹메일 목록 순서대로
            .sortedWith(compareByDescending<Row> { it.at != null }.thenByDescending { it.at ?: LocalDateTime.MIN }.thenBy { it.item.order })

        val out = ArrayList<HomeEntry>()
        fun mail(r: Row, pinned: Boolean) =
            HomeEntry.Mail(r.item, r.isNew, r.reason, MailDates.short(r.item.row.date, now), pinned)

        val pinned = rows.filter { it.reason != null && (it.item.row.unread || it.isNew) }
        if (pinned.isNotEmpty()) {
            out.add(HomeEntry.Header("챙길 메일", pinned.size, true))
            pinned.forEach { out.add(mail(it, true)) }
        }
        val pinnedIds = pinned.map { it.item.id }.toHashSet()
        val today = now.toLocalDate()
        fun section(r: Row): String = when (r.at?.toLocalDate()) {
            null -> "이전"
            today -> "오늘"
            today.minusDays(1) -> "어제"
            else -> if (r.at.toLocalDate().isAfter(today)) "오늘" else "이전"
        }
        var current: String? = null
        val rest = rows.filter { it.item.id !in pinnedIds }
        val counts = rest.groupingBy { section(it) }.eachCount()
        for (r in rest) {
            val s = section(r)
            if (s != current) {
                out.add(HomeEntry.Header(s, counts[s] ?: 0, false))
                current = s
            }
            out.add(mail(r, false))
        }
        return out
    }

    /** '전체' 칩에 붙일 새 메일 수(홈을 마지막으로 본 뒤 처음 본 줄). */
    fun newCount(items: List<MailItem>, lastViewedAt: Long): Int = items.count { it.firstSeenAt > lastViewedAt }
}
