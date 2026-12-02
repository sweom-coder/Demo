package app.webmailnotifier

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import app.webmailnotifier.core.Rules

/** 휴대폰 자체 알림. 외부 서버(텔레그램·푸시 서버 등)를 거치지 않는다. */
object Notifications {
    const val CH_STATUS = "status"
    const val CH_MAIL = "mail"
    const val CH_ALERT = "alert"
    const val ID_SERVICE = 1
    const val ID_ALERT = 2
    private const val GROUP_MAIL = "app.webmailnotifier.MAIL"

    fun createChannels(ctx: Context) {
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CH_STATUS, "확인 상태(상시)", NotificationManager.IMPORTANCE_MIN).apply {
            description = "백그라운드 확인 중임을 표시합니다. 끄면 확인이 멈출 수 있으니 '조용히'로 두세요."
            setShowBadge(false)
        })
        nm.createNotificationChannel(NotificationChannel(CH_MAIL, "새 업무메일", NotificationManager.IMPORTANCE_HIGH).apply {
            description = "받은메일함·감시 메일함에 새 메일이 오면 알립니다."
            lockscreenVisibility = Notification.VISIBILITY_PRIVATE
        })
        nm.createNotificationChannel(NotificationChannel(CH_ALERT, "로그인·연결 안내", NotificationManager.IMPORTANCE_DEFAULT).apply {
            description = "로그인이 필요하거나 웹메일 연결이 끊겼을 때 알립니다."
        })
    }

    private fun openApp(ctx: Context): PendingIntent =
        PendingIntent.getActivity(
            ctx, 0,
            Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )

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

    fun newMail(ctx: Context, prefs: Prefs, notice: Rules.Notice) {
        if (!canNotify(ctx)) return
        val nm = ctx.getSystemService(NotificationManager::class.java)
        // 잠금화면용 공개 문구: 보낸 사람·제목 없이 수만
        val public = Notification.Builder(ctx, CH_MAIL)
            .setSmallIcon(R.drawable.ic_stat_mail)
            .setContentTitle("새 업무메일")
            .setContentText("잠금을 풀면 보낸 사람과 제목이 보입니다")
            .build()
        val b = Notification.Builder(ctx, CH_MAIL)
            .setSmallIcon(R.drawable.ic_stat_mail)
            .setContentTitle(notice.title)
            .setContentText(notice.text)
            .setAutoCancel(true)
            .setContentIntent(openApp(ctx))
            .setCategory(Notification.CATEGORY_EMAIL)
            .setGroup(GROUP_MAIL)
            .setVisibility(if (prefs.showOnLockScreen) Notification.VISIBILITY_PUBLIC else Notification.VISIBILITY_PRIVATE)
            .setPublicVersion(public)
        if (notice.lines.size > 1) {
            val style = Notification.InboxStyle()
            notice.lines.forEach { style.addLine(it) }
            b.setStyle(style)
        } else if (notice.text.length > 40) {
            b.setStyle(Notification.BigTextStyle().bigText(notice.text))
        }
        val id = prefs.notificationSeq.let { if (it >= 100_000) 100 else it + 1 }
        prefs.notificationSeq = id
        nm.notify(id, b.build())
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
}
