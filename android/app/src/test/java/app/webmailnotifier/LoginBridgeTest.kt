package app.webmailnotifier

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test

/** 로그인 화면에서 넘어오는 아이디·비밀번호를 받는 조건(받기만 하고, 로그인 화면일 때만, 처음 본 로그인 칸의 값만). */
class LoginBridgeTest {
    @Before fun reset() { LoginBridge.reset(); LoginBridge.accepting = false }

    @Test fun ignores_when_login_page_is_not_showing() {
        LoginBridge.note("eom", "pw", "/login|id|pw")
        assertNull(LoginBridge.take())
    }

    @Test fun keeps_latest_value_of_the_first_form_only() {
        LoginBridge.accepting = true
        LoginBridge.note("eo", "p", "/login|id|pw")
        LoginBridge.note(" eom ", "secret", "/login|id|pw")
        LoginBridge.note("eom", "123456", "/otp|id|code")      // 뒤따르는 인증번호 화면의 값은 받지 않는다
        LoginBridge.note("", "x", "/login|id|pw")              // 아이디가 빈 값
        LoginBridge.note("eom", "", "/login|id|pw")            // 비밀번호가 빈 값
        LoginBridge.note("eom", "x".repeat(201), "/login|id|pw")
        val p = LoginBridge.take()!!
        assertEquals("eom", p.id); assertEquals("secret", p.pw)
        assertNull(LoginBridge.take())                         // 꺼내면 비운다
        LoginBridge.note("eom", "654321", "/otp|id|code")      // 비운 뒤에는 다시 처음 본 칸부터
        assertEquals("654321", LoginBridge.take()!!.pw)
    }
}
