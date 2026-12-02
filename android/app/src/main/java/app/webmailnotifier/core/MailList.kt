package app.webmailnotifier.core

import org.json.JSONArray

/** 메일 목록의 한 줄(보낸 사람·제목·날짜). unread: 굵게 표시 등 안읽음으로 보이는지. */
data class MailRow(val sender: String, val subject: String, val date: String, val unread: Boolean) {
    val key: String get() = "$date|$sender|$subject"
}

/**
 * 화면의 메일 목록에서 보낸 사람·제목을 읽는다(windows/WebmailNotifier/MailList.cs 이식).
 * 메일을 열거나 읽음 처리하지 않고, 이미 화면에 보이는 글자만 읽는다. 스크립트는 assets/js/read_rows.js.
 */
object MailList {
    private val dateRe = Regex("""\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}\s+\d{1,2}:\d{2}""")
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

    /** 칸 목록(없으면 줄바꿈·탭으로 나눈 글자)에서 날짜 바로 앞 칸을 제목, 그 앞 칸을 보낸 사람으로 본다. */
    fun parseRow(text: String, cells: List<String>, unread: Boolean): MailRow? {
        val parts = (if (cells.size >= 3) cells else text.split('\t', '\n'))
            .map { clean(it) }.filter { it.isNotEmpty() }
        val di = parts.indexOfFirst { dateRe.containsMatchIn(it) }
        if (di < 0) return null
        val date = dateRe.find(parts[di])!!.value
        fun meaningful(p: String) = p.length > 1 && !dateRe.containsMatchIn(p) && !sizeRe.matches(p)

        val before = parts.take(di).filter { meaningful(it) }
        if (before.size >= 2) return MailRow(before[before.size - 2], before[before.size - 1], date, unread)

        val rest = parts.filter { meaningful(it) }
        if (rest.isEmpty()) return null
        var si = 0
        for (i in 1 until rest.size) if (rest[i].length > rest[si].length) si = i
        val sender = if (si > 0) rest[si - 1] else if (rest.size > 1) rest[1] else ""
        return MailRow(sender, rest[si], date, unread)
    }

    private fun clean(s: String): String =
        s.replace(Regex("""\s+"""), " ").trim().replace(Regex("""\s*삭제$"""), "").trim()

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

    /** 메일주소 꼴을 빼고 이름만("김정기 <jkkim@…>" → "김정기"). 이름이 없으면 주소 앞부분. */
    fun nameOnly(sender: String): String {
        var name = sender.replace(Regex("""\s*<[^>]*>?\s*$"""), "").trim().trim('"')
        if (name.isEmpty() || name.contains('@')) name = name.split('@')[0]
        return name.ifEmpty { "(알 수 없음)" }
    }
}
