package app.webmailnotifier

import android.app.Activity
import android.app.AlertDialog
import android.app.KeyguardManager
import android.content.Intent
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.os.Build
import android.os.CancellationSignal
import android.widget.Toast

/**
 * 로그인 유지시간을 늘리기 전의 본인 확인. 휴대폰에 등록된 지문·얼굴이나 화면 잠금(PIN·패턴)으로 확인한다.
 * 확인은 안드로이드가 직접 하며, 앱은 성공·실패만 받는다(지문 정보나 PIN 을 보거나 저장하지 않음).
 * 웹메일 로그인(아이디·비밀번호·OTP)을 대신하는 것이 아니라, 이미 로그인된 상태를 더 유지할지 묻는 용도다.
 */
object Auth {
    const val REQ_CREDENTIAL = 21
    private var pending: (() -> Unit)? = null

    fun confirm(a: Activity, title: String, subtitle: String, onOk: () -> Unit) {
        val km = a.getSystemService(KeyguardManager::class.java)
        if (km == null || !km.isDeviceSecure) {
            // 화면 잠금이 없는 휴대폰: 확인할 수단이 없으므로 한 번 묻기만 한다
            AlertDialog.Builder(a).setTitle(title)
                .setMessage("$subtitle\n\n이 휴대폰에는 화면 잠금(지문·PIN 등)이 설정되어 있지 않아 본인 확인 없이 진행합니다.")
                .setPositiveButton("연장") { _, _ -> onOk() }
                .setNegativeButton("취소", null).show()
            return
        }
        if (Build.VERSION.SDK_INT >= 29) {
            try {
                val b = BiometricPrompt.Builder(a).setTitle(title).setSubtitle(subtitle)
                if (Build.VERSION.SDK_INT >= 30) {
                    b.setAllowedAuthenticators(
                        BiometricManager.Authenticators.BIOMETRIC_STRONG or BiometricManager.Authenticators.BIOMETRIC_WEAK or
                            BiometricManager.Authenticators.DEVICE_CREDENTIAL,
                    )
                } else {
                    @Suppress("DEPRECATION")
                    b.setDeviceCredentialAllowed(true)
                }
                b.build().authenticate(CancellationSignal(), a.mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                    override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult?) { onOk() }
                    override fun onAuthenticationError(errorCode: Int, errString: CharSequence?) {
                        if (errorCode == BiometricPrompt.BIOMETRIC_ERROR_USER_CANCELED || errorCode == BiometricPrompt.BIOMETRIC_ERROR_CANCELED) return
                        Toast.makeText(a, "본인 확인을 하지 못했습니다" + (errString?.let { ": $it" } ?: ""), Toast.LENGTH_LONG).show()
                    }
                })
                return
            } catch (_: Exception) {
                // 아래 화면 잠금 확인으로 넘어간다
            }
        }
        // 안드로이드 9 이하(또는 위에서 실패): 화면 잠금(PIN·패턴·비밀번호) 확인 화면
        @Suppress("DEPRECATION")
        val i: Intent? = km.createConfirmDeviceCredentialIntent(title, subtitle)
        if (i == null) { onOk(); return }
        pending = onOk
        try {
            @Suppress("DEPRECATION")
            a.startActivityForResult(i, REQ_CREDENTIAL)
        } catch (_: Exception) {
            pending = null
            Toast.makeText(a, "본인 확인 화면을 열지 못했습니다", Toast.LENGTH_LONG).show()
        }
    }

    /** MainActivity.onActivityResult 에서 호출. */
    fun onActivityResult(requestCode: Int, resultCode: Int): Boolean {
        if (requestCode != REQ_CREDENTIAL) return false
        val p = pending
        pending = null
        if (resultCode == Activity.RESULT_OK) p?.invoke()
        return true
    }
}
