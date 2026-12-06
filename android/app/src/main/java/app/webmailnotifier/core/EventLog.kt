package app.webmailnotifier.core

/**
 * 끊김 기록: 앱을 열지 않은 동안 새 메일 확인이 언제·왜 멈췄는지를 한 줄씩 남긴다.
 * 메일 내용(보낸 사람·제목·본문)은 담지 않는다. 휴대폰 안에만 두고, 사용자가 직접 복사할 때만 앱 밖으로 나간다.
 */
object EventLog {
    const val MAX_LINES = 150

    /** 기록 끝에 "시각 내용" 한 줄을 붙이고, 오래된 줄은 버린다(가장 최근 [MAX_LINES]줄만 남김). */
    fun add(log: String, time: String, text: String): String = put(log, line(time, text), null)

    fun line(time: String, text: String): String = (time.trim() + " " + text.replace(Regex("""\s+"""), " ").trim()).trim()

    /**
     * 한 줄을 붙인다. 기록의 마지막 줄이 replace 와 같으면 그 줄을 새 줄로 바꾼다
     * (밤새 이어진 멈춤을 줄마다 쌓지 않고 "22:10~06:30 500분"처럼 한 줄로 늘려 가기 위함).
     */
    fun put(log: String, line: String, replace: String?): String {
        var lines = log.split('\n').filter { it.isNotBlank() }
        if (replace != null && lines.isNotEmpty() && lines.last() == replace) lines = lines.dropLast(1)
        return (lines + line).takeLast(MAX_LINES).joinToString("\n")
    }

    /** 확인 사이가 이만큼 벌어졌으면 '앱이 멈춰 있었다'고 본다: 확인 간격 + 3분을 넘겼을 때. */
    fun stopped(gapMs: Long, intervalMin: Int): Boolean = gapMs > (intervalMin.coerceIn(1, 120) + 3) * 60_000L

    fun gapText(from: String, to: String, gapMs: Long, exempt: Boolean): String =
        "$from~$to ${gapMs / 60_000L}분 동안 확인이 제때 돌지 못함(휴대폰 절전 등) · 배터리 최적화 " + (if (exempt) "예외" else "대상")

    fun failText(kind: Rules.FailKind): String = "확인 실패 시작: " + when (kind) {
        Rules.FailKind.NoNetwork -> "휴대폰에 인터넷 없음(절전으로 막힌 경우 포함)"
        Rules.FailKind.Server -> "웹메일 서버 접속 실패"
        Rules.FailKind.Page -> "웹메일 화면에서 메일함을 읽지 못함"
        Rules.FailKind.Other -> "그 밖의 오류"
    }

    /**
     * 홈 화면에 띄울 배터리 설정 안내. 문제가 없으면 null.
     * restricted: 휴대폰 설정에서 이 앱의 백그라운드 사용을 '제한'해 둠, exempt: 배터리 최적화 예외(제한 없음).
     */
    fun batteryNote(exempt: Boolean, restricted: Boolean): String? = when {
        restricted -> "휴대폰 설정에서 이 앱의 배터리 사용이 '제한'으로 되어 있어, 앱을 닫으면 새 메일 확인이 멈춥니다. 눌러서 '제한 없음'으로 바꿔 주세요."
        !exempt -> "배터리 최적화 대상이라 화면을 꺼 두면 새 메일 확인이 멈출 수 있습니다. 눌러서 해제해 주세요."
        else -> null
    }
}
