package app.webmailnotifier.core

/**
 * 앱 읽기 화면(메일 본문을 보여 주는 화면)에 넣을 문서와 주소 규칙. 순수 Kotlin(JVM 시험 대상).
 *
 * 본문은 웹메일 화면에서 읽어 온 그대로 메모리에서만 다루고, 이 화면은 스크립트를 실행하지 않는다.
 * 받아 올 수 있는 것은 웹메일 서버(https)에 있는 그림뿐이고, 그 밖의 주소는 문서 규칙(CSP)과 앱에서 이중으로 막는다.
 */
object ReaderPage {
    enum class Link { External, Webmail, Other }

    private val hostRe = Regex("^https://([^/?#:@\\\\\\s]+)(:\\d+)?([/?#]|$)", RegexOption.IGNORE_CASE)
    private val httpRe = Regex("^http://([^/?#:@\\\\\\s]+)(:\\d+)?([/?#]|$)", RegexOption.IGNORE_CASE)

    /** 웹메일 주소(https)의 호스트. https 가 아니거나 모양이 이상하면 ""(그림을 받지 않는다). */
    fun hostOf(base: String): String {
        val h = hostRe.find(base.trim())?.groupValues?.get(1)?.lowercase() ?: return ""
        return if (Regex("^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$").matches(h)) h else ""
    }

    /** 읽기 화면이 받아 와도 되는 주소인지: 웹메일 서버의 https 주소뿐. */
    fun allowed(url: String, host: String): Boolean {
        if (host.isEmpty()) return false
        val h = hostRe.find(url)?.groupValues?.get(1) ?: return false
        return h.equals(host, ignoreCase = true)
    }

    /** 본문 안의 링크를 눌렀을 때: 바깥 사이트(브라우저로 열지 물어봄), 웹메일 안의 주소(웹메일 화면에서 열도록 안내), 그 밖. */
    fun linkKind(url: String, host: String): Link {
        if (allowed(url, host)) return Link.Webmail
        val https = hostRe.find(url)?.groupValues?.get(1)
        val http = httpRe.find(url)?.groupValues?.get(1)
        if (http != null && host.isNotEmpty() && http.equals(host, ignoreCase = true)) return Link.Webmail
        return if (https != null || http != null) Link.External else Link.Other
    }

    /** 문서 규칙: 스크립트·틀·글꼴·양식 전송 없음, 그림은 웹메일 서버(https)와 본문에 든 것(data)만. */
    fun policy(host: String): String =
        "default-src 'none'; img-src " + (if (host.isEmpty()) "" else "https://$host ") + "data:; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'"

    /** 본문(이미 스크립트·입력 칸을 뺀 HTML)을 휴대폰 폭에 맞춰 보여 줄 문서로 감싼다. */
    fun wrap(body: String, host: String, cut: Boolean): String =
        "<!DOCTYPE html><html lang=\"ko\"><head><meta charset=\"utf-8\">" +
            "<meta http-equiv=\"Content-Security-Policy\" content=\"" + policy(host) + "\">" +
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<meta name=\"color-scheme\" content=\"light\">" +
            "<style>html,body{background:#fff;color:#1B2330}" +
            "body{margin:0;padding:16px 16px 32px;font-family:sans-serif;font-size:16px;line-height:1.65;word-break:break-word;overflow-wrap:anywhere}" +
            "#wn-mail dl{margin:0 0 14px;padding:8px 12px;border-radius:8px;background:#F5F7FA;color:#5B6675;font-size:14px}" +
            "#wn-mail dt{font-weight:bold}#wn-mail dd{margin:0 0 4px}" +
            "#wn-mail *{max-width:100%!important;box-sizing:border-box}" +
            "#wn-mail img{height:auto!important}" +
            "#wn-mail pre{white-space:pre-wrap!important}" +
            "#wn-mail a[href]{color:#0070C0}" +
            ".wn-note{margin-top:18px;padding:10px 12px;border:1px solid #E3E7EE;border-radius:8px;background:#F5F7FA;color:#5B6675;font-size:14px}" +
            "</style></head><body><div id=\"wn-mail\">" + body + "</div>" +
            (if (cut) "<div class=\"wn-note\">본문이 길어 앞부분만 보여 드립니다. 전체는 [웹메일에서 보기]로 보실 수 있습니다.</div>" else "") +
            "</body></html>"
}
