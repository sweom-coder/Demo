namespace WebmailNotifier;

/// <summary>
/// 절전 알림 판단(v0.7.7, 순수 판단). 절전에 들어갈 때 한 번만 알리고, 그때 못 보냈으면 깨어난 뒤 멈춰 있던 시간을 알린다.
/// 요즘 노트북은 절전 중에도 잠깐씩 저절로 깨므로, 사용자가 돌아왔거나 10분 넘게 깨어 있을 때만 '깨어남'으로 본다.
/// </summary>
public sealed class SleepWatch
{
    private static readonly TimeSpan AwakeEnough = TimeSpan.FromMinutes(10);
    private DateTime? _sleptAt, _wokeAt, _lastTick;
    private bool _told, _user;

    private bool Settled(DateTime now) => _wokeAt is { } w && (_user || now - w >= AwakeEnough);

    /// <summary>절전 직전. true 면 지금 알려야 한다(저절로 잠깐 깼다가 다시 자는 것이면 false).</summary>
    public bool OnSuspend(DateTime now)
    {
        bool isNew = _sleptAt is null || Settled(now);
        if (isNew)
        {
            // 앞선 절전을 아직 못 알렸으면 그 시작 시각을 이어 간다
            if (_sleptAt is null || _told) _sleptAt = now;
            _told = false;
        }
        _wokeAt = null;
        _user = false;
        return isNew;
    }

    /// <summary>절전 알림을 실제로 보냈는지.</summary>
    public void Told(bool ok) { if (ok) _told = true; }

    public void OnResume(DateTime now, bool user)
    {
        if (_sleptAt is null) return;
        _wokeAt ??= now;
        _user |= user;
    }

    /// <summary>30초마다. 알리지 못한 절전이 10분 넘게 있었고 이제 깨어났으면 (멈춘 때, 깨어난 때)를 한 번 돌려준다.</summary>
    public (DateTime From, DateTime To)? Tick(DateTime now, bool userActive)
    {
        // 절전 신호를 못 받고 멈춰 있었던 경우: 30초마다 도는 확인이 10분 넘게 비었다
        if (_lastTick is { } lt && now - lt >= PhoneStatus.GapMin)
        {
            if (_sleptAt is null) { _sleptAt = lt; _told = false; }
            _wokeAt = now;
        }
        _lastTick = now;
        if (_sleptAt is not { } s) return null;
        if (_wokeAt is null && now - s >= TimeSpan.FromMinutes(2)) _wokeAt = now;   // 깨어남 신호를 못 받음
        if (_wokeAt is not null) _user |= userActive;
        if (!Settled(now)) return null;
        var woke = _wokeAt!.Value;
        bool tell = !_told && woke - s >= PhoneStatus.GapMin;
        _sleptAt = _wokeAt = null;
        _told = _user = false;
        return tell ? (s, woke) : null;
    }
}
