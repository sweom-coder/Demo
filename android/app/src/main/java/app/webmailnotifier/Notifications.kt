package app.webmailnotifier

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.drawable.Icon
import android.os.Build
import app.webmailnotifier.core.Rules

/** 휴대폰 자체 알림. 외부 서버(텔레그램·푸시 서버 등)를 거치지 않는다. */
object Notifications {
    const val CH_STATUS = "status"
    /** 챙길 메일(감시 메일함·챙길 낱말). 조용한 시간에도 울린다. */
    const val CH_IMPORTANT = "important"
    const val CH_MAIL = "mail2"
    /** 조용한 시간의 일반 메일: 소리·진동 없이 알림 목록에만. */
    const val CH_QUIET = "mail_quiet"
    const val CH_ALERT = "alert"
    private const val OLD_CH_MAIL = "mail"   // v0.2: 잠금화면 '내용 숨김'으로 만들어져 있던 채널

    const val ID_SERVICE = 1
    const val ID_ALERT = 2
    const val ID_EXPIRY = 3
    // 알림을 누를 때의 요청 번호: 메일 알림은 알림 번호(100 이상)를 쓰므로 겹치지 않게 음수로 둔다
    private const val RC_EXPIRY = -3
    private const val RC_EXPIRY_ACTION = -4
    private const val GROUP_MAIL = "app.webmailnotifier.MAIL"
    private const val GROUP_IMPORTANT = "app.webmailnotifier.IMPORTANT"

    /** 알림을 눌러 앱을 열 때 함께 넘기는 값 */
    const val EXTRA_ACTION = "wn.action"
    const val EXTRA_MAIL_ID = "wn.mailId"
    const val ACTION_HOME = "home"
    const val ACTION_OPEN_MAIL = "openMail"
    const val ACTION_EXTEND = "extend"

    fun createChannels(ctx: Context) {
        val nm = ctx.getSystemService(NotificationManager::class.java)
        runCatching { nm.deleteNotificationChannel(OLD_CH_MAIL) }
        nm.createNotificationChannel(NotificationChannel(CH_STATUS, "확인 상태(상시)", NotificationManager.IMPORTANCE_MIN).apply {
            description = "백그라운드 확인 중임을 표시합니다. 끄면 확인이 멈출 수 있으니 '조용히'로 두세요."
            setShowBadge(false)
        })
        nm.createNotificationChannel(NotificationChannel(CH_IMPORTANT, "챙길 메일", NotificationManager.IMPORTANCE_HIGH).apply {
            description = "따로 알릴 메일함에 온 메일과, 보낸 사람·제목에 챙길 낱말이 있는 메일입니다. 조용한 시간에도 울립니다."
            enableVibration(true)
            vibrationPattern = longArrayOf(0, 250, 150, 250, 150, 400)
        })
        nm.createNotificationChannel(NotificationChannel(CH_MAIL, "새 업무메일", NotificationManager.IMPORTANCE_HIGH).apply {
            description = "받은메일함에 새 메일이 오면 알립니다."
        })
        nm.createNotificationChannel(NotificationChannel(CH_QUIET, "새 업무메일(조용한 시간)", NotificationManager.IMPORTANCE_LOW).apply {
            description = "조용한 시간에 온 일반 메일입니다. 소리 없이 알림 목록에만 쌓입니다."
        })
        nm.createNotificationChannel(NotificationChannel(CH_ALERT, "로그인·연결 안내", NotificationManager.IMPORTANCE_DEFAULT).apply {
            description = "로그인이 필요하거나, 곧 자동 로그아웃되거나, 웹메일 연결이 끊겼을 때 알립니다."
        })
    }

    private fun openApp(ctx: Context, requestCode: Int = 0, action: String? = null, mailId: String? = null): PendingIntent {
        val i = Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT)
        if (action != null) i.putExtra(EXTRA_ACTION, action)
        if (mailId != null) i.putExtra(EXTRA_MAIL_ID, mailId)
        return PendingIntent.getActivity(ctx, requestCode, i, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
    }

    fun serviceNotification(ctx: Context, text: String): Notification =
        Notification.Builder(ctx, CH_STATUS)
            .setSmallIcon(R.drawable.ic_stat_mail)
            .setContentTitle("업무메일 알리미")
            .setContentText(text)
            .setOngoing(true)
            .setShowWhen(false)
            .setContentIntent(openApp(ctx))
            .apply { if (Build.VERSION.SDK_INT >= 31) setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE) }
            .build()

    fun updateService(ctx: Context, text: String) {
        if (!canNotify(ctx)) return
        ctx.getSystemService(NotificationManager::class.java).notify(ID_SERVICE, serviceNotification(ctx, text))
    }

    fun canNotify(ctx: Context): Boolean =
        Build.VERSION.SDK_INT < 33 ||
            ctx.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    private fun nextId(prefs: Prefs): Int {
        val id = prefs.notificationSeq.let { if (it >= 100_000) 100 else it + 1 }
        prefs.notificationSeq = id
        return id
    }

    /** 보낸 사람·제목이 든 알림의 공통 부분: 잠금화면 표시 여부, 이 휴대폰에만 표시 여부. */
    private fun mailBuilder(ctx: Context, prefs: Prefs, channel: String, notice: Rules.Notice, publicTitle: String): Notification.Builder {
        val b = Notification.Builder(ctx, channel)
            .setSmallIcon(R.drawable.ic_stat_mail)
            .setContentTitle(notice.title)
            .setContentText(notice.text)
            .setAutoCancel(true)
            .setCategory(Notification.CATEGORY_EMAIL)
            .setColor(ctx.getColor(R.color.bar))
            .setLocalOnly(prefs.localOnly)
        if (prefs.showOnLockScreen) {
            b.setVisibility(Notification.VISIBILITY_PUBLIC)
        } else {
            // 잠금화면용 문구: 보낸 사람·제목 없이
            b.setVisibility(Notification.VISIBILITY_PRIVATE)
            b.setPublicVersion(
                Notification.Builder(ctx, channel)
                    .setSmallIcon(R.drawable.ic_stat_mail)
                    .setContentTitle(publicTitle)
                    .setContentText("잠금을 풀면 보낸 사람과 제목이 보입니다")
                    .build(),
            )
        }
        if (notice.lines.size > 1) {
            val style = Notification.InboxStyle()
            notice.lines.forEach { style.addLine(it) }
            b.setStyle(style)
        } else if (notice.text.length > 40) {
            b.setStyle(Notification.BigTextStyle().bigText(notice.text))
        }
        return b
    }

    /** 일반 새 메일 알림. quiet 이면 소리 없이(조용한 시간). */
    fun newMail(ctx: Context, prefs: Prefs, notice: Rules.Notice, quiet: Boolean = false) {
        if (!canNotify(ctx)) return
        val id = nextId(prefs)
        val b = mailBuilder(ctx, prefs, if (quiet) CH_QUIET else CH_MAIL, notice, "새 업무메일")
            .setGroup(GROUP_MAIL)
            .setContentIntent(openApp(ctx, id, ACTION_HOME))
        ctx.getSystemService(NotificationManager::class.java).notify(id, b.build())
    }

    /** 챙길 메일 알림(메일 한 통에 하나). mailId 가 있으면 누를 때 그 메일을 연다. */
    fun importantMail(ctx: Context, prefs: Prefs, notice: Rules.Notice, mailId: String?) {
        if (!canNotify(ctx)) return
        val id = nextId(prefs)
        val b = mailBuilder(ctx, prefs, CH_IMPORTANT, notice, "챙길 메일")
            .setGroup(GROUP_IMPORTANT)
            .setContentIntent(openApp(ctx, id, if (mailId != null) ACTION_OPEN_MAIL else ACTION_HOME, mailId))
        ctx.getSystemService(NotificationManager::class.java).notify(id, b.build())
    }

    fun alert(ctx: Context, title: String, text: String) {
        if (!canNotify(ctx)) return
        ctx.getSystemService(NotificationManager::class.java).notify(
            ID_ALERT,
            Notification.Builder(ctx, CH_ALERT)
                .setSmallIcon(R.drawable.ic_stat_mail)
                .setContentTitle(title)
                .setContentText(text)
                .setStyle(Notification.BigTextStyle().bigText(text))
                .setAutoCancel(true)
                .setContentIntent(openApp(ctx))
                .build(),
        )
    }

    fun clearAlert(ctx: Context) = ctx.getSystemService(NotificationManager::class.java).cancel(ID_ALERT)

    /** 곧 자동 로그아웃된다는 예고. 연장할 수 있으면 [연장] 버튼을 붙인다(누르면 앱에서 본인 확인 후 연장). */
    fun expiryWarning(ctx: Context, remainingText: String, canExtend: Boolean) {
        if (!canNotify(ctx)) return
        val text = if (canExtend) "${remainingText} 뒤 웹메일에서 자동 로그아웃됩니다. 더 쓰려면 연장하세요(지문 등 본인 확인)."
        else "${remainingText} 뒤 웹메일에서 자동 로그아웃됩니다. 계속 알림을 받으려면 그 뒤에 다시 로그인해 주세요."
        val b = Notification.Builder(ctx, CH_ALERT)
            .setSmallIcon(R.drawable.ic_stat_mail)
            .setContentTitle("곧 자동 로그아웃됩니다")
            .setContentText(text)
            .setStyle(Notification.BigTextStyle().bigText(text))
            .setAutoCancel(true)
            .setContentIntent(openApp(ctx, RC_EXPIRY, if (canExtend) ACTION_EXTEND else ACTION_HOME))
        if (canExtend) {
            b.addAction(
                Notification.Action.Builder(
                    Icon.createWithResource(ctx, R.drawable.ic_stat_mail),
                    "${Rules.EXTEND_STEP_HOURS}시간 연장",
                    openApp(ctx, RC_EXPIRY_ACTION, ACTION_EXTEND),
                ).build(),
            )
        }
        ctx.getSystemService(NotificationManager::class.java).notify(ID_EXPIRY, b.build())
    }

    fun clearExpiry(ctx: Context) = ctx.getSystemService(NotificationManager::class.java).cancel(ID_EXPIRY)
}
