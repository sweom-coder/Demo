package app.webmailnotifier

import android.content.Context
import android.os.Build
import android.webkit.WebSettings
import app.webmailnotifier.core.MailAnalyzer
import app.webmailnotifier.core.MailList
import org.json.JSONArray
import org.json.JSONObject

/**
 * 읽기 진단: 앱이 지금 웹메일 화면을 어떻게 보고 있는지 글로 정리한다(홈 목록이 비거나 메일함·메일이 안 열릴 때 원인을 찾는 용도).
 * 화면의 글자는 스크립트(assets/js/diagnose.js)에서 가린다 — 보낸 사람·제목·메일 주소는 남지 않고 화면 구조와 날짜·크기·숫자 모양만 남는다.
 * 아무것도 누르거나 바꾸지 않으며, 만든 글은 사용자가 직접 복사할 때만 앱 밖으로 나간다.
 */
object Diagnose {
    private fun JSONArray?.strings(): List<String> = if (this == null) emptyList() else (0 until length()).map { optString(it) }

    suspend fun report(ctx: Context): String {
        val prefs = Prefs(ctx)
        val sb = StringBuilder()
        fun line(s: String = "") { sb.append(s).append('\n') }
        val version = runCatching { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName }.getOrNull() ?: "?"
        val chrome = runCatching { Regex("""Chrome/[\d.]+""").find(WebSettings.getDefaultUserAgent(ctx))?.value }.getOrNull() ?: "WebView ?"
        line("[업무메일 알리미 읽기 진단] $version · Android ${Build.VERSION.RELEASE} · $chrome")
        line("(보낸 사람·제목·주소는 가렸습니다: 한글→가, 영문→a, 긴 숫자→0)")
        line()
        line("■ 상태")
        line("  로그인 " + (if (prefs.loginAt != null) "됨" else "안 됨") + " · 웹메일 화면 보는 중 ${WebHolder.userOnWeb} · 확인 간격 ${prefs.intervalMin}분 · 로딩 대기 ${prefs.renderWaitSec}초")
        line("  알림 기준: 프레임 \"${prefs.refreshFramePath}\" ${prefs.refreshFrameUrl} · 받은메일함 ${prefs.lastCount}통 · 따로 알릴 메일함 ${prefs.folders} ${prefs.folderCounts}")
        val store = MailService.store
        line("  앱이 들고 있는 목록: 받은메일함 " + (if (store.has("")) "${store.items("").size}줄" else "읽은 적 없음") +
            prefs.folders.joinToString("") { " · $it " + (if (store.has(it)) "${store.items(it).size}줄" else "읽은 적 없음") })
        MailService.readProblem.forEach { (k, v) -> line("  읽지 못한 까닭(${k.ifEmpty { "받은메일함" }}): $v") }
        line()
        line("■ 마지막 확인 기록")
        if (MailService.readLog.isEmpty()) line("  (없음)") else MailService.readLog.forEach { line("  - $it") }
        line()
        line("■ 지금 웹메일 화면")
        if (!WebHolder.exists()) { line("  웹메일 화면이 없습니다."); return sb.toString() }

        val page = runCatching { MailAnalyzer.parseScriptResult(WebHolder.eval(Js.get(ctx, "extract"))) }.getOrNull()
        if (page == null) line("  화면 글자를 읽지 못했습니다(extract 응답 없음).")
        else {
            line("  받은메일함 머리글 인식 " + (if (MailAnalyzer.inboxListShown(page)) "됨(전체 ${MailAnalyzer.inboxTotal(page)}통)" else "안 됨") +
                " · 비밀번호 칸 " + (if (page.pwVisible) "보임" else "없음") + " · 메일함 목록 " + (if (page.folderTree.isNotBlank()) "찾음" else "못 찾음"))
            prefs.folders.forEach { f ->
                line("  '$f' 안읽은 수 ${MailAnalyzer.extractFolderCount(page, f, prefs.refreshFramePath)} · 머리글 인식 ${MailAnalyzer.folderListShown(page, f)}")
            }
        }

        val rawRows = WebHolder.eval(Js.call(ctx, "read_rows"))
        val parsed = runCatching { MailList.parse(rawRows) }.getOrDefault(emptyList())
        val rawCount = runCatching { if (rawRows.isNullOrBlank() || rawRows == "null") -1 else JSONArray(rawRows).length() }.getOrDefault(-1)
        if (rawRows?.trim('"') == "mailview") line("  목록 줄: 메일 한 통을 열어 둔 화면이라 읽지 않음")
        else line("  목록 줄: 화면에서 찾은 줄 " + (if (rawCount < 0) "응답 없음" else "${rawCount}개") + " · 해석한 줄 ${parsed.size}개")
        parsed.take(3).forEachIndexed { i, m ->
            line("    해석 ${i + 1}: 보낸 사람 ${m.sender.length}자 · 제목 ${m.subject.length}자 · 날짜 \"${m.date}\" · " + (if (m.unread) "안읽음" else "읽음"))
        }

        val raw = WebHolder.eval(Js.call(ctx, "diagnose", prefs.folders.joinToString(",")))
        val d = runCatching { JSONObject(raw ?: "") }.getOrNull()
        if (d == null) { line("  화면 구조를 읽지 못했습니다(diagnose 응답: ${raw?.take(80)})."); return sb.toString() }
        line("  화면 ${d.optInt("vw")}x${d.optInt("vh")} · 표시 ${d.optString("vis")} · 주소 ${d.optString("top")} · 작성 중 판정: " + d.optString("editing").ifEmpty { "아님" })
        d.optJSONObject("login")?.let { line("  로그인 칸: 아이디 ${it.optString("idType")}/${it.optString("idName")} · 비밀번호 ${it.optString("pwName")}") }
        line("  프레임")
        val frames = d.optJSONArray("frames")
        if (frames != null) for (i in 0 until frames.length()) {
            val f = frames.optJSONObject(i) ?: continue
            line("    [${f.optString("p")}] ${f.optString("u")} · 글자 ${f.optInt("len")} · 요소 ${f.optInt("els")} · tr ${f.optInt("tr")} · li ${f.optInt("li")}" +
                (if (f.has("box")) " · ${f.optString("box")}" else "") + (if (f.optBoolean("dm")) " · designMode" else "") +
                (if (f.optInt("pw") > 0) " · 비밀번호 칸 ${f.optInt("pw")}" else "") +
                f.optJSONArray("ta").strings().let { if (it.isEmpty()) "" else " · 글 칸 $it" })
        }
        line("  머리글 후보(숫자/숫자가 있는 줄)")
        d.optJSONArray("headers").strings().ifEmpty { listOf("(없음)") }.forEach { line("    $it") }
        val tree = d.optJSONObject("tree")
        if (tree == null) line("  메일함 목록: 못 찾음")
        else {
            line("  메일함 목록: 프레임 [${tree.optString("p")}] ${tree.optString("at")} · 글자 ${tree.optInt("len")}")
            tree.optJSONArray("lines").strings().forEach { line("    $it") }
        }
        line("  줄 찾기: 크기+날짜 방식 ${d.optInt("strict")}개 · 날짜 칸 방식 ${d.optInt("loose")}개" +
            (if (d.has("strictErr")) " · 오류 ${d.optString("strictErr")}" else "") + (if (d.has("looseErr")) " · 오류 ${d.optString("looseErr")}" else ""))
        val rows = d.optJSONArray("rows")
        if (rows != null) for (i in 0 until rows.length()) {
            val r = rows.optJSONObject(i) ?: continue
            line("    줄 ${i + 1}: ${r.optString("at")} · 칸 ${r.optInt("n")}개 · " + (if (r.optBoolean("u")) "안읽음" else "읽음"))
            val cells = r.optJSONArray("c").strings()
            line("      " + (if (cells.isEmpty()) r.optString("t") else cells.joinToString(" ¦ ")))
            r.optString("leaf").takeIf { it.isNotEmpty() }?.let { line("      날짜·크기가 든 곳: $it") }
        }
        d.optJSONArray("shape").strings().let { if (it.isNotEmpty()) { line("  첫 줄의 모양"); it.forEach { s -> line("    $s") } } }
        d.optJSONArray("kinds").strings().let { if (it.isNotEmpty()) { line("  줄의 종류(읽음·안읽음 표시 단서)"); it.forEach { s -> line("    $s") } } }
        if (d.has("shapeErr")) line("  줄 모양 읽기 오류: ${d.optString("shapeErr")}")
        d.optJSONObject("mail")?.let { m ->
            line("  메일 읽기 화면: 이름표 ${m.optString("from")}")
            line("    메일 영역 ${m.optString("pane")} · 폭 ${m.optInt("paneW")}/${m.optInt("docW")} · 읽기 맞춤 " + (if (m.optBoolean("on")) "켜짐" else "꺼짐"))
            m.optJSONArray("shape").strings().forEach { s -> line("    $s") }
        }
        d.optJSONObject("read")?.let { r ->
            line("  앱 읽기 화면(지금 화면에서 본문 가져오기): 결과 ${r.optString("st")}" + (if (r.optString("mode").isEmpty()) "" else " · 방식 ${r.optString("mode")}") +
                " · 이름표 ${r.optInt("labels")}개 · 보낸 사람 ${r.optInt("from")}자 · 받는 사람 ${r.optInt("to")}자 · 참조 ${r.optInt("cc")}자" +
                " · 본문 글자 ${r.optInt("text")} · HTML ${r.optInt("html")} · 그림 ${r.optInt("imgs")} · 틀 ${r.optInt("frames")}" +
                (if (r.optBoolean("pending")) " · 불러오는 중" else "") + (if (r.optBoolean("cut")) " · 잘림" else ""))
        }
        if (d.has("readErr")) line("  앱 읽기 화면 오류: ${d.optString("readErr")}")
        d.optJSONArray("words").strings().let { if (it.isNotEmpty()) { line("  읽기 화면의 이름표·버튼 낱말이 있는 곳"); it.forEach { s -> line("    $s") } } }
        if (MailService.lastRead.isNotEmpty()) line("  마지막으로 앱 화면에 가져온 결과: ${MailService.lastRead}")
        val near = d.optJSONArray("near")
        if (near != null && near.length() > 0) {
            line("  크기·날짜가 적힌 곳 주변(줄을 못 찾았을 때)")
            for (i in 0 until near.length()) {
                val n = near.optJSONObject(i) ?: continue
                line("    ${n.optString("at")} \"${n.optString("t")}\"" + (if (n.optBoolean("shown")) "" else " 숨김"))
                n.optJSONArray("up").strings().forEachIndexed { k, u -> line("      ${"↑".repeat(k + 1)} $u") }
            }
        }
        line("  화면 글자(메일함 목록 밖, 가린 것)")
        d.optJSONArray("text").strings().ifEmpty { listOf("(없음)") }.forEach { line("    $it") }
        return sb.toString()
    }
}
