using System.Runtime.InteropServices;

namespace WebmailNotifier;

/// <summary>
/// 알림이 조용히 사라지지 않게 하는 부분(v0.7.7): 휴대폰 알림 보관·다시 보내기, 꺼짐·절전 알림, 로그인 끊김 까닭과 재알림, 자동 실행 묻기.
/// </summary>
public sealed partial class MainForm
{
    // ───────────────────────── 휴대폰 알림 보관·다시 보내기 ─────────────────────────

    private bool _phoneSending;
    private int _phoneFailStreak;
    private DateTime _phoneNextTry = DateTime.MinValue;

    /// <summary>휴대폰(텔레그램)으로 상태 알림. 실패하면 보관했다가 다시 보낸다.</summary>
    private void SendPhone(string text, string topic = PhoneOutbox.Info)
    {
        if (!_s.TelegramStatusAlerts) return;
        Enqueue(new PhoneItem { At = DateTime.Now, Topic = topic, Text = text });
    }

    private void Enqueue(PhoneItem item)
    {
        if (PhoneAccount() is null) return;
        _s.PhonePending.Add(item);
        TrySave();
        _ = FlushPhoneAsync(force: true);
    }

    /// <summary>텔레그램을 쓰도록 설정돼 있으면 (토큰, Chat ID).</summary>
    private (string Token, string Chat)? PhoneAccount()
    {
        if (!_s.TelegramEnabled || _s.TelegramChatId.Length == 0) return null;
        var token = SecretStore.Unprotect(_s.TelegramTokenProtected);
        return token.Length == 0 ? null : (token, _s.TelegramChatId);
    }

    /// <summary>아직 나가지 않은 같은 종류의 알림을 거둔다(이미 로그인했는데 '로그인 필요'가 뒤늦게 가지 않도록).</summary>
    private int DropPending(string topic) => _s.PhonePending.RemoveAll(i => i.Topic == topic);

    /// <summary>
    /// 보관한 알림을 오래된 것부터 보낸다. 연결 문제면 멈추고 30초~5분 뒤(또는 인터넷이 다시 연결될 때) 이어서 보낸다.
    /// 텔레그램이 글 자체를 거절하면 그 알림만 버리고 기록한다.
    /// </summary>
    private async Task FlushPhoneAsync(bool force)
    {
        if (_phoneSending || _offTask is not null) return;
        if (!_s.TelegramEnabled)
        {
            if (_s.PhonePending.Count > 0) { _s.PhonePending.Clear(); TrySave(); }
            return;
        }
        if (_s.PhonePending.Count == 0 && _s.PhoneLost == 0) return;
        if (!force && DateTime.Now < _phoneNextTry) return;
        if (PhoneAccount() is not { } acc) return;
        _phoneSending = true;
        try
        {
            int sent = 0;
            bool wasFailing = _phoneFailStreak > 0;
            while (true)
            {
                _s.PhoneLost += PhoneOutbox.Prune(_s.PhonePending, DateTime.Now);
                if (!_s.TelegramStatusAlerts) _s.PhonePending.RemoveAll(i => i.Topic != PhoneOutbox.Mail);
                if (_s.PhonePending.Count == 0 && _s.PhoneLost > 0)
                {
                    _s.PhonePending.Add(new PhoneItem
                    {
                        At = DateTime.Now,
                        Topic = PhoneOutbox.Info,
                        Text = $"⚠️ 휴대폰으로 보내지 못한 새 메일 알림이 {_s.PhoneLost}건 있습니다.\nPC에서 메일함을 확인해 주세요.",
                    });
                    _s.PhoneLost = 0;
                    if (!_s.TelegramStatusAlerts) _s.PhonePending.Clear();
                }
                if (_s.PhonePending.Count == 0) break;
                var item = _s.PhonePending[0];
                var (text, html) = PhoneOutbox.Render(item, DateTime.Now, _s.PhoneDetail);
                var r = await Telegram.SendAsync(acc.Token, acc.Chat, text, html);
                if (r.Ok)
                {
                    _s.PhonePending.RemoveAll(i => i.Id == item.Id);
                    _s.LastPhoneError = "";
                    _phoneFailStreak = 0;
                    sent++;
                }
                else
                {
                    _s.LastPhoneError = $"{DateTime.Now:MM-dd HH:mm} {r.Error}";
                    var why = r.Error.Split('\n')[0];
                    if (r.Kind == Telegram.Fail.Rejected)
                    {
                        _s.PhonePending.RemoveAll(i => i.Id == item.Id);
                        if (item.Topic == PhoneOutbox.Mail) _s.PhoneLost++;
                        DisconnectLog.Add("휴대폰 알림을 텔레그램이 거절해 보내지 못함: " + why);
                    }
                    else
                    {
                        _phoneFailStreak++;
                        _phoneNextTry = DateTime.Now + PhoneOutbox.Backoff(_phoneFailStreak, r.Kind, r.RetryAfterSec);
                        if (_phoneFailStreak == 1) DisconnectLog.Add("휴대폰 알림 전송 실패, 보관했다가 다시 보냄: " + why);
                        break;
                    }
                }
                TrySave();
                if (_s.PhonePending.Count > 0) await Task.Delay(1100);   // 텔레그램은 한 대화에 1초 한 통까지
                if (!_s.TelegramEnabled) break;
            }
            if (wasFailing && sent > 0) DisconnectLog.Add($"보관한 휴대폰 알림 {sent}건 보냄");
        }
        finally
        {
            _phoneSending = false;
            TrySave();
            if (!IsDisposed) UpdateStatus();
        }
    }

    private void TrySave()
    {
        try { _s.Save(); } catch { /* 다음 저장 때 다시 */ }
    }

    // ───────────────────────── 꺼짐·절전 알림 ─────────────────────────

    private Task<bool>? _offTask;
    private readonly SleepWatch _sleep = new();
    private DateTime _lastAliveSave = DateTime.MinValue;

    /// <summary>꺼짐·절전을 휴대폰으로 알릴 조건(상태 알림을 켰고, 새 메일 확인이 켜져 있을 때).</summary>
    private bool OffAlertsOn => _s.Enabled && _s.TelegramStatusAlerts && PhoneAccount() is not null;

    /// <summary>시간이 없을 때 쓰는 바로 보내기. 화면 스레드가 기다려도 막히지 않게 다른 스레드에서 보낸다.</summary>
    private Task<bool> SendNow(string text, int timeoutMs)
    {
        if (PhoneAccount() is not { } acc) return Task.FromResult(false);
        return Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            return (await Telegram.SendAsync(acc.Token, acc.Chat, text, ct: cts.Token)).Ok;
        });
    }

    /// <summary>알리미가 꺼진다고 알린다(한 번만).</summary>
    private void StartOffNotice(PhoneStatus.Off why, int timeoutMs)
    {
        if (_offTask is not null) return;
        if (!OffAlertsOn) { _offTask = Task.FromResult(true); return; }   // 알릴 대상이 아님
        _offTask = SendNow(PhoneStatus.OffText(why, DateTime.Now), timeoutMs);
    }

    /// <summary>마지막으로 살아 있던 때와 '꺼진 것을 알렸는지'를 남긴다. 못 알렸으면 다시 켠 뒤 알린다.</summary>
    private void MarkOff(bool told)
    {
        _s.LastAliveAt = DateTime.Now;
        _s.OffUntold = !told;
        TrySave();
    }

    /// <summary>켤 때: 지난번에 꺼진 것을 알리지 못했고 10분 넘게 멈춰 있었으면 알린다.</summary>
    private void ReportGapAtStart()
    {
        var now = DateTime.Now;
        if (_s.OffUntold && OffAlertsOn && _s.LastAliveAt is { } last && now - last >= PhoneStatus.GapMin)
        {
            DisconnectLog.Add($"알리미가 {last:MM-dd HH:mm}쯤 꺼졌다가 다시 켜짐(꺼질 때 휴대폰으로 알리지 못함)");
            SendPhone(PhoneStatus.GapText(last, now));
        }
        // 오래 꺼져 있다 켠 것이면 지난번 '로그인 필요' 기록은 버리고 새로 알린다(지난 기록 때문에 조용히 넘어가지 않도록)
        if (_s.LastAliveAt is not { } la || now - la >= PhoneStatus.GapMin) ClearLoginLost();
        _s.OffUntold = true;   // 이번 실행이 알리지 못하고 끝나면 그대로 남는다
        _s.LastAliveAt = now;
        TrySave();
    }

    /// <summary>30초마다: 살아 있는 시각 남기기, 절전에서 깨어남 확인, 보관한 알림 보내기, 로그인 재알림.</summary>
    private void PhoneTick(DateTime now)
    {
        _s.LastAliveAt = now;
        if (now - _lastAliveSave >= TimeSpan.FromMinutes(5)) { _lastAliveSave = now; TrySave(); }
        if (_sleep.Tick(now, UserIdle.Get() < TimeSpan.FromMinutes(2)) is { } gap)
        {
            DisconnectLog.Add($"PC 절전 {gap.From:MM-dd HH:mm}~{gap.To:MM-dd HH:mm}(들어갈 때 휴대폰으로 알리지 못함)");
            if (OffAlertsOn) SendPhone(PhoneStatus.SleepGapText(gap.From, gap.To, now));
        }
        RemindLogin(now);
        _ = FlushPhoneAsync(force: false);
    }

    private const int WM_ENDSESSION = 0x0016, WM_POWERBROADCAST = 0x0218;
    private const int PBT_APMSUSPEND = 4, PBT_APMRESUMESUSPEND = 7, PBT_APMRESUMEAUTOMATIC = 18;
    private const long ENDSESSION_LOGOFF = 0x80000000;
    // 윈도우는 종료할 때 5초, 절전에 들어갈 때 2초쯤만 기다려 준다
    internal const int ShutdownWaitMs = 4000, SleepWaitMs = 1700;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterSuspendResumeNotification(IntPtr recipient, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterSuspendResumeNotification(IntPtr handle);

    private IntPtr _powerReg;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 요즘 노트북(모던 대기)은 등록한 창에만 절전 신호를 보낸다
        try { _powerReg = RegisterSuspendResumeNotification(Handle, 0); } catch { /* 신호가 없으면 확인이 빈 시간으로 알아챈다 */ }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_powerReg != IntPtr.Zero) { UnregisterSuspendResumeNotification(_powerReg); _powerReg = IntPtr.Zero; }
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_ENDSESSION && m.WParam != IntPtr.Zero) OnSessionEnding((m.LParam.ToInt64() & ENDSESSION_LOGOFF) != 0);
        else if (m.Msg == WM_POWERBROADCAST) OnPower((int)m.WParam);
        base.WndProc(ref m);
    }

    /// <summary>윈도우가 꺼지거나 로그아웃한다(확정된 뒤). 이 함수가 끝나면 윈도우가 프로세스를 끝낼 수 있어 잠깐 기다려 보낸다.</summary>
    private void OnSessionEnding(bool logOff)
    {
        try
        {
            StartOffNotice(logOff ? PhoneStatus.Off.LogOff : PhoneStatus.Off.Shutdown, ShutdownWaitMs - 300);
            bool told = WaitResult(_offTask!, ShutdownWaitMs);
            DisconnectLog.Add((logOff ? "윈도우 로그아웃" : "PC 종료·다시 시작") + "으로 알리미 꺼짐" + (OffAlertsOn ? told ? "(휴대폰으로 알림)" : "(휴대폰 알림은 못 보냄, 다시 켤 때 알림)" : ""));
            MarkOff(told);
            StopAndHideTray();
        }
        catch { /* 종료를 막지 않는다 */ }
    }

    private static bool WaitResult(Task<bool> t, int ms)
    {
        try { return t.Wait(ms) && t.Result; } catch { return false; }
    }

    private void OnPower(int ev)
    {
        var now = DateTime.Now;
        switch (ev)
        {
            case PBT_APMSUSPEND:
                if (_offTask is not null || !_sleep.OnSuspend(now)) return;
                bool ok = OffAlertsOn && WaitResult(SendNow(PhoneStatus.SleepText(now), SleepWaitMs - 100), SleepWaitMs);
                _sleep.Told(ok || !OffAlertsOn);
                DisconnectLog.Add("PC 절전 시작" + (!OffAlertsOn ? "" : ok ? "(휴대폰으로 알림)" : "(휴대폰 알림은 못 보냄, 깨어나면 알림)"));
                break;
            case PBT_APMRESUMEAUTOMATIC:
            case PBT_APMRESUMESUSPEND:
                _sleep.OnResume(now, user: ev == PBT_APMRESUMESUSPEND);
                // 깨어나면 30초 안에 연결 상태 확인
                _lastAttempt = now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(30);
                _lastRecover = DateTime.MinValue;
                _phoneNextTry = DateTime.MinValue;
                break;
        }
    }

    // ───────────────────────── 로그인 끊김: 까닭과 재알림 ─────────────────────────

    private readonly DateTime _startedAt = DateTime.Now;
    private (string Reason, DateTime At)? _dropHint;   // 웹메일 안내창에서 읽은 끊긴 까닭
    private bool _loginNeeded;                          // 이번 실행에서 로그인 화면인 것을 확인함
    private bool _loggedOutByUser;

    /// <summary>끊긴 까닭. 마지막 정상 확인 뒤에 뜬 안내창 글자 → 화면 글자 → 알리미가 아는 사정 순서로 본다.</summary>
    private string DropReason(string? screen = null)
    {
        if (_loggedOutByUser) return PhoneStatus.ByUser;
        if (_dropHint is { } h) return h.Reason;   // 로그인·정상 확인 때 지우므로 남아 있으면 그 뒤에 뜬 것
        if (PhoneStatus.ReasonFromText(screen) is { } r) return r;
        bool loggedInThisRun = _lastOkAt is not null || _s.LoginAt >= _startedAt;
        if (!loggedInThisRun) return PhoneStatus.NotYet;
        return _keepAlivePaused ? PhoneStatus.Paused : PhoneStatus.Unknown;
    }

    private void NoteDialogReason(string msg)
    {
        if (PhoneStatus.ReasonFromText(msg) is { } r) _dropHint = (r, DateTime.Now);
    }

    /// <summary>로그인이 필요하다고 알렸음을 기록(같은 끊김에 겹쳐 보내지 않고, 업무시간 재알림의 기준이 된다).</summary>
    private void MarkLoginLost(string reason)
    {
        _s.SessionNotified = true;
        _s.LoginLostAt = DateTime.Now;
        _s.LoginLostReason = reason;
        _s.LoginReminded = false;
    }

    /// <summary>다시 로그인됨: 끊김 기록을 지우고 아직 나가지 않은 로그인 알림을 거둔다.</summary>
    /// <param name="checkedFrom">정상 확인이면 그 확인을 시작한 때. 확인하는 사이에 뜬 안내창의 까닭은 지우지 않는다.</param>
    private void ClearLoginLost(DateTime? checkedFrom = null)
    {
        _loginNeeded = false;
        _loggedOutByUser = false;
        if (checkedFrom is null || _dropHint?.At < checkedFrom) _dropHint = null;
        _s.SessionNotified = false;
        _s.LoginLostAt = null;
        _s.LoginLostReason = "";
        _s.LoginReminded = false;
        DropPending(PhoneOutbox.Login);
    }

    private void RemindLogin(DateTime now)
    {
        if (!_loginNeeded || _loggingOut || !_s.Enabled || !_s.InActiveHours(now)) return;
        if (!PhoneStatus.ShouldRemind(_s.LoginLostAt, _s.LoginReminded, now)) return;
        _s.LoginReminded = true;
        var reason = _s.LoginLostReason.Length > 0 ? _s.LoginLostReason : PhoneStatus.Unknown;
        DisconnectLog.Add("로그인 필요 다시 알림(업무시간, 한 번): " + reason);
        Notify("아직 로그인하지 않았습니다", $"{PhoneStatus.When(_s.LoginLostAt!.Value, now)}부터 새 메일 알림이 멈춰 있습니다. 업무메일 알리미를 열어 로그인해 주세요.", ToolTipIcon.Warning);
        DropPending(PhoneOutbox.Login);
        SendPhone(PhoneStatus.RemindText(reason, _s.LoginLostAt.Value, now), PhoneOutbox.Login);
        TrySave();
    }

    // ───────────────────────── 자동 실행 묻기 ─────────────────────────

    private bool _askingAutoStart;

    /// <summary>윈도우를 켤 때 알리미도 켤지 한 번만 묻는다. 창이 숨어 있으면 창을 열 때 묻는다.</summary>
    private void AskAutoStartOnce()
    {
        if (_s.AutoStartAsked || _askingAutoStart || !_initDone || !Visible || Opacity < 1 || _exiting) return;
        _askingAutoStart = true;
        try
        {
            if (!SafeAutoStart())
            {
                var r = MessageBox.Show(this,
                    "윈도우를 켤 때 업무메일 알리미도 함께 켤까요?\n\n" +
                    "켜 두면 PC를 다시 시작한 뒤 알리미를 켜는 것을 잊어 알림을 놓치는 일이 줄어듭니다. 웹메일 로그인은 직접 하셔야 합니다.\n\n" +
                    "나중에 [설정] → 기본 설정에서 바꿀 수 있습니다.",
                    "자동 실행", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) SettingsForm.SetAutoStart(true);
            }
            _s.AutoStartAsked = true;
            TrySave();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "자동 실행을 켜지 못했습니다: " + ex.Message, "자동 실행", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _askingAutoStart = false; }
    }
}
