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
        note("끄면 잠금화면에는 '새 업무메일'만 보이고, 잠금을 풀어야 보낸 사람·제목이 보입니다.")
        val folders = text("따로 알릴 메일함(쉼표로 구분)", prefs.folders.joinToString(", "))
        note("메뉴 → [알림 받을 메일함]에서 웹메일의 메일함 목록을 보고 고를 수도 있습니다.")

        section("로그인 유지")
        val keep = switch("웹메일 로그인 유지(3분마다 '사용 중' 신호)", prefs.keepAlive)
        val maxH = number("최대 로그인 유지시간(시간, 0이면 웹메일 정책에 맡김)", prefs.maxSessionHours)

        section("웹메일")
        val home = text("웹메일 주소", prefs.homeUrl, InputType.TYPE_TEXT_VARIATION_URI)
        val desktop = switch("PC 화면으로 열기(권장)", prefs.desktopMode)
        note("PC 화면 구조를 읽어 메일 수·보낸 사람·제목을 찾습니다. 바꾸면 앱을 완전히 종료했다가 다시 열어야 적용됩니다.")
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
                prefs.folders = folders.text.toString().split(',', '，').map { it.trim() }.filter { it.isNotEmpty() }
                prefs.keepAlive = keep.isChecked
                prefs.maxSessionHours = maxH.int(10).coerceIn(0, 72)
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
