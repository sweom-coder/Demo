package app.webmailnotifier.core

import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction
import java.util.Base64

/**
 * 첨부파일 저장 이름 정하기. 안드로이드 기본 추측(URLUtil.guessFileName)은 한글 파일명을 담은
 * Content-Disposition 을 못 읽으면 'application/octet-stream' 이라는 이유로 '.bin' 을 붙인다.
 * 국내 그룹웨어가 파일명을 보내는 여러 방식(퍼센트 인코딩 UTF-8/EUC-KR, filename*=, =?UTF-8?B?..?=,
 * 깨진 UTF-8 원문)을 직접 풀고, 그래도 안 되면 사용자가 누른 첨부 링크 글자에서 이름을 가져온다.
 */
object FileNames {

    private val korean: List<Charset> = listOf("x-windows-949", "MS949", "windows-949", "EUC-KR")
        .mapNotNull { runCatching { Charset.forName(it) }.getOrNull() }

    /** 최종 저장 이름. linkText: 사용자가 누른 첨부 링크 글자(예: "보고서.pptx (60.38KB)"). */
    fun choose(url: String, contentDisposition: String?, linkText: String?): String {
        val fromCd = fromContentDisposition(contentDisposition)
        val fromUrl = fromUrl(url)
        val fromLink = fromLinkText(linkText)
        var name = listOfNotNull(fromCd, fromUrl).firstOrNull { hasExt(it) }
            ?: fromLink?.takeIf { hasExt(it) }
            ?: fromCd ?: fromUrl ?: fromLink ?: "첨부파일"
        // 확장자가 없거나 .bin 인데 링크 글자에는 확장자가 있으면 링크 글자를 따른다
        if ((!hasExt(name) || ext(name) == "bin") && fromLink != null && hasExt(fromLink)) name = fromLink
        return sanitize(name)
    }

    private val serverExts = setOf("do", "jsp", "php", "asp", "aspx", "cgi", "action", "crd", "html", "htm", "json", "xml", "nhn", "dll", "exe")

    fun ext(name: String): String = name.substringAfterLast('.', "").lowercase()

    /** 2~5자 영문·숫자 확장자가 있는지("v2.0" 의 "0" 처럼 숫자만인 것은 확장자로 보지 않음). */
    fun hasExt(name: String): Boolean {
        val e = name.substringAfterLast('.', "")
        return e.length in 2..5 && e.all { it.isLetterOrDigit() } && e.any { it.isLetter() }
    }

    fun fromContentDisposition(cd: String?): String? {
        if (cd.isNullOrBlank()) return null
        // RFC 5987: filename*=UTF-8''%EB%84%A4...
        Regex("""filename\*\s*=\s*([\w!#$%&+^`{}~.-]*)'[^']*'([^;]+)""", RegexOption.IGNORE_CASE).find(cd)?.let { m ->
            val cs = runCatching { Charset.forName(m.groupValues[1].ifBlank { "UTF-8" }) }.getOrDefault(Charsets.UTF_8)
            percentDecode(m.groupValues[2].trim().trim('"'), listOf(cs) + korean)?.let { return it.trim() }
        }
        val m = Regex("""filename\s*=\s*(?:"((?:\\.|[^"\\])*)"|([^;]+))""", RegexOption.IGNORE_CASE).find(cd) ?: return null
        val raw = (m.groupValues[1].ifEmpty { m.groupValues[2] }).replace(Regex("""\\(.)"""), "$1").trim()
        return decodeValue(raw).takeIf { it.isNotBlank() }
    }

    /** 주소의 파일명 매개변수(fileName=, name= 등) 또는 마지막 경로. */
    fun fromUrl(url: String): String? {
        val q = url.substringAfter('?', "").substringBefore('#')
        for (pair in q.split('&')) {
            val k = pair.substringBefore('=').lowercase()
            if (k in setOf("filename", "file_name", "fname", "orgname", "orgfilename", "orgfile", "name", "attachname", "realname")) {
                val v = decodeValue(pair.substringAfter('=', ""))
                if (v.isNotBlank() && hasExt(v)) return v
            }
        }
        val last = url.substringBefore('?').substringBefore('#').substringAfterLast('/')
        val v = decodeValue(last)
        // down.do · download.jsp · main.crd 같은 서버 프로그램 주소는 파일명이 아니다
        return v.takeIf { hasExt(it) && ext(it) !in serverExts }
    }

    /** "네메시스 취약점_조치계획_v2.0.pptx (60.38KB)" → "네메시스 취약점_조치계획_v2.0.pptx" */
    fun fromLinkText(text: String?): String? {
        if (text.isNullOrBlank()) return null
        var t = text.lines().firstOrNull { it.isNotBlank() }?.trim() ?: return null
        t = t.replace(Regex("""\s*[(\[]?\s*\d+(\.\d+)?\s*(B|KB|MB|GB|bytes?)\s*[)\]]?\s*$""", RegexOption.IGNORE_CASE), "").trim()
        return t.takeIf { it.isNotBlank() && it.length <= 200 }
    }

    /** 값 하나 풀기: =?UTF-8?B?..?= / %XX 인코딩 / 깨진 UTF-8 원문 순으로. */
    fun decodeValue(v: String): String {
        val s = v.trim()
        Regex("""=\?([^?]+)\?([BbQq])\?([^?]*)\?=""").find(s)?.let { m ->
            val cs = runCatching { Charset.forName(m.groupValues[1]) }.getOrDefault(Charsets.UTF_8)
            val bytes = if (m.groupValues[2].equals("B", true)) runCatching { Base64.getDecoder().decode(m.groupValues[3]) }.getOrNull()
            else qDecode(m.groupValues[3])
            if (bytes != null) return String(bytes, cs)
        }
        if (Regex("%[0-9A-Fa-f]{2}").containsMatchIn(s)) {
            // URLEncoder 방식(공백 → +)도 처리
            val plus = if (!s.contains("%20") && s.contains('+')) s.replace('+', ' ') else s
            percentDecode(plus, listOf(Charsets.UTF_8) + korean)?.let { return it }
        }
        return repairMojibake(s)
    }

    /** 바이트가 Latin-1 글자로 잘못 읽힌 경우(예: "ë„¤ë©”...") 원래 UTF-8/EUC-KR 로 되돌린다. */
    fun repairMojibake(s: String): String {
        if (s.none { it.code in 0x80..0xFF } || s.any { it.code > 0xFF }) return s
        val bytes = s.toByteArray(Charsets.ISO_8859_1)
        for (cs in listOf(Charsets.UTF_8) + korean) strict(bytes, cs)?.let { return it }
        return s
    }

    private fun percentDecode(s: String, charsets: List<Charset>): String? {
        val out = java.io.ByteArrayOutputStream()
        var i = 0
        while (i < s.length) {
            val c = s[i]
            if (c == '%' && i + 2 < s.length) {
                val h = s.substring(i + 1, i + 3).toIntOrNull(16)
                if (h != null) { out.write(h); i += 3; continue }
            }
            out.write(c.toString().toByteArray(Charsets.UTF_8))
            i++
        }
        val bytes = out.toByteArray()
        for (cs in charsets) strict(bytes, cs)?.let { return it }
        return null
    }

    private fun qDecode(s: String): ByteArray {
        val out = java.io.ByteArrayOutputStream()
        var i = 0
        while (i < s.length) {
            val c = s[i]
            when {
                c == '_' -> { out.write(' '.code); i++ }
                c == '=' && i + 2 < s.length -> { out.write(s.substring(i + 1, i + 3).toInt(16)); i += 3 }
                else -> { out.write(c.code); i++ }
            }
        }
        return out.toByteArray()
    }

    private fun strict(bytes: ByteArray, cs: Charset): String? = try {
        cs.newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT)
            .decode(ByteBuffer.wrap(bytes)).toString()
    } catch (_: CharacterCodingException) {
        null
    }

    /** 저장할 수 없는 글자(/ \ : * ? " < > | 제어문자) 정리, 길이 제한(확장자 유지). */
    fun sanitize(name: String): String {
        var n = name.replace(Regex("""[\\/:*?"<>|\u0000-\u001F]"""), "_").trim().trim('.', ' ')
        if (n.isEmpty()) n = "첨부파일"
        if (n.length > 150) {
            val e = if (hasExt(n)) "." + n.substringAfterLast('.') else ""
            n = n.take(150 - e.length) + e
        }
        return n
    }
}
