package app.webmailnotifier

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.text.InputType
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.WindowInsets
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.RadioButton
import android.widget.RadioGroup
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import app.webmailnotifier.core.Rules

/** 설정 화면(Windows 버전 설정 항목 중 휴대폰에 맞는 것). */
class SettingsActivity : Activity() {
    private lateinit var prefs: Prefs
    private lateinit var box: LinearLayout

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = Prefs(this)
        title = "설정"
        val scroll = ScrollView(this)
        box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(20), dp(12), dp(20), dp(24)) }
        scroll.addView(box)
        setContentView(scroll)
        scroll.setOnApplyWindowInsetsListener { v, insets ->
            if (Build.VERSION.SDK_INT >= 30) {
                val b = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.ime())
                v.setPadding(b.left, b.top, b.right, b.bottom)
            }
            insets
        }

        header("업무메일 알리미 설정")

        section("확인")
        val enabled = switch("새 메일 확인 켜기", prefs.enabled)
        val interval = number("확인 간격(분, 2~120)", prefs.intervalMin)
        val start = number("확인 시작 시각(0~24시)", prefs.activeStartHour)
        val end = number("확인 끝 시각(0~24시, 0~24면 항상)", prefs.activeEndHour)
        val wait = number("화면 로딩 대기(초, 1~30)", prefs.renderWaitSec)
        val zero = switch("숫자가 없으면 0통으로 봄", prefs.missingAsZero)

        section("알림 내용")
        note("알림은 휴대폰 안에서만 만들어지며 외부 서버(텔레그램 등)를 거치지 않습니다.")
        val detail = RadioGroup(this).apply { orientation = RadioGroup.VERTICAL }
        listOf(Rules.DETAIL_COUNT to "메일 수만", Rules.DETAIL_SENDER to "보낸 사람까지", Rules.DETAIL_SUBJECT to "보낸 사람 + 제목").forEach { (v, label) ->
            detail.addView(RadioButton(this).apply { id = 1000 + v; text = label; isChecked = prefs.detail == v })
        }
        box.addView(detail)
        val lock = switch("잠금화면에서도 보낸 사람·제목 표시", prefs.showOnLockScreen)
        note("끄면 잠금화면에는 '새 업무메일'만 보이고, 잠금을 풀어야 보낸 사람·제목이 보입니다. 휴대폰 설정에서 '잠금화면 알림 내용 숨기기'를 켜 두었다면 그 설정이 우선합니다.")
        val localOnly = switch("알림을 이 휴대폰에만 표시(시계 등 연결 기기로 보내지 않음)", prefs.localOnly)

        section("챙길 메일")
        note("아래 메일함에 온 메일과, 보낸 사람·제목에 챙길 낱말이 들어 있는 메일은 '챙길 메일'로 따로 알리고 홈 목록 맨 위에 모읍니다.")
        val folders = text("따로 알릴 메일함(쉼표로 구분)", prefs.folders.joinToString(", "))
        note("메뉴 → [알림 받을 메일함]에서 웹메일의 메일함 목록을 보고 고를 수도 있습니다.")
        val keywords = text("챙길 낱말(쉼표로 구분)", prefs.keywords)

        section("조용한 시간")
        val quiet = switch("조용한 시간에는 일반 메일을 소리 없이 알림", prefs.quietEnabled)
        val quietStart = number("시작 시각(0~23시)", prefs.quietStartHour)
        val quietEnd = number("끝 시각(0~23시)", prefs.quietEndHour)
        note("이 시간에도 챙길 메일은 소리·진동으로 알립니다. 새 메일 확인 자체를 멈추려면 위 '확인 시작·끝 시각'을 쓰세요.")

        section("로그인 유지")
        val keep = switch("웹메일 로그인 유지(3분마다 '사용 중' 신호)", prefs.keepAlive)
        val maxH = number("로그인 유지시간(1~${Rules.MAX_TOTAL_HOURS}시간)", prefs.maxSessionHours)
        note("이 시간이 지나면 웹메일에서 자동 로그아웃합니다. 30분 전에 알림으로 예고하며, 지문 등 본인 확인을 하면 한 번에 ${Rules.EXTEND_STEP_HOURS}시간씩, 로그인 뒤 최대 ${Rules.MAX_TOTAL_HOURS}시간까지 늘릴 수 있습니다.")

        section("로그인 정보")
        val saveLogin = switch("아이디·비밀번호를 이 휴대폰에 저장하고 로그인 화면에 채우기", prefs.saveLogin)
        note("로그인에 성공하면 그때 넣은 아이디·비밀번호를 안드로이드 보안 저장소(Keystore)의 열쇠로 암호화해 이 휴대폰 안에만 둡니다. 다음부터는 로그인 화면에 자동으로 채워지며, 로그인 버튼과 2차 인증(인증 앱)은 직접 하셔야 합니다. 인증번호(OTP)는 저장하지 않습니다. 이 스위치를 끄고 저장하면 저장된 값도 지웁니다.")
        val loginState = TextView(this).apply { setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f); setPadding(0, dp(2), 0, dp(6)) }
        fun showLoginState() {
            loginState.text = LoginStore.idHint(this)?.let { "지금 저장된 로그인 정보: 아이디 $it" } ?: "지금 저장된 로그인 정보: 없음"
        }
        showLoginState()
        box.addView(loginState)
        box.addView(Button(this).apply {
            text = "저장된 로그인 정보 지우기"
            setOnClickListener {
                LoginStore.clear(this@SettingsActivity)
                LoginBridge.reset()
                showLoginState()
                Toast.makeText(this@SettingsActivity, "지웠습니다", Toast.LENGTH_SHORT).show()
            }
        })

        section("웹메일")
        val home = text("웹메일 주소", prefs.homeUrl, InputType.TYPE_TEXT_VARIATION_URI)
        val desktop = switch("웹메일을 원래 화면(컴퓨터용 배치)으로 열기(권장)", prefs.desktopMode)
        note("원래 화면 구조를 읽어 메일 수·보낸 사람·제목을 찾습니다. 바꾸면 앱을 완전히 종료했다가 다시 열어야 적용됩니다.")
        val readApp = switch("홈 목록·알림에서 누른 메일을 앱 화면에서 읽기", prefs.readInApp)
        note("보낸 사람·제목·본문을 앱 화면으로 보여 줍니다. 본문은 화면에 보이는 동안만 휴대폰 메모리에 있고, 저장하거나 밖으로 보내지 않습니다. 답장·전달은 웹메일 쓰기 화면으로 넘어갑니다. 끄면 웹메일 화면에서 엽니다.")
        val reader = switch("웹메일 화면에서 메일을 열면 휴대폰 폭에 맞춰 보여 주기(읽기 맞춤)", prefs.readerFit)
        note("메일함 목록 등을 잠시 가리고 메일만 크게 보여 줍니다. 웹메일 화면의 배치만 바꿉니다. [원래 화면]을 누르면 되돌아갑니다.")
        val secure = switch("화면 캡처·최근 앱 미리보기에 내용 숨기기", prefs.secureScreen)
        note("켜면 이 앱 화면을 캡처할 수 없고, 최근 앱 목록의 미리보기에도 메일 내용이 보이지 않습니다.")
        val kw = text("로그인 화면 주소 키워드(보통 비움)", prefs.loginUrlKeyword)

        box.addView(Button(this).apply {
            text = "저장"
            setOnClickListener {
                prefs.enabled = enabled.isChecked
                prefs.intervalMin = interval.int(5).coerceIn(2, 120)
                prefs.activeStartHour = start.int(0).coerceIn(0, 24)
                prefs.activeEndHour = end.int(24).coerceIn(0, 24)
                prefs.renderWaitSec = wait.int(5).coerceIn(1, 30)
                prefs.missingAsZero = zero.isChecked
                prefs.detail = (detail.checkedRadioButtonId - 1000).coerceIn(0, 2)
                prefs.showOnLockScreen = lock.isChecked
                prefs.localOnly = localOnly.isChecked
                prefs.keywords = keywords.text.toString().split(',', '，').map { it.trim() }.filter { it.isNotEmpty() }.joinToString(", ")
                prefs.quietEnabled = quiet.isChecked
                prefs.quietStartHour = quietStart.int(22).coerceIn(0, 23)
                prefs.quietEndHour = quietEnd.int(7).coerceIn(0, 23)
                prefs.secureScreen = secure.isChecked
                prefs.readerFit = reader.isChecked
                prefs.readInApp = readApp.isChecked
                prefs.folders = folders.text.toString().split(',', '，').map { it.trim() }.filter { it.isNotEmpty() }
                prefs.keepAlive = keep.isChecked
                prefs.saveLogin = saveLogin.isChecked
                if (!saveLogin.isChecked) { LoginStore.clear(this@SettingsActivity); LoginBridge.reset(); LoginBridge.accepting = false }
                prefs.maxSessionHours = maxH.int(10).coerceIn(1, Rules.MAX_TOTAL_HOURS)
                val newHome = home.text.toString().trim()
                if (newHome.startsWith("https://") || newHome.startsWith("http://")) prefs.homeUrl = newHome
                prefs.desktopMode = desktop.isChecked
                prefs.loginUrlKeyword = kw.text.toString().trim()
                Toast.makeText(this@SettingsActivity, "저장했습니다", Toast.LENGTH_SHORT).show()
                finish()
            }
        }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { topMargin = dp(20) })

        section("휴대폰 설정 바로가기")
        box.addView(Button(this).apply {
            text = "알림 설정 열기"
            setOnClickListener {
                startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, packageName))
            }
        })
        box.addView(Button(this).apply {
            text = "배터리 최적화 예외 확인"
            setOnClickListener {
                runCatching { startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }
            }
        })
        box.addView(Button(this).apply {
            text = "알림 기준 초기화"
            setOnClickListener {
                AlertDialog.Builder(this@SettingsActivity).setMessage("알림 기준(받은메일함 숫자 위치)을 지우고 다음 확인 때 다시 자동으로 잡을까요?")
                    .setPositiveButton("초기화") { _, _ -> prefs.resetCriteria(); Toast.makeText(this@SettingsActivity, "초기화했습니다", Toast.LENGTH_SHORT).show() }
                    .setNegativeButton("취소", null).show()
            }
        })
        box.addView(Button(this).apply {
            text = "앱 정보(권한) 열기"
            setOnClickListener { startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName"))) }
        })
        note("버전 ${packageManager.getPackageInfo(packageName, 0).versionName}")
    }

    private fun dp(v: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt()

    private fun header(t: String) = box.addView(TextView(this).apply {
        text = t; setTextSize(TypedValue.COMPLEX_UNIT_SP, 20f); setPadding(0, dp(8), 0, dp(4))
    })

    private fun section(t: String) = box.addView(TextView(this).apply {
        text = t; setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f); setTextColor(getColor(R.color.bar)); setPadding(0, dp(20), 0, dp(4))
    })

    private fun note(t: String) = box.addView(TextView(this).apply {
        text = t; setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f); alpha = 0.7f; setPadding(0, 0, 0, dp(6))
    })

    private fun switch(label: String, value: Boolean): Switch {
        val s = Switch(this).apply { text = label; isChecked = value; setPadding(0, dp(6), 0, dp(6)); gravity = Gravity.CENTER_VERTICAL }
        box.addView(s)
        return s
    }

    private fun labeled(label: String, e: EditText): EditText {
        box.addView(TextView(this).apply { text = label; setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f); setPadding(0, dp(8), 0, 0) })
        box.addView(e)
        return e
    }

    private fun number(label: String, value: Int) = labeled(label, EditText(this).apply {
        inputType = InputType.TYPE_CLASS_NUMBER; setText(value.toString()); importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
    })

    private fun text(label: String, value: String, type: Int = 0) = labeled(label, EditText(this).apply {
        inputType = InputType.TYPE_CLASS_TEXT or type; setText(value); importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
    })

    private fun EditText.int(d: Int) = text.toString().trim().toIntOrNull() ?: d
}
