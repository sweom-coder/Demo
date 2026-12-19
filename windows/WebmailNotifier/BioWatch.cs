namespace WebmailNotifier;

/// <summary>
/// 모바일생체인증 로그인 진행 지켜보기(v0.6.8). 로그인 화면 상태를 몇 초마다 받아
/// '휴대폰 인증 대기 시작 → 성공 / 실패 / 시간 초과'를 가려 알릴 일을 돌려준다. 아무것도 누르지 않는다(순수 판단).
/// </summary>
public sealed class BioWatch
{
    public enum State { Idle, Ready, Waiting, Failed, TimedOut, Done }
    public enum Event { None, WaitStarted, Failed, TimedOut, Succeeded }

    /// <summary>한 번 본 화면: 로그인 칸 있음·생체인증 골라짐·대기 안내 글자·실패 안내 글자·메일함 화면.</summary>
    public sealed record Snap(bool Form, bool BioChecked, string WaitText, string FailText, bool Webmail);

    public State Current { get; private set; } = State.Idle;
    public DateTime Since { get; private set; }
    /// <summary>마지막 실패 안내 글자(같은 글자가 남아 있어도 다시 알리지 않기 위함).</summary>
    public string LastFail { get; private set; } = "";
    public int TimeoutSec { get; set; } = 180;

    public void Reset() { Current = State.Idle; LastFail = ""; }

    public Event Step(Snap s, DateTime now)
    {
        bool newFail = s.FailText.Length > 0 && s.FailText != LastFail;
        bool waitingScreen = s.WaitText.Length > 0 || (!s.Form && !s.Webmail);

        if (s.Webmail && !s.Form)
        {
            var was = Current;
            Go(State.Done, now);
            return was is State.Waiting or State.TimedOut or State.Failed ? Event.Succeeded : Event.None;
        }

        switch (Current)
        {
            case State.Idle:
            case State.Done:
                if (s.Form && s.BioChecked) { Go(State.Ready, now); LastFail = s.FailText; }
                return Event.None;

            case State.Ready:
                if (s.Form && !s.BioChecked && s.WaitText.Length == 0) { Go(State.Idle, now); return Event.None; } // 사용자가 OTP로 바꿈
                if (newFail) { LastFail = s.FailText; Go(State.Failed, now); return Event.Failed; }
                if (waitingScreen) { Go(State.Waiting, now); return Event.WaitStarted; }
                return Event.None;

            case State.Waiting:
                if (newFail) { LastFail = s.FailText; Go(State.Failed, now); return Event.Failed; }
                if (s.Form && s.WaitText.Length == 0 && now - Since >= TimeSpan.FromSeconds(5))
                {
                    // 대기 안내 없이 로그인 칸만 다시 보임 → 거절·취소 등으로 로그인 화면으로 돌아옴
                    LastFail = s.FailText;
                    Go(State.Failed, now);
                    return Event.Failed;
                }
                if (now - Since >= TimeSpan.FromSeconds(Math.Clamp(TimeoutSec, 30, 900))) { Go(State.TimedOut, now); return Event.TimedOut; }
                return Event.None;

            case State.Failed:
            case State.TimedOut:
                if (newFail && Current == State.TimedOut) { LastFail = s.FailText; Go(State.Failed, now); return Event.Failed; }
                // 다시 [로그인]을 눌렀으면(로그인 칸이 사라짐 또는 새 대기 안내) 새 시도로 본다
                if (!s.Form && !s.Webmail) { Go(State.Waiting, now); return Event.WaitStarted; }
                if (s.Form && !s.BioChecked) { Go(State.Idle, now); return Event.None; }
                if (Current == State.Failed && s.Form && s.WaitText.Length > 0 && !newFail) { Go(State.Waiting, now); return Event.WaitStarted; }
                return Event.None;
        }
        return Event.None;
    }

    private void Go(State st, DateTime now)
    {
        if (st != Current) Since = now;
        Current = st;
    }

    /// <summary>지켜보기를 계속할지(로그인 화면에서 생체인증 진행 중이거나 결과를 기다리는 동안).</summary>
    public bool Active => Current is State.Ready or State.Waiting or State.Failed or State.TimedOut;
}
