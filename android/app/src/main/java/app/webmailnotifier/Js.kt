package app.webmailnotifier

import android.content.Context
import org.json.JSONObject

/** assets/js 의 화면 읽기 스크립트(Windows 버전과 같은 스크립트). */
object Js {
    private val cache = mutableMapOf<String, String>()

    /** 혼자 실행되는 스크립트(extract·pw_visible 등)를 그대로 돌려준다. */
    fun get(ctx: Context, name: String): String = synchronized(cache) {
        cache.getOrPut(name) { ctx.assets.open("js/$name.js").bufferedReader(Charsets.UTF_8).use { it.readText() } }
    }

    /**
     * 공용 함수(rows_lib)를 앞에 붙여 그 스크립트의 main(인자…)을 실행하는 코드를 만든다.
     * 인자는 글자로만 넘기며 따옴표 처리(JSON)해서 넣는다.
     */
    fun call(ctx: Context, name: String, vararg args: String): String =
        "(function(){" + get(ctx, "rows_lib") + "\n" + get(ctx, name) + "\nreturn main(" +
            args.joinToString(",") { JSONObject.quote(it) } + ");})()"
}
