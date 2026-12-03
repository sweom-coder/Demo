package app.webmailnotifier.core

import org.json.JSONArray

/** 메일 목록의 한 줄(보낸 사람·제목·날짜). unread: 굵게 표시 등 안읽음으로 보이는지. */
data class MailRow(val sender: String, val subject: String, val date: String, val unread: Boolean) {
    /**
     * 같은 메일인지 가리는 열쇠. 날짜 대신 시:분만 쓴다 — 오늘 온 메일이 "09:35"로 보이다가
     * 다음 날 "2026/12/02 09:35"로 바뀌어도 같은 메일로 보기 위함(시각이 없으면 날짜 전체).
     */
    val key: String get() = "${timeOf(date)}|$sender|$subject"

    private companion object {
        val timeRe = Regex("""(오전|오후|AM|PM)?\s*(\d{1,2}):(\d{2})""", RegexOption.IGNORE_CASE)

        fun timeOf(date: String): String {
            val m = timeRe.find(date) ?: return date
            var h = m.groupValues[2].toInt()
            val ap = m.groupValues[1].uppercase()
            if ((ap == "오후" || ap == "PM") && h < 12) h += 12
            if ((ap == "오전" || ap == "AM") && h == 12) h = 0
            return "%02d:%s".format(h, m.groupValues[3])
        }
    }
}

/**
 * 화면의 메일 목록에서 보낸 사람·제목을 읽는다(windows/WebmailNotifier/MailList.cs 이식).
 * 메일을 열거나 읽음 처리하지 않고, 이미 화면에 보이는 글자만 읽는다. 스크립트는 assets/js/read_rows.js.
 */
object MailList {
    // 날짜 칸: "2026/12/02 09:35", "26.12.02 09:35", "12/02 09:35", "2026-12-02", "09:35", "오후 3:05"
    private const val DATE_CORE =
        """(?:\d{2,4}[/.\-]\d{1,2}[/.\-]\d{1,2}\.?(?:\s*\(?[월화수목금토일]\)?)?(?:\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)?""" +
            """|\d{1,2}[/.\-]\d{1,2}\s+(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?""" +
            """|(?:오전|오후|AM|PM)?\s*\d{1,2}:\d{2}(?::\d{2})?)"""

    /** 칸 전체가 날짜·시각인 경우(제목 속 "14:00 회의" 같은 글자와 구분). */
    private val dateCellRe = Regex("^(?:(?:오늘|어제|그제)\\s*)?$DATE_CORE$", RegexOption.IGNORE_CASE)

    /** 칸 안 어딘가에 연-월-일 + 시:분이 있는 경우(칸이 합쳐진 화면). */
    private val dateInRe = Regex("""\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}\s+\d{1,2}:\d{2}""")
    private val sizeRe = Regex("""^\d+(\.\d+)?\s?(B|KB|MB|GB)$""", RegexOption.IGNORE_CASE)

    fun parse(json: String?): List<MailRow> {
        val list = mutableListOf<MailRow>()
        if (json.isNullOrBlank() || json == "null") return list
        val arr = runCatching { JSONArray(json) }.getOrNull() ?: return list
        for (i in 0 until arr.length()) {
            val r = arr.optJSONObject(i) ?: continue
            val text = r.optString("t", "")
            val c = r.optJSONArray("c")
            val cells = if (c != null) (0 until c.length()).map { c.optString(it, "") } else emptyList()
            val unread = r.optBoolean("u", false)
            parseRow(text, cells, unread)?.let { list.add(it) }
        }
        return list
    }

    /**
     * 칸 목록(없으면 줄바꿈·탭으로 나눈 글자)에서 날짜 앞의 두 칸을 보낸 사람·제목으로 본다.
     * 줄마다 제목 바로 뒤에 '삭제' 버튼이 붙는 화면에서는 그 버튼 앞 칸을 제목으로 삼는다(보낸 사람·제목의 순서가 달라도 맞게).
     */
    fun parseRow(text: String, cells: List<String>, unread: Boolean): MailRow? {
        val marked = mutableListOf<Pair<String, Boolean>>()   // 글자, 바로 뒤에 '삭제' 버튼이 있었는지
        for (raw in if (cells.size >= 3) cells else text.split('\t', '\n')) {
            val r = raw.replace(wsRe, " ").trim()
            if (r.isEmpty()) continue
            if (r == "삭제") { if (marked.isNotEmpty()) marked[marked.lastIndex] = marked.last().first to true; continue }
            val c = clean(r)
            if (c.isNotEmpty()) marked.add(c to (c != r))
        }
        val parts = marked.map { it.first }
        // 날짜 칸: 칸 전체가 날짜·시각인 것을 먼저, 없으면 칸 안에 '연-월-일 시:분'이 들어 있는 것
        var di = parts.indexOfFirst { dateCellRe.matches(it) }
        val date: String
        if (di >= 0) date = parts[di]
        else {
            di = parts.indexOfFirst { dateInRe.containsMatchIn(it) }
            if (di < 0) return null
            date = dateInRe.find(parts[di])!!.value
        }
        fun meaningful(p: String) = p.length > 1 && !dateCellRe.matches(p) && !dateInRe.containsMatchIn(p) && !sizeRe.matches(p)   // ☆·아이콘 칸 제외

        val before = marked.take(di).filter { meaningful(it.first) }
        if (before.size >= 2) {
            val hi = before.indexOfLast { it.second }
            if (hi >= 0) return MailRow(before[if (hi > 0) hi - 1 else 1].first, before[hi].first, date, unread)
            return MailRow(before[before.size - 2].first, before[before.size - 1].first, date, unread)
        }

        val rest = parts.filter { meaningful(it) }
        if (rest.isEmpty()) return null
        var si = 0
        for (i in 1 until rest.size) if (rest[i].length > rest[si].length) si = i
        val sender = if (si > 0) rest[si - 1] else if (rest.size > 1) rest[1] else ""
        return MailRow(sender, rest[si], date, unread)
    }

    private val wsRe = Regex("""\s+""")

    private fun clean(s: String): String =
        s.replace(wsRe, " ").trim().replace(Regex("""\s*삭제$"""), "").trim()

    /** 이번에 새로 들어온 메일 줄. 처음 보는 줄 중 안읽음 표시가 있는 것을 우선하고, 늘어난 수만큼만(최대 5). */
    fun findNew(rows: List<MailRow>, seenKeys: Set<String>, increase: Int): List<MailRow> {
        if (increase <= 0 || seenKeys.isEmpty()) return emptyList()
        val unseen = rows.filter { it.key !in seenKeys }
        val preferred = unseen.filter { it.unread }
        return (if (preferred.isNotEmpty()) preferred else unseen).take(minOf(increase, 5))
    }

    /** 본 메일 기록 갱신(최근 300개만 유지). */
    fun remember(seen: List<String>, rows: List<MailRow>): List<String> =
        (rows.map { it.key } + seen).distinct().take(300)

    fun short(s: String, max: Int) = if (s.length <= max) s else s.substring(0, max) + "…"

    private val bracketAddrRe = Regex("""<\s*([^<>|\s"]+@[^<>|\s"]+)""")
    private val bareAddrRe = Regex("""([^<>|\s",;]+@[^<>|\s",;]+)""")

    /** 보낸 사람 글자에서 메일주소만("김정기 <jkkim@…|한국>" → "jkkim@…"). 주소가 없으면 "". */
    fun addressOnly(sender: String): String =
        (bracketAddrRe.find(sender) ?: bareAddrRe.find(sender))?.groupValues?.get(1) ?: ""

    /** 메일주소 꼴을 빼고 이름만("김정기 <jkkim@…>" → "김정기"). 이름이 없으면 주소 앞부분. */
    fun nameOnly(sender: String): String {
        var name = sender.replace(Regex("""\s*<[^>]*>?\s*$"""), "").trim().trim('"')
        if (name.isEmpty() || name.contains('@')) name = name.split('@')[0]
        return name.ifEmpty { "(알 수 없음)" }
    }
}
