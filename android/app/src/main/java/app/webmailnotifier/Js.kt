package app.webmailnotifier

import android.content.Context

/** assets/js 의 화면 읽기 스크립트(Windows 버전과 같은 스크립트). */
object Js {
    private val cache = mutableMapOf<String, String>()

    fun get(ctx: Context, name: String): String = synchronized(cache) {
        cache.getOrPut(name) { ctx.assets.open("js/$name.js").bufferedReader(Charsets.UTF_8).use { it.readText() } }
    }
}
