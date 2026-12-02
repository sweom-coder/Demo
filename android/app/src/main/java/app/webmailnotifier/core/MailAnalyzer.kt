package app.webmailnotifier.core

import org.json.JSONObject

/*
 * Windows 버전(windows/WebmailNotifier/MailAnalyzer.cs)을 그대로 옮긴 순수 로직.
 * 안드로이드 API를 쓰지 않으므로 JVM 단위 테스트로 검증한다(org.json 만 사용).
 */

enum class CheckStatus { Ok, LoginRequired, NotFound, Error }

/** Haystack 안에서 한 프레임 텍스트가 차지하는 구간. path 는 "0", "0.1" 처럼 frames 인덱스 경로. */
data class FrameRange(val path: String, val url: String, val start: Int, val end: Int)

/** 웹메일 화면에서 뽑아낸 내용. pwVisible: 보이는 비밀번호 입력칸, pwAny: 숨은 것 포함. */
data class PageSnapshot(
    val url: String,
    val title: String,
    val text: String,
    val pwVisible: Boolean,
    val pwAny: Boolean,
    val frames: List<FrameRange>? = null,
    val folderTree: String = "",
)

data class CheckResult(val status: CheckStatus, val count: Int, val message: String)

/** framePath/frameUrl: 숫자가 들어 있던 프레임(새로고침 대상). 최상위 문서면 빈 값. */
data class Candidate(
    val label: String,
    val pattern: String,
    val index: Int,
    val count: Int,
    val framePath: String = "",
    val frameUrl: String = "",
)

/** 알림 기준(Analyze 에 필요한 설정만). */
data class Criteria(
    val countRegex: String = "",
    val countIndex: Int = 0,
    val missingAsZero: Boolean = true,
    val loginUrlKeyword: String = "",
)

object MailAnalyzer {

    private val nonFolderLines = setOf(
        "메일쓰기", "내게쓰기", "메일쓰기 내게쓰기", "골라보기", "골라보 기", "골라보", "수신확인", "✔수신확인", "내 메일함", "공유폴더",
        "사용자 검색", "환경설정", "도움말", "faq", "웹메일", "주소록", "웹폴더", "로그아웃",
    )

    private fun isNonFolder(name: String) =
        name.lowercase() in nonFolderLines || name.replace(" ", "").lowercase() in nonFolderLines

    private val inboxHeader = Regex("""받은\s*(메일|편지)함\s*\d*\s*/\s*[\d,]+\s*통""")

    /** 지금 화면의 메일 목록이 받은메일함인지(목록 머리글 "받은메일함 33/1077통" 꼴). */
    fun inboxListShown(page: PageSnapshot): Boolean = inboxHeader.containsMatchIn(haystack(page))

    /** 받은메일함 목록이 들어 있는 하위 프레임(목록만 새로고침할 때 사용). 최상위 문서면 null. */
    fun inboxListFrame(page: PageSnapshot): FrameRange? {
        val hay = haystack(page)
        return page.frames?.lastOrNull { it.path.isNotEmpty() && inboxHeader.containsMatchIn(slice(hay, it)) }
    }

    private val listHeader = Regex("""(?m)^[^\S\n]*([^\n/]{1,40}?)[^\S\n]*\d*[^\S\n]*/[^\S\n]*[\d,]+[^\S\n]*통""")

    /**
     * 지금 화면의 메일 목록이 그 메일함의 것인지. 목록 머리글("국토부 2/15통" 꼴)의 이름으로 가린다.
     * true 맞음, false 다른 메일함, null 머리글을 찾지 못해 알 수 없음.
     */
    fun folderListShown(page: PageSnapshot, folderName: String): Boolean? {
        val want = Home.folderLabel(folderName).filter { !it.isWhitespace() }
        if (want.isEmpty()) return null
        val names = listHeader.findAll(haystack(page)).map { m -> m.groupValues[1].filter { !it.isWhitespace() } }.filter { it.isNotEmpty() }.toList()
        if (names.isEmpty()) return null
        return names.any { it == want || it.endsWith(want) }
    }

    /** 웹메일의 메일함 화면인지(메일함 영역이 보이거나 받은/보낸 메일함 글자가 있음). */
    fun looksLikeWebmail(page: PageSnapshot): Boolean =
        page.folderTree.isNotBlank() || Regex("""(받은|보낸)\s*(메일|편지)함""").containsMatchIn(haystack(page))

    private fun slice(hay: String, f: FrameRange): String =
        hay.substring(f.start.coerceAtMost(hay.length), minOf(f.end, hay.length).coerceAtLeast(f.start.coerceAtMost(hay.length)))

    private val sentBox = Regex("""보낸\s*(메일|편지)함""")

    /** 메일함 목록 영역의 텍스트. 화면에서 잘라낸 영역(folderTree)이 있으면 그것, 없으면 '보낸메일함'이 있는 프레임. */
    fun folderScope(page: PageSnapshot): String {
        if (page.folderTree.isNotBlank()) return page.folderTree
        val hay = haystack(page)
        val tree = page.frames?.firstOrNull { sentBox.containsMatchIn(slice(hay, it)) }
        return if (tree == null) page.text else slice(hay, tree)
    }

    private val noise = Regex(
        """^\d+(\.\d+)?\s?(B|KB|MB|GB)$""" +
            """|^\d{4}[/.\-]\d{1,2}[/.\-]\d{1,2}""" +
            """|@|<|>""" +
            """|처음\s*이전|다음\s*마지막""" +
            """|\s삭제$""" +
            """|님$""" +
            """|메일함\s*(관리|추가)""" +
            """|^(중요|안\s*읽은|읽은|첨부|내게\s*쓴|보낸\s*사람)\s*메일""" +
            """|^새창\s*쓰기$|^기본\s*메일$""" +
            """|메일\s*쓰기|내게\s*쓰기|^골라\s*보\s*기""",
        RegexOption.IGNORE_CASE,
    )

    /** 메일함이 아닌 줄: 메일 크기·날짜·메일주소·페이지 번호·"…삭제"·"…님"·골라보기·메일함 관리 버튼 등. */
    fun isNoiseLine(line: String): Boolean = noise.containsMatchIn(line.trim())

    /**
     * 메일함 목록에서 메일함 이름과 안읽은 수를 뽑는다.
     * "- 1 국토부", "받은메일함 33", 숫자가 다음 줄에 따로 있는 배지 형태를 모두 처리.
     */
    fun listFolders(page: PageSnapshot): List<Pair<String, Int>> {
        var text = folderScope(page)
        if (page.folderTree.isBlank()) {
            val m0 = Regex("""(^|\n)[^\S\n]*받은\s*(메일|편지)함""").find(text)
            if (m0 != null) text = text.substring(m0.range.first)
        }
        val result = mutableListOf<Pair<String, Int>>()
        for (raw in text.split('\n')) {
            val line = raw.trim().trimStart('-', '·', '•', '▶', '▷', '+', '└', '├', ' ', '\t')
            if (line.isEmpty()) continue
            if (Regex("""^\(?\d{1,5}\)?$""").matches(line)) {
                if (result.isNotEmpty() && result.last().second == 0)
                    result[result.size - 1] = result.last().first to line.trim('(', ')').toInt()
                continue
            }
            if (line.length > 30 || line.contains('|') || line.contains("GB") || line.contains('%') ||
                line.contains("Copyright", ignoreCase = true) || isNoiseLine(line)
            ) continue

            var count = 0
            var name = line
            val m = Regex("""^(.*?\S)\s*\(?(\d{1,5})\)?$""").find(line)
            if (m != null && !Regex("""^\d+$""").matches(m.groupValues[1])) {
                name = m.groupValues[1].trim()
                count = m.groupValues[2].toInt()
            }
            name = name.replace(Regex("""\s*✔?\s*수신\s*확인$"""), "")
            name = name.replace(Regex("""\s+"""), " ").trim()
            if (name.length < 2 || isNonFolder(name) || isNoiseLine(name)) continue
            if (result.any { it.first == name }) continue
            result.add(name to count)
        }
        return result
    }

    /**
     * 키워드(메일함 이름) 뒤의 안읽은 메일 수 패턴.
     * ① 같은 줄에서 최대 10자 안에 나오는 숫자(뒤에 숫자·/·.·: 가 붙으면 제외 — "33/1077통", 날짜 방지)
     * ② 바로 다음 줄에 숫자만 단독으로 있는 경우(배지 형태).
     */
    fun countPatternFor(keywordRegex: String): String =
        keywordRegex + """(?:[^\d\n]{0,10}?(\d{1,5})\)?(?![\d./:])|[^\S\n]*\n[^\S\n]*\(?(\d{1,5})\)?[^\S\n]*(?=\n|$))"""

    fun folderNamePattern(folderName: String): String =
        folderName.filter { !it.isWhitespace() }.map { Regex.escape(it.toString()) }.joinToString("""\s*""")

    fun folderPattern(folderName: String): String = countPatternFor(folderNamePattern(folderName))

    /** 메일함 안읽은 수. 메일함 이름은 보이는데 숫자가 없으면 0, 이름 자체가 안 보이면 null. */
    fun extractFolderCount(page: PageSnapshot, folderName: String, framePath: String): Int? {
        if (folderName.isBlank()) return null
        val hay = haystack(page)
        val scope: String = when {
            page.folderTree.isNotBlank() -> page.folderTree
            framePath.isNotEmpty() -> {
                val fr = page.frames?.firstOrNull { it.path == framePath } ?: return null
                slice(hay, fr)
            }
            else -> {
                val tree = page.frames?.firstOrNull { sentBox.containsMatchIn(slice(hay, it)) }
                if (tree == null) hay else slice(hay, tree)
            }
        }
        val m = Regex(folderPattern(folderName)).find(scope)
        if (m != null) return firstNumber(m)
        return if (Regex(folderNamePattern(folderName)).containsMatchIn(scope)) 0 else null
    }

    private fun firstNumber(m: MatchResult): Int? {
        for (i in 1 until m.groups.size) {
            val g = m.groups[i] ?: continue
            g.value.toIntOrNull()?.let { return it }
        }
        return m.value.filter { it.isDigit() }.toIntOrNull()
    }

    /** evaluateJavascript 결과(JSON)를 PageSnapshot 으로. */
    fun parseScriptResult(json: String?): PageSnapshot {
        if (json.isNullOrBlank() || json == "null") throw IllegalStateException("페이지 내용을 읽지 못했습니다.")
        val r = JSONObject(json)
        fun str(o: JSONObject, k: String) = if (o.has(k) && o.get(k) is String) o.getString(k) else ""
        fun b(k: String) = r.optBoolean(k, false)

        val title = str(r, "t")
        val baseOffset = title.length + 1 // haystack = title + "\n" + text
        val sb = StringBuilder()
        val ranges = mutableListOf<FrameRange>()
        val frames = r.optJSONArray("f")
        if (frames != null) {
            for (i in 0 until frames.length()) {
                val fr = frames.getJSONObject(i)
                sb.append('\n')
                val start = baseOffset + sb.length
                sb.append(str(fr, "x"))
                ranges.add(FrameRange(str(fr, "p"), str(fr, "u"), start, baseOffset + sb.length))
            }
        } else {
            sb.append('\n').append(str(r, "b"))
        }
        val tree = r.optJSONObject("tree")
        val folderTree = if (tree != null) str(tree, "x") else ""
        return PageSnapshot(str(r, "u"), title, sb.toString(), b("pv"), b("pa"), ranges, folderTree)
    }

    fun haystack(p: PageSnapshot): String = p.title + "\n" + p.text

    fun frameAt(p: PageSnapshot, idx: Int): FrameRange? =
        p.frames?.firstOrNull { idx >= it.start && idx < maxOf(it.end, it.start + 1) }

    fun isValidPattern(pattern: String): Boolean =
        pattern.isBlank() || runCatching { Regex(pattern) }.isSuccess

    fun extractCount(page: PageSnapshot, pattern: String, index: Int): Int? {
        if (pattern.isBlank()) return null
        val re = runCatching { Regex(pattern) }.getOrNull() ?: return null
        val m = re.findAll(haystack(page)).drop(maxOf(0, index)).firstOrNull() ?: return null
        return firstNumber(m)
    }

    fun analyze(page: PageSnapshot, s: Criteria): CheckResult {
        val kw = s.loginUrlKeyword.trim()
        if (page.pwVisible || (kw.isNotEmpty() && page.url.contains(kw, ignoreCase = true)))
            return CheckResult(CheckStatus.LoginRequired, -1, "로그인이 필요합니다.")

        extractCount(page, s.countRegex, s.countIndex)?.let { n ->
            return CheckResult(CheckStatus.Ok, n, "안읽은 메일 ${n}통")
        }
        if (page.pwAny) return CheckResult(CheckStatus.LoginRequired, -1, "로그인이 필요합니다.")
        if (!looksLikeWebmail(page))
            return CheckResult(CheckStatus.Error, -1, "웹메일 화면을 읽지 못했습니다(연결 끊김 등).")
        if (s.countRegex.isBlank())
            return CheckResult(CheckStatus.NotFound, -1, "알림 기준이 없습니다. 받은메일함 화면에서 [알림 기준 찾기]를 실행하세요.")
        if (s.missingAsZero) return CheckResult(CheckStatus.Ok, 0, "안읽은 메일 0통 (숫자 표시 없음)")
        return CheckResult(CheckStatus.NotFound, -1, "화면에서 안읽은 메일 수를 찾지 못했습니다.")
    }

    private val keywords = listOf(
        """안\s*읽은\s*메일""", """안\s*읽은""", """읽지\s*않은""", """받은\s*편지함""", """받은\s*메일함""",
        """새\s*메일""", """새\s*편지""", "미확인", "미열람", "(?i:unread)", "(?i:inbox)",
    )

    /** 현재 화면에서 '안읽은 메일 수'로 쓸 만한 후보를 찾는다. */
    fun findCandidates(page: PageSnapshot): List<Candidate> {
        val hay = haystack(page)
        val result = mutableListOf<Candidate>()
        val seenPos = mutableSetOf<Int>()

        fun make(label: String, pattern: String, index: Int, count: Int, pos: Int): Candidate {
            val fr = frameAt(page, pos)
            val where = if (fr == null || fr.path == "") "" else "   [프레임 ${fr.path}: ${fr.url}]"
            return Candidate(label + where, pattern, index, count, fr?.path ?: "", fr?.url ?: "")
        }

        val titlePattern = """\((\d{1,5})\)"""
        Regex(titlePattern).find(page.title)?.let { tm ->
            result.add(Candidate("창 제목: ${shorten(page.title, 50)}", titlePattern, 0, tm.groupValues[1].toInt()))
            seenPos.add(tm.range.first)
        }

        for (kw in keywords) {
            val pattern = countPatternFor(kw)
            val re = runCatching { Regex(pattern) }.getOrNull() ?: continue
            var i = 0
            for (m in re.findAll(hay)) {
                if (i >= 5) break
                if (seenPos.add(m.range.first)) {
                    val label = m.value.replace(Regex("""\s+"""), " ").trim()
                    result.add(make(label, pattern, i, firstNumber(m) ?: 0, m.range.first))
                }
                i++
            }
        }
        return result
    }

    /** 공단 웹메일 구조 기준 자동 기준: 메일함 목록 프레임의 '받은메일함 N'. */
    fun autoInboxCandidate(page: PageSnapshot): Candidate? =
        findCandidates(page).firstOrNull {
            it.framePath != "" && (it.label.startsWith("받은메일함") || it.label.startsWith("받은편지함"))
        }

    /**
     * 지정한 하위 프레임만 새로고침하는 스크립트. 최상위 문서는 절대 새로고침하지 않으며(강제 로그아웃 방지),
     * 프레임이 그 사이 다른 화면으로 바뀌었거나 메일 작성 편집기가 열려 있으면 건드리지 않는다.
     */
    fun buildReloadFrameJs(framePath: String, expectedPathname: String): String =
        "(function(p,u){" +
            "if(!p)return false;var w=window,parts=p.split('.');" +
            "for(var i=0;i<parts.length;i++){w=w.frames[+parts[i]];if(!w)return false;}" +
            "if(w===window)return false;" +
            "function editing(x,d){try{var doc=x.document;" +
            "if(doc.designMode==='on'||(doc.body&&doc.body.isContentEditable))return true;" +
            "var t=doc.querySelectorAll('textarea,[contenteditable=\"\"],[contenteditable=true]');" +
            "for(var k=0;k<t.length;k++){var r=t[k].getBoundingClientRect();if(r.width>0&&r.height>0)return true;}" +
            "if(d<4)for(var j=0;j<x.frames.length;j++)if(editing(x.frames[j],d+1))return true;" +
            "}catch(e){}return false;}" +
            "try{if(u&&w.location.pathname!==u)return false;if(editing(w,0))return 'editing';w.location.reload();return true;}catch(e){return false;}" +
            "})(" + JSONObject.quote(framePath) + "," + JSONObject.quote(expectedPathname) + ")"

    private fun shorten(s: String, max: Int) = if (s.length <= max) s else s.substring(0, max) + "…"
}
