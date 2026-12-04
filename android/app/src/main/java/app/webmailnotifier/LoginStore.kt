package app.webmailnotifier

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import android.webkit.JavascriptInterface
import org.json.JSONObject
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * 웹메일 아이디·비밀번호를 이 휴대폰 안에만 보관한다(사용자가 설정에서 켠 경우).
 * 값은 Android Keystore 의 AES-256-GCM 열쇠로 암호화해 앱 전용 저장소에 둔다. 열쇠는 휴대폰의 보안 영역에 있어
 * 앱 밖으로 꺼낼 수 없고, 암호문만으로는 다른 기기에서 풀 수 없다. 백업·기기 이전 대상에서도 빠져 있다.
 * OTP·인증번호는 저장하지 않는다. 외부로 보내지 않는다.
 */
object LoginStore {
    private const val ALIAS = "webmailnotifier.login"
    private const val FILE = "login"
    private const val KEY_BLOB = "blob"
    private const val KEY_HINT = "hint"

    class Login(val id: String, val pw: String)

    private fun sp(ctx: Context) = ctx.applicationContext.getSharedPreferences(FILE, Context.MODE_PRIVATE)

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val g = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        g.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return g.generateKey()
    }

    fun has(ctx: Context): Boolean = sp(ctx).contains(KEY_BLOB)

    /** 저장된 아이디의 앞 두 글자만 보여 주는 표시("ab***"). 없으면 null. */
    fun idHint(ctx: Context): String? = if (has(ctx)) sp(ctx).getString(KEY_HINT, "") else null

    /** 저장한다. 새로 저장했거나 값이 바뀌었으면 true, 같은 값이거나 실패하면 false. */
    fun save(ctx: Context, id: String, pw: String): Boolean {
        if (pw.isEmpty()) return false
        val old = load(ctx)
        if (old != null && old.id == id && old.pw == pw) return false
        return try {
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.ENCRYPT_MODE, key())
            val ct = c.doFinal(JSONObject().put("id", id).put("pw", pw).toString().toByteArray(Charsets.UTF_8))
            val blob = Base64.encodeToString(c.iv, Base64.NO_WRAP) + ":" + Base64.encodeToString(ct, Base64.NO_WRAP)
            sp(ctx).edit().putString(KEY_BLOB, blob).putString(KEY_HINT, id.take(2) + "***").apply()
            true
        } catch (_: Exception) {
            false
        }
    }

    /** 저장된 값을 푼다. 없거나 풀 수 없으면(열쇠가 사라진 경우 등) null — 풀 수 없는 값은 지운다. */
    fun load(ctx: Context): Login? {
        val blob = sp(ctx).getString(KEY_BLOB, null) ?: return null
        return try {
            val (iv, ct) = blob.split(':').map { Base64.decode(it, Base64.NO_WRAP) }
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, iv))
            val o = JSONObject(String(c.doFinal(ct), Charsets.UTF_8))
            Login(o.getString("id"), o.getString("pw"))
        } catch (_: Exception) {
            clear(ctx)
            null
        }
    }

    /** 저장된 값과 암호화 열쇠를 지운다. */
    fun clear(ctx: Context) {
        sp(ctx).edit().clear().apply()
        runCatching { KeyStore.getInstance("AndroidKeyStore").apply { load(null) }.deleteEntry(ALIAS) }
    }
}

/**
 * 로그인 화면의 스크립트(assets/js/login_watch.js)가 사용자가 넣은 아이디·비밀번호를 알려 주는 통로.
 * 받기만 한다(저장된 값을 웹 화면에 내주는 함수는 없다). 로그인 화면이 떠 있을 때(accepting)만 받고,
 * 받은 값은 메모리에만 두었다가 웹메일 화면이 실제로 뜬 뒤 MailService 가 저장한다.
 * 한 번 로그인하는 동안에는 처음 본 로그인 칸(sig)의 값만 받는다 — 뒤따르는 인증번호 화면 등의 값은 받지 않는다.
 */
object LoginBridge {
    class Pending(val id: String, val pw: String)

    @Volatile var accepting = false
    @Volatile private var pending: Pending? = null
    @Volatile private var sig: String? = null

    @JavascriptInterface
    fun note(id: String?, pw: String?, formSig: String?) {
        if (!accepting || id == null || pw.isNullOrEmpty() || formSig == null) return
        if (id.isBlank() || id.length > 100 || pw.length > 200) return
        val s = sig
        if (s != null && s != formSig) return
        sig = formSig
        pending = Pending(id.trim(), pw)
    }

    /** 받아 둔 값을 꺼내고 비운다. */
    fun take(): Pending? {
        val p = pending
        reset()
        return p
    }

    fun reset() {
        pending = null
        sig = null
    }
}
