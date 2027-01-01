using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebmailNotifier;

/// <summary>
/// 공단 웹메일은 최상위 페이지(frameset)를 벗어나거나 새로고침하면 forceLogout 으로 강제 로그아웃된다.
/// 그래서 이 창은 로그인한 웹메일 화면을 계속 띄워 둔 채(트레이로 숨겨도 유지),
/// 안읽은 메일 수가 표시되는 '하위 프레임'만 새로고침해서 숫자를 읽는다. 최상위는 절대 이동시키지 않는다.
/// </summary>
public sealed partial class MainForm : Form
{
    private readonly AppSettings _s = AppSettings.Load();
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly bool _startHidden;

    private CoreWebView2Environment? _env;
    private bool _initStarted, _checking, _exiting, _readyToClose, _loggingOut, _prevPwVisible, _trayTipShown, _initDone;
    private DateTime _lastAttempt = DateTime.MinValue;
    private DateTime _lastKeepAlive = DateTime.MinValue;
    private bool _keepAlivePaused;
    private bool _inboxShown;            // 이번 확인에서 받은메일함 목록이 화면에 떠 있었는지
    private bool _rowsMissing;           // 목록은 떠 있는데 메일 줄을 하나도 못 읽음
    // v0.7.4: 목록을 못 읽어 휴대폰 알림을 잠깐 미뤄 둔 메일함(보낸 사람·제목과 함께 보내려고)
    private readonly PhoneHold _phoneHold = new();
    private readonly HashSet<string> _folderTried = new();   // 이번 확인에서 목록 읽기를 시도한 메일함
    private bool _gmailSending;
    private bool _topNavFailed;          // 최상위 페이지가 연결 오류로 안 열린 상태
    private DateTime _lastRecover = DateTime.MinValue;
    private int _errorStreak;
    private readonly SemaphoreSlim _loginLock = new(1, 1);
    private bool _loginFilled;           // 이번에 뜬 로그인 화면에 저장된 값을 채웠는지(또는 채울 게 없는지)
    private bool _bioPicked;             // 이번에 뜬 로그인 화면에서 '모바일생체인증' 고르기를 해 봤는지(v0.6.7, 한 화면에 한 번만)
    private bool _bioOn;                 // 그 결과 '모바일생체인증'이 골라져 있는지

    // ── v0.6.8 ──
    private readonly BioWatch _bio = new();
    private readonly System.Windows.Forms.Timer _bioTimer = new() { Interval = 2500 };
    private bool _bioBusy;
    private int _bioIdleTicks;
    private string _lastPick = "", _lastFill = "";
    private DateTime? _lastAssistAt;
    private string _lastDialog = "";
    private DateTime _lastFrameReload = DateTime.MinValue;   // 마지막으로 목록 프레임을 새로 고친(서버에 요청한) 때
    private DateTime? _refreshedFor;                          // '끊기기 직전 새로 고침'을 한 로그인
    private DateTime? _dropRecordedFor;                       // 세션 끝을 이미 기록한 로그인
    private bool _sessionOk;                                  // 마지막 확인이 정상(로그인 상태)이었는지
    private ImportantPopup? _impPopup;

    private DateTime _errorSince;
    private DateTime? _lastOkAt;
    private Icon? _trayIcon;

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        Text = $"업무메일 알리미 v{AppSettings.CurrentVersion}";
        // v0.6.9: 처음엔 로그인 화면 전체가 여유 있게 보이는 크기(약 1950×1450, 화면의 95% 안), 그 뒤엔 마지막 크기·위치
        StartPosition = FormStartPosition.Manual;
        var works = Screen.AllScreens.Select(sc => sc.WorkingArea).ToList();
        Bounds = WindowPlacement.Restore(_s.WindowBounds, works)
                 ?? WindowPlacement.Default(Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080));
        MinimumSize = WindowPlacement.Minimum;
        Icon = Icons.Create(size: 32);

        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        // v0.7.2: 맨 위 메뉴는 세 개만(짧은 이름 + 마우스 올리면 설명). 나머지는 [설정 ▾] 안으로.
        bar.Items.Add(Btn("🔄 새 메일 확인", () => _ = RunCheckAsync(manual: true), "지금 바로 새 메일이 있는지 확인합니다."));
        bar.Items.Add(Btn("📂 메일함 고르기", () => _ = PickFoldersAsync(), "알림을 받을 메일함(받은메일함·업체 등)을 체크로 고릅니다."));
        var more = new ToolStripDropDownButton("⚙ 설정") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "알림 시간·휴대폰 알림·로그인 저장 등" };
        more.DropDownItems.Add("기본 설정 (알림 시간·휴대폰 알림·로그인 저장)", null, (_, _) => OpenSettings());
        more.DropDownItems.Add("중요 메일 강조·로그인 알림", null, (_, _) => OpenExtraSettings());
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add("업데이트 확인", null, (_, _) => _ = CheckUpdateAsync(manual: true));
        more.DropDownItems.Add("메일 기록 폴더 열기", null, (_, _) => OpenMailLogFolder());
        more.DropDownItems.Add("끊김 기록 보기", null, (_, _) => ShowDisconnectLog());
        bar.Items.Add(more);

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);

        Controls.Add(_web);
        Controls.Add(bar);
        Controls.Add(statusStrip);

        var menu = new ContextMenuStrip();
        menu.Items.Add("열기", null, (_, _) => ShowMain());
        menu.Items.Add("새 메일 확인", null, (_, _) => _ = RunCheckAsync(manual: true));
        menu.Items.Add("설정", null, (_, _) => { ShowMain(); OpenSettings(); });
        var trayMore = new ToolStripMenuItem("기타");
        trayMore.DropDownItems.Add("중요 메일 강조·로그인 알림", null, (_, _) => { ShowMain(); OpenExtraSettings(); });
        trayMore.DropDownItems.Add("업데이트 확인", null, (_, _) => _ = CheckUpdateAsync(manual: true));
        trayMore.DropDownItems.Add("메일 기록 폴더 열기", null, (_, _) => OpenMailLogFolder());
        trayMore.DropDownItems.Add("끊김 기록 보기", null, (_, _) => ShowDisconnectLog());
        menu.Items.Add(trayMore);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료 (로그아웃)", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += (_, _) => ShowMain();
        SetTrayIcon(-1);
        _tray.Visible = true;

        _timer.Tick += (_, _) => OnTimer();
        _bioTimer.Tick += async (_, _) => await BioTickAsync();

        ResizeEnd += (_, _) => RememberBounds();
        Resize += (_, _) => { if (WindowState == FormWindowState.Maximized && !_s.WindowMaximized) RememberBounds(); };

        if (_startHidden)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Opacity = 0;
        }

        Load += async (_, _) => await InitAsync();
        Shown += (_, _) =>
        {
            if (!_startHidden && _s.WindowMaximized) WindowState = FormWindowState.Maximized;
            if (!_startHidden) return;
            HideToTray(silent: true);
            WindowState = FormWindowState.Normal;
            ShowInTaskbar = true;
            Opacity = 1;
        };
        VisibleChanged += (_, _) => { if (Visible && IsHandleCreated) BeginInvoke(AskAutoStartOnce); };
        FormClosing += OnFormClosing;
        // 절전·깨어남·윈도우 종료 신호는 WndProc(MainForm.Phone.cs)에서 받는다(v0.7.7)
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (_, e) =>
        {
            if (e.IsAvailable && IsHandleCreated) BeginInvoke(() => { _lastRecover = DateTime.MinValue; TryRecover(); _ = FlushPhoneAsync(force: true); });
        };
        UpdateStatus();
    }

    private void ShowDisconnectLog()
    {
        var text = DisconnectLog.ReadRecent() + "\n\n[세션 끊김 주기] " + SessionStats.Analyze(_s.SessionHistory, DateTime.Now, _s.KeepAliveIdleLimitMin).Summary;
        try { Clipboard.SetText(text); } catch { /* 무시 */ }
        MessageBox.Show(this, text + "\n\n(최근 60줄, 클립보드에 복사됨. 메일 내용은 적지 않습니다.)\n파일: " + DisconnectLog.FilePath,
            "끊김 기록", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenMailLogFolder()
    {
        if (!_s.MailLogEnabled && !Directory.Exists(_s.MailLogPath))
        {
            MessageBox.Show(this, "메일 기록이 꺼져 있습니다. [설정] → 'Claude 할 일 정리용 메일 기록'에서 켤 수 있습니다.", "메일 기록",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Directory.CreateDirectory(_s.MailLogPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_s.MailLogPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "메일 기록 폴더", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private static ToolStripButton Btn(string text, Action onClick, string? tip = null)
    {
        var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip ?? text };
        b.Click += (_, _) => onClick();
        return b;
    }

    // ───────────────────────── 초기화 ─────────────────────────

    private async Task InitAsync()
    {
        if (_initStarted) return;
        _initStarted = true;
        try
        {
            _env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppSettings.Dir, "WebView2"));
            await _web.EnsureCoreWebView2Async(_env);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "브라우저 엔진(WebView2)을 시작하지 못했습니다.\n\n" + ex.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var core = _web.CoreWebView2;
        WebViewSetup.ApplySettings(core);
        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += async (_, e) =>
        {
            // 최상위 페이지가 네트워크 오류로 열리지 않았는지 기록(취소·about:blank 는 제외)
            if (!core.Source.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                _topNavFailed = !e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled;
            await DetectLoginAsync();
        };
        core.FrameNavigationCompleted += async (_, _) => await DetectLoginAsync();
        core.NewWindowRequested += OnNewWindowRequested;
        core.ProcessFailed += OnProcessFailed;
        // v0.6.8: 웹메일 안내창(alert·confirm)을 알리미가 직접 받는다. 창을 안 쓰는 동안 뜬 안내창이 화면 스크립트를 멈춰
        // '응답하지 않음(멈춤)'으로 이어지던 것을 막고, 세션 관련 안내 글자를 끊김 기록에 남긴다.
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.ScriptDialogOpening += OnScriptDialog;
        core.DocumentTitleChanged += (_, _) => Text = $"{core.DocumentTitle} - 업무메일 알리미 v{AppSettings.CurrentVersion}";

        if (string.IsNullOrWhiteSpace(_s.HomeUrl))
        {
            // 배포본에는 기관 주소가 없다: 처음 한 번 입력받는다(설정에서 바꿀 수 있음)
            var url = Dialogs.Prompt(this, "웹메일 주소", "업무 웹메일 주소를 입력하세요.\n예: https://webmail.기관.or.kr/", "https://");
            if (url is null || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            {
                _status.Text = "웹메일 주소가 없습니다. [설정]에서 웹메일 주소를 넣어 주세요.";
            }
            else
            {
                _s.HomeUrl = u.ToString();
                _s.Save();
            }
        }
        if (!string.IsNullOrWhiteSpace(_s.HomeUrl)) core.Navigate(_s.HomeUrl);

        _timer.Start();
        ReportGapAtStart();
        UserIdle.PreventSleep(_s.PreventSleep);
        SettingsForm.RefreshAutoStartPath();
        // 이전 버전의 메일함 선택 창에서 잘못 고를 수 있었던 항목(상단 메뉴·메일 목록 글자) 정리
        if (_s.Folders.RemoveAll(f => MailAnalyzer.IsNoiseLine(f.Name)) > 0) _s.Save();
        if (_s.LoadProblem.Length > 0)
            MessageBox.Show(this, _s.LoadProblem, "설정 파일", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        UpdateStatus();
        _initDone = true;
        AskAutoStartOnce();
    }

    /// <summary>
    /// 브라우저 엔진 오류(v0.6.4). 화면 프로세스가 죽거나 멈추면 다시 불러오고(다시 로그인 필요),
    /// 엔진 전체가 죽으면 알리미를 트레이로 다시 시작한다.
    /// </summary>
    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        var kind = e.ProcessFailedKind;
        DisconnectLog.Add($"브라우저 엔진 오류: {kind} ({e.Reason}, 코드 {e.ExitCode})");
        if (_exiting || _loggingOut) return;
        BeginInvoke(() =>
        {
            switch (kind)
            {
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    RecordSessionEnd(SessionStats.Engine);
                    _s.Save();
                    DisconnectLog.Add("브라우저 엔진이 종료돼 알리미를 다시 시작합니다(다시 로그인 필요)");
                    SendPhone("🔒 업무메일 알리미: 브라우저 엔진이 멈춰 알리미를 다시 시작했습니다.\nPC에서 다시 로그인해 주세요.", PhoneOutbox.Login);
                    MarkLoginLost(PhoneStatus.Stuck);
                    RestartApp();
                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    RecordSessionEnd(SessionStats.Engine);
                    try { _web.CoreWebView2?.Reload(); } catch (Exception ex) { DisconnectLog.Add("다시 불러오기 실패: " + ex.Message); }
                    Notify("다시 로그인해 주세요", "웹메일 화면이 멈춰 다시 불러왔습니다. 업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                    SendPhone("🔒 업무메일 알리미: 웹메일 화면이 멈춰 다시 불러왔습니다.\nPC에서 다시 로그인해 주세요.", PhoneOutbox.Login);
                    MarkLoginLost(PhoneStatus.Stuck);   // 이어서 뜨는 '로그인 필요' 알림을 겹쳐 보내지 않음
                    break;
                default:
                    // 프레임·보조 프로세스 오류는 다음 확인의 자동 복구에 맡긴다
                    _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(30);
                    break;
            }
        });
    }

    /// <summary>엔진이 죽었을 때 새 프로세스로 다시 시작(트레이로). 새 프로세스는 이 프로세스가 끝나길 기다린다.</summary>
    private void RestartApp()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--tray --restart")
                { UseShellExecute = false });
        }
        catch (Exception ex) { DisconnectLog.Add("다시 시작 실패: " + ex.Message); return; }
        _exiting = true;
        _restarting = true;
        _readyToClose = true;   // 엔진이 죽어 로그아웃 버튼을 누를 수 없음
        Close();
    }

    // ───────────────────────── 탐색 · 팝업 ─────────────────────────

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // 사용자가 메일 본문의 외부 링크를 누르면 기본 브라우저로. (로그인 리다이렉트 등 자동 이동은 허용)
        if (e.IsUserInitiated && WebViewSetup.IsExternal(e.Uri, _s.HomeUrl))
        {
            e.Cancel = true;
            WebViewSetup.OpenInBrowser(e.Uri);
        }
    }

    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (e.IsUserInitiated && WebViewSetup.IsExternal(e.Uri, _s.HomeUrl))
        {
            e.Handled = true;
            WebViewSetup.OpenInBrowser(e.Uri);
            return;
        }
        if (_env is null) return;

        // 메일 쓰기·첨부 미리보기 등 웹메일 팝업은 별도 창으로 (window.opener 유지)
        var deferral = e.GetDeferral();
        try
        {
            var popup = new PopupForm(_env, _s.HomeUrl, e.WindowFeatures, OnNewWindowRequested);
            popup.Show(this);
            await popup.ReadyAsync();
            e.NewWindow = popup.Core;
            e.Handled = true;
        }
        catch
        {
            e.Handled = false;
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>
    /// 비밀번호 칸이 보이던 화면에서 사라지면 '직접 로그인 완료'로 본다.
    /// v0.6.5: 로그인 화면이 떠 있으면 저장된 아이디·비밀번호를 칸에 채우고(버튼은 누르지 않음) 사용자가 넣는 값을 지켜보다가,
    /// 로그인에 성공한 뒤에만 이 PC에 암호화해 저장한다.
    /// </summary>
    private async Task DetectLoginAsync()
    {
        if (_web.CoreWebView2 is null || _loggingOut) return;
        await _loginLock.WaitAsync();
        try
        {
            // 로그인 칸이 늦게 그려지는 화면을 위해 몇 번 다시 본다
            foreach (var wait in new[] { 800, 1200, 2500 })
            {
                await Task.Delay(wait);
                var core = _web.CoreWebView2;
                if (core is null || _loggingOut) return;
                if (core.Source.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
                var r = await core.ExecuteScriptAsync(MailAnalyzer.PasswordVisibleJs);
                bool pwVisible = r == "true";
                if (_prevPwVisible && !pwVisible)
                {
                    _s.LoginAt = DateTime.Now;
                    ClearLoginLost();
                    _s.Save();
                    SetTrayIcon(_s.LastCount);
                    UpdateStatus();
                    // 로그인 직후 20초 뒤 첫 확인
                    _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(20);
                    await SaveLoginIfTypedAsync(core);
                }
                _prevPwVisible = pwVisible;
                if (!pwVisible) { _loginFilled = false; _bioPicked = false; return; }
                StartBioWatch();
                if (await AssistLoginFormAsync(core)) return;
            }
        }
        catch
        {
            // 페이지 전환 중 오류는 무시
        }
        finally
        {
            _loginLock.Release();
        }
    }

    /// <summary>
    /// 로그인 화면: '모바일생체인증' 골라 두기(v0.6.7) + 지켜보기 시작 + 저장된 값 채우기. 각각 한 화면에 한 번만.
    /// 사용자가 그 뒤 OTP로 바꿔 골라도 다시 건드리지 않는다. 할 일을 다 했으면(또는 할 게 없으면) true.
    /// </summary>
    private async Task<bool> AssistLoginFormAsync(CoreWebView2 core)
    {
        string? pick = null;
        if (_s.PreferBioLogin && !_bioPicked)
        {
            pick = LoginAssist.JsString(await core.ExecuteScriptAsync(LoginAssist.PickBioJs));
            if (pick is null or "noform") return false;   // 로그인 칸이 아직 안 그려짐 → 다시 봄
            _bioPicked = true;
            _lastPick = pick;
            _lastAssistAt = DateTime.Now;
            _bioOn = pick is "ok" or "already";
        }
        bool bio = _s.PreferBioLogin && _bioOn;
        if (pick == "ok" && !_s.SaveLogin)
            _status.Text = "로그인 방식을 '모바일생체인증'으로 골라 두었습니다. [로그인]을 누른 뒤 휴대폰에서 인증하세요. (OTP로 바꾸려면 OTP를 직접 고르세요)";
        if (!_s.SaveLogin) return true;
        var watch = LoginAssist.JsString(await core.ExecuteScriptAsync(LoginAssist.WatchJs));
        if (watch is not ("ok" or "watching")) return false;
        if (_loginFilled) return true;
        var saved = LoginAssist.Load(_s, SecretStore.Unprotect);
        if (saved is null)
        {
            _loginFilled = true;
            _lastFill = "저장된 값 없음";
            _lastAssistAt = DateTime.Now;
            if (pick == "ok")
                _status.Text = "로그인 방식을 '모바일생체인증'으로 골라 두었습니다. [로그인]을 누른 뒤 휴대폰에서 인증하세요. (OTP로 바꾸려면 OTP를 직접 고르세요)";
            return true;
        }
        var fill = LoginAssist.JsString(await core.ExecuteScriptAsync(LoginAssist.BuildFillJs(saved.Id, saved.Pw)));
        _loginFilled = fill != "noform";
        _lastFill = fill ?? "응답 없음";
        _lastAssistAt = DateTime.Now;
        if (fill == "ok")
            _status.Text = bio
                ? $"저장된 로그인 정보({_s.LoginIdHint})를 채우고 '모바일생체인증'을 골라 두었습니다. [로그인]을 누른 뒤 휴대폰에서 인증하세요."
                : $"저장된 로그인 정보({_s.LoginIdHint})를 채웠습니다. [로그인] 버튼을 누르고 OTP는 직접 입력하세요.";
        return _loginFilled;
    }

    /// <summary>로그인에 성공한 직후: 방금 사용자가 넣은 아이디·비밀번호가 있으면 이 PC에 암호화해 저장.</summary>
    private async Task SaveLoginIfTypedAsync(CoreWebView2 core)
    {
        if (!_s.SaveLogin) { await core.ExecuteScriptAsync(LoginAssist.ClearJs); return; }
        var typed = LoginAssist.ParseTaken(await core.ExecuteScriptAsync(LoginAssist.TakeJs));
        if (typed is null) return;
        if (LoginAssist.Store(_s, typed, SecretStore.Protect, SecretStore.Unprotect))
        {
            _s.Save();
            Notify("로그인 정보 저장", $"아이디({_s.LoginIdHint})·비밀번호를 이 PC에 암호화해 저장했습니다. 다음 로그인 화면에서 칸을 채워 둡니다(버튼·OTP는 직접). 끄기: 설정 > 로그인 정보 저장.", ToolTipIcon.Info);
        }
    }

    // ───────────────────────── 새 메일 확인 ─────────────────────────

    /// <summary>연결 오류 화면이면 네트워크가 살아난 뒤 웹메일 주소로 다시 접속(1분 간격).</summary>
    private async void TryRecover()
    {
        var core = _web.CoreWebView2;
        if (!_topNavFailed || core is null || _loggingOut) return;
        if (DateTime.Now - _lastRecover < TimeSpan.FromMinutes(1)) return;
        // 네트워크 사용 가능 여부(GetIsNetworkAvailable)는 VPN·가상 어댑터 환경에서 틀리게 나올 수 있어 조건으로 쓰지 않는다.
        // 오프라인이면 다시 접속해도 같은 오류 화면이 뜰 뿐이고, 1분 간격이라 부담이 없다.
        _lastRecover = DateTime.Now;
        try
        {
            // 안전장치: 지금 화면이 웹메일이면(다운로드 등으로 잘못 표시된 경우) 다시 접속하지 않음
            var page = MailAnalyzer.ParseScriptResult(await core.ExecuteScriptAsync(MailAnalyzer.ExtractJs));
            if (MailAnalyzer.LooksLikeWebmail(page)) { _topNavFailed = false; return; }
        }
        catch { /* 오류 화면이면 스크립트가 실패할 수 있음 → 다시 접속 */ }
        _status.Text = "웹메일에 다시 연결하는 중…";
        core.Navigate(_s.HomeUrl);
    }

    private void OnTimer()
    {
        TryRecover();
        if (Updater.Token is not null && (_s.LastUpdateCheck is not { } lu || DateTime.Now - lu > TimeSpan.FromHours(20)))
            _ = CheckUpdateAsync(manual: false);
        var now = DateTime.Now;
        PhoneTick(now);
        if (_checking || _loggingOut) return;
        if (_s.SessionExpired(now))
        {
            _ = ExpireSessionAsync();
            return;
        }
        if (now - _lastAttempt >= TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)))
            _ = RunCheckAsync(manual: false);
        KeepAlive(now);
        SessionCare(now);
    }

    /// <summary>
    /// PC를 쓰는 동안에만 3분마다 웹메일에 '사용 중' 신호를 보내 유휴 로그아웃을 막는다.
    /// PC 입력이 설정 시간 이상 없거나 화면이 잠기면 멈춰서, 자리를 비운 PC는 웹메일 규칙대로 로그아웃되게 둔다.
    /// </summary>
    private async void KeepAlive(DateTime now)
    {
        var core = _web.CoreWebView2;
        if (!_s.KeepAliveEnabled || core is null || _loggingOut || _s.LoginAt is null) return;
        bool idle = !_s.KeepAliveAlways && UserIdle.Get() >= TimeSpan.FromMinutes(Math.Max(1, _s.KeepAliveIdleLimitMin));
        if (idle != _keepAlivePaused)
        {
            _keepAlivePaused = idle;
            UpdateStatus();
        }
        if (idle || now - _lastKeepAlive < TimeSpan.FromMinutes(3)) return;
        _lastKeepAlive = now;
        try { await core.ExecuteScriptAsync(MailAnalyzer.KeepAliveJs); }
        catch { /* 페이지 전환 중이면 다음에 */ }
    }

    /// <summary>창을 사용자가 보고 있지 않은지(트레이·최소화·다른 창 사용 중).</summary>
    private bool NotInActiveUse => !Visible || WindowState == FormWindowState.Minimized || ActiveForm is null
                                   || UserIdle.Get() >= TimeSpan.FromMinutes(2); // 창이 앞에 있어도 2분 넘게 입력이 없으면 안 쓰는 중

    private async Task RunCheckAsync(bool manual)
    {
        var core = _web.CoreWebView2;
        if (_checking || _loggingOut || core is null) return;
        var now = DateTime.Now;
        if (!manual && (!_s.Enabled || !_s.InActiveHours(now))) return;
        if (_s.SessionExpired(now))
        {
            await ExpireSessionAsync();
            return;
        }

        _checking = true;
        _lastAttempt = now;
        _status.Text = "새 메일 확인 중…";
        CheckResult r;
        PageSnapshot? page = null;
        List<MailRow> rows = new();
        var folderNew = new Dictionary<string, List<MailRow>>();
        var folderDiag = new Dictionary<string, string>();
        _folderTried.Clear();
        var reloadNote = "";
        try
        {
            // 목록 프레임만 새로고침 — 최상위는 건드리지 않음.
            // 창을 쓰는 중에는 (메일 작성 중일 수 있으므로) 수동 확인일 때만 새로고침.
            if ((manual || NotInActiveUse) && !string.IsNullOrEmpty(_s.RefreshFramePath))
            {
                var reloaded = await JsAsync(core,
                    MailAnalyzer.BuildReloadFrameJs(_s.RefreshFramePath, _s.RefreshFrameUrl));
                reloadNote = reloaded == "true" ? "함" : $"안 함({reloaded.Trim('"')})";
                if (reloaded == "true")
                {
                    _lastFrameReload = DateTime.Now;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_s.RenderWaitSec, 1, 30)));
                }
            }
            page = MailAnalyzer.ParseScriptResult(await JsAsync(core, MailAnalyzer.ExtractJs));
            // 최상위 이동이 실패로 기록됐어도(다운로드·중단된 이동 등) 화면이 웹메일이면 정상으로 본다.
            // 실제 연결 오류 화면일 때만 '연결 실패'로 처리한다.
            if (_topNavFailed)
            {
                if (!MailAnalyzer.LooksLikeWebmail(page))
                    throw new InvalidOperationException("웹메일에 연결하지 못했습니다(인터넷 연결 확인). 자동으로 다시 접속합니다.");
                _topNavFailed = false;
            }
            TryAutoSetup(page);
            r = MailAnalyzer.Analyze(page, _s);
            // 메일 목록 줄(보낸 사람·제목)을 읽는다. 받은메일함 목록인지는 따로 판단(_inboxShown) —
            // v0.6.2까지는 받은메일함 글자를 못 찾으면 아예 읽지 않아, 실패가 드러나지 않았다.
            _inboxShown = r.Status == CheckStatus.Ok && MailAnalyzer.InboxListShown(page);
            if (r.Status == CheckStatus.Ok)
            {
                rows = await ReadRowsAsync(core);
                // 숫자는 늘었는데 목록에 아직 새 줄이 안 보이면(목록이 늦게 그려지는 경우) 잠깐 기다렸다 다시 읽는다
                bool increased = _s.LastCount >= 0 && r.Count > _s.LastCount && _s.SeenMailKeys.Count > 0;
                for (int retry = 0; increased && retry < 2 && !rows.Any(x => !_s.SeenMailKeys.Contains(x.Key)); retry++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    rows = await ReadRowsAsync(core);
                }
                // 받은메일함 밖 메일함(업체·국토부 등)의 숫자가 늘었으면 그 목록만 잠깐 띄워 보낸 사람·제목을 읽는다
                if (_inboxShown && (manual || NotInActiveUse))
                    folderNew = await ReadFolderRowsAsync(core, page, rows, folderDiag);
            }
        }
        catch (Exception ex)
        {
            r = new CheckResult(CheckStatus.Error, -1, "확인 실패: " + ex.Message);
        }

        _s.LastCheckAt = DateTime.Now;
        _s.LastStatus = r.Message;

        // 연결 끊김: 3번 연속 실패하면 한 번 알리고, 다시 연결되면 알림
        if (r.Status == CheckStatus.Error)
        {
            _errorStreak++;
            if (_errorStreak == 1) _errorSince = DateTime.Now;
            var snip = page is null ? "" : MailAnalyzer.ScreenSnippet(page);
            if (page is not null && !_topNavFailed && MailAnalyzer.LooksSessionEnded(page))
                SessionEndedScreen(core, manual, snip);
            else
                await RecoverAsync(core, manual, r.Message + (snip.Length > 0 ? $" [화면: {snip}]" : ""));
            if (_errorStreak >= 3 && !_s.DisconnectNotified && !manual && _topNavFailed)
            {
                Notify("웹메일 연결 끊김", "웹메일에 연결하지 못하고 있습니다. 인터넷 연결을 확인해 주세요.", ToolTipIcon.Warning);
                SendPhone("⚠️ 업무메일 알리미: 웹메일 연결이 끊겼습니다.\n그동안 새 메일 알림이 오지 않습니다. PC의 인터넷 연결을 확인해 주세요.", PhoneOutbox.Net);
                _s.DisconnectNotified = true;
            }
        }
        else
        {
            if (_errorStreak > 0)
                DisconnectLog.Add(r.Status == CheckStatus.LoginRequired
                    ? $"로그인 화면으로 바뀜(다시 로그인 필요, 복구 아님) ({_errorStreak}번 실패 뒤, {(DateTime.Now - _errorSince).TotalMinutes:0}분 만)"
                    : $"다시 읽힘: {r.Message} ({_errorStreak}번 실패 뒤, {(DateTime.Now - _errorSince).TotalMinutes:0}분 만)");
            _errorStreak = 0;
            if (_s.DisconnectNotified)
            {
                _s.DisconnectNotified = false;
                // 끊겼다는 알림이 아직 못 나갔으면 한 통으로 합친다
                int unsent = DropPending(PhoneOutbox.Net);
                // 로그인 화면으로 돌아온 것이면 '다시 연결됨' 대신 아래의 '로그인 필요' 알림만 보낸다
                if (r.Status != CheckStatus.LoginRequired) SendPhone(unsent > 0 && _errorSince > DateTime.MinValue
                    ? $"✅ 업무메일 알리미: {PhoneStatus.When(_errorSince, DateTime.Now)}부터 끊겼던 웹메일에 다시 연결됐습니다.\n그동안 새 메일 알림이 멈춰 있었습니다."
                    : "✅ 업무메일 알리미: 웹메일에 다시 연결됐습니다.", PhoneOutbox.Net);
            }
        }

        var prevCounts = _s.Folders.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First().LastCount);
        _sessionOk = r.Status == CheckStatus.Ok;
        switch (r.Status)
        {
            case CheckStatus.Ok:
                _lastOkAt = DateTime.Now;
                ClearLoginLost(now);
                _s.LoginAt ??= DateTime.Now;
                NotifyNewMail(r, page!, rows, folderNew);
                SetTrayIcon(r.Count);
                break;
            case CheckStatus.LoginRequired:
                RecordSessionEnd(SessionStats.Server);
                SetTrayIcon(-1, warn: true);
                _loginNeeded = true;
                if (!manual && !_s.SessionNotified) AlertLoginNeeded(DropReason());
                else if (_s.SessionNotified && _s.LoginLostAt is null) _s.LoginLostAt = DateTime.Now;   // v0.7.6 이전 기록: 재알림 기준만 잡음
                break;
        }
        _s.Save();
        _checking = false;
        UpdateStatus();

        if (manual)
            await ShowDiagAsync(r, page, rows, reloadNote, folderDiag, prevCounts);
    }

    /// <summary>
    /// Claude 할 일 정리용 메일 기록(설정에서 켰을 때만). 처음 보는 받은메일함 줄의 보낸 사람·제목·시각·크기만
    /// PC 폴더에 덧붙인다. 실패해도 알림 동작에는 영향 없이 상태줄에만 표시.
    /// </summary>
    private void WriteMailLog(List<MailRow> unseen)
    {
        if (!_s.MailLogEnabled) return;
        try
        {
            var dir = _s.MailLogPath;
            var today = DateTime.Today;
            if (_s.LastMailLogPrune?.Date != today)
            {
                MailLog.Prune(dir, today, _s.MailLogKeepDays);
                _s.LastMailLogPrune = DateTime.Now;
            }
            if (unseen.Count > 0) MailLog.Append(dir, unseen, DateTimeOffset.Now, "받은메일함", _s.MailLogAddrDomainOnly);
            _s.LastMailLogError = "";
        }
        catch (Exception ex)
        {
            _s.LastMailLogError = $"{DateTime.Now:MM-dd HH:mm} {ex.Message}";
        }
    }

    /// <summary>
    /// Gmail 알림(설정에서 켰을 때만): 새 메일을 대기 목록에 넣고, 보낼 시간대이면 한 통으로 묶어 보낸다.
    /// 실패하면 다음 확인 때 한 번만 다시 보내고, 또 실패하면 그 묶음은 버리고 상태줄·휴대폰 상태 알림으로 알린다.
    /// </summary>
    private async void QueueGmail(List<MailRow> unseen, int unreadCount)
    {
        if (!_s.GmailAlertEnabled) return;
        if (unseen.Count > 0) _s.GmailPending = GmailAlert.AddPending(_s.GmailPending, unseen);
        var now = DateTime.Now;
        if (_gmailSending || _s.GmailPending.Count == 0) return;
        if (!GmailAlert.InWindow(now, _s.GmailStartHour, _s.GmailEndHour, _s.GmailWeekdaysOnly)) return;
        if (_s.GmailSentDay?.Date != now.Date) { _s.GmailSentDay = now.Date; _s.GmailSentToday = 0; }
        if (_s.GmailSentToday >= Math.Max(1, _s.GmailDailyMax))
        {
            _s.LastGmailError = $"{now:MM-dd HH:mm} 오늘 발송 상한({_s.GmailDailyMax}통)에 닿아 멈춤";
            UpdateStatus();
            return;
        }
        var batch = _s.GmailPending.ToList();
        var (subject, body) = GmailAlert.Build(batch, _s.GmailDetail, unreadCount, now);
        _gmailSending = true;
        string err;
        try { err = await GmailAlert.SendAsync(_s.GmailAddress, SecretStore.Unprotect(_s.GmailAppPasswordProtected), subject, body); }
        finally { _gmailSending = false; }
        if (err.Length == 0)
        {
            var sent = new HashSet<string>(batch.Select(b => b.Id));
            _s.GmailPending = _s.GmailPending.Where(p => !sent.Contains(p.Id)).ToList();
            _s.GmailSentToday++;
            _s.GmailFailStreak = 0;
            _s.LastGmailError = "";
        }
        else
        {
            _s.GmailFailStreak++;
            _s.LastGmailError = $"{now:MM-dd HH:mm} {err}";
            if (_s.GmailFailStreak >= 2)
            {
                var sent = new HashSet<string>(batch.Select(b => b.Id));
                _s.GmailPending = _s.GmailPending.Where(p => !sent.Contains(p.Id)).ToList();
                _s.GmailFailStreak = 0;
                SendPhone($"⚠️ 업무메일 알리미: Gmail 알림을 보내지 못했습니다({batch.Count}통 분). PC의 [설정] → Gmail 알림을 확인해 주세요.");
            }
        }
        _s.Save();
        UpdateStatus();
    }

    /// <summary>
    /// 화면 스크립트 실행(최대 20초). 화면이 멈추면 ExecuteScriptAsync 가 끝나지 않아 확인이 영영 '진행 중'에 걸릴 수 있어
    /// 시간을 넘기면 실패로 본다(v0.6.4).
    /// </summary>
    private static async Task<string> JsAsync(CoreWebView2 core, string script, int timeoutSec = 20)
    {
        var t = core.ExecuteScriptAsync(script);
        if (await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(timeoutSec))) != t)
            throw new TimeoutException("웹메일 화면이 응답하지 않습니다(멈춤)");
        return await t;
    }

    /// <summary>
    /// 웹메일 화면을 못 읽었을 때 자동 복구(v0.6.4). 1·2번째 실패: 목록 프레임만 원래 주소로 다시 불러오고 1분 뒤 다시 확인.
    /// 3번째 실패: 첫 화면으로 다시 접속(서버가 로그아웃시키므로 다시 로그인 필요) + PC·휴대폰 알림.
    /// </summary>
    private async Task<Recovery.Step> RecoverAsync(CoreWebView2 core, bool manual, string reason)
    {
        var step = Recovery.Decide(_errorStreak, manual, _topNavFailed);
        switch (step)
        {
            case Recovery.Step.ReloadFrame:
                string res;
                try { res = (await JsAsync(core, MailAnalyzer.BuildForceReloadFrameJs(_s.RefreshFramePath), 10)).Trim('"'); }
                catch (Exception ex) { res = "실패 " + ex.Message; }
                DisconnectLog.Add($"화면 못 읽음({_errorStreak}번째{(manual ? ", 수동" : "")}): {reason} → 목록 프레임 다시 불러오기: {res}");
                break;
            case Recovery.Step.ReconnectHome:
                DisconnectLog.Add($"화면 못 읽음({_errorStreak}번째): {reason} → 첫 화면으로 다시 접속(다시 로그인 필요)");
                RecordSessionEnd(SessionStats.Stuck);
                try { core.Navigate(_s.HomeUrl); } catch (Exception ex) { DisconnectLog.Add("다시 접속 실패: " + ex.Message); }
                Notify("다시 로그인해 주세요", "웹메일 화면이 멈춰 다시 접속했습니다. 업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                var lost = _dropHint?.Reason ?? PhoneStatus.Stuck;   // 안내창으로 까닭을 알고 있으면 그것을 적는다
                SendPhone(PhoneStatus.LoginText(lost), PhoneOutbox.Login);
                _s.DisconnectNotified = true;
                MarkLoginLost(lost);   // 이어서 뜨는 '로그인 필요' 알림을 겹쳐 보내지 않음
                break;
        }
        if (step != Recovery.Step.None && !manual)
            _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + Recovery.NextCheckDelay(step, _s.IntervalMin);
        return step;
    }

    private const int MaxFolderVisits = 3;

    /// <summary>
    /// 감시 메일함 중 안읽은 수가 늘어난 곳만, 메일함 이름을 눌러 그 **목록**을 띄우고 줄(보낸 사람·제목)을 읽은 뒤 받은메일함으로 돌아온다.
    /// 메일은 열지 않으므로 읽음 처리되지 않는다. 메일 작성 중이면 아무것도 누르지 않는다. 메일함 숫자(LastCount)는 여기서 바꾸지 않는다.
    /// </summary>
    private async Task<Dictionary<string, List<MailRow>>> ReadFolderRowsAsync(CoreWebView2 core, PageSnapshot page, List<MailRow> inboxRows,
        Dictionary<string, string> diag, List<FolderWatch>? test = null)
    {
        var result = new Dictionary<string, List<MailRow>>();
        var targets = new List<(FolderWatch f, int inc)>();
        if (test is not null) targets.AddRange(test.Select(f => (f, 0)));
        else
            foreach (var f in _s.Folders)
            {
                var n = MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath);
                int inc = n is { } c && f.LastCount >= 0 && c > f.LastCount ? c - f.LastCount : 0;
                // 휴대폰 알림을 미뤄 둔 메일함도 이번에 함께 읽는다(v0.7.4)
                inc += _phoneHold.Held(f.Name);
                if (inc > 0) targets.Add((f, inc));
            }
        if (targets.Count == 0) return result;
        foreach (var (f, _) in targets.Skip(MaxFolderVisits)) diag[f.Name] = $"늘었지만 이번엔 건너뜀(한 번에 {MaxFolderVisits}개까지)";
        var inboxKeys = inboxRows.Select(x => x.Key).ToList();
        var wait = TimeSpan.FromSeconds(Math.Clamp(_s.RenderWaitSec, 1, 30));
        bool visited = false;
        try
        {
            foreach (var (f, inc) in targets.Take(MaxFolderVisits))
            {
                if (test is null) _folderTried.Add(f.Name);
                var res = (await JsAsync(core, MailList.BuildOpenFolderJs(f.Name), 10)).Trim('"');
                if (res == "editing") { DisconnectLog.Add($"메일함 목록 읽기: 작성 중인 글이 있어 '{f.Name}'을 누르지 않음"); diag[f.Name] = "작성 중인 글이 있어 누르지 않음"; break; }
                if (res != "ok") { DisconnectLog.Add($"메일함 목록 읽기: '{f.Name}' 누르기 실패({res})"); diag[f.Name] = $"메일함 이름 누르기 실패({res})"; continue; }
                visited = true;
                await Task.Delay(wait);
                var p2 = MailAnalyzer.ParseScriptResult(await JsAsync(core, MailAnalyzer.ExtractJs));
                bool stillInbox = MailAnalyzer.InboxListShown(p2);
                var shown = stillInbox ? false : MailAnalyzer.FolderListShown(p2, f.Name);
                var rows = await ReadRowsAsync(core);
                bool sameAsInbox = rows.Count > 0 && rows.Select(x => x.Key).SequenceEqual(inboxKeys);
                // 눌러도 목록이 바뀌지 않았으면 쓰지 않는다. 머리글을 못 읽었으면 받은메일함과 다른 줄일 때만 그 메일함 목록으로 본다.
                bool ok = !stillInbox && !sameAsInbox && (shown == true || (shown is null && rows.Count > 0 && inboxKeys.Count > 0));
                if (!ok)
                {
                    DisconnectLog.Add($"메일함 목록 읽기: '{f.Name}' 목록이 뜨지 않음(머리글 {shown?.ToString() ?? "없음"}, 줄 {rows.Count})");
                    diag[f.Name] = $"목록이 뜨지 않음(머리글 {(shown is null ? "못 찾음" : shown == true ? "맞음" : "다름")}, 받은메일함 그대로 {(stillInbox ? "예" : "아니오")}, 줄 {rows.Count})";
                    continue;
                }
                var seen = new HashSet<string>(f.SeenKeys);
                result[f.Name] = MailList.FindNewInFolder(rows, seen, inc);
                diag[f.Name] = $"목록 {rows.Count}줄 읽음(안읽음 {rows.Count(x => x.Unread)}줄, 머리글 {(shown == true ? "맞음" : "못 찾음")})" +
                               (test is null ? $", 새 메일 {result[f.Name].Count}통" : ", 시험이라 본 기록에는 안 넣음");
                if (rows.Count > 0 && test is null) f.SeenKeys = MailList.Remember(f.SeenKeys, rows);
            }
        }
        catch (Exception ex)
        {
            DisconnectLog.Add("메일함 목록 읽기 오류: " + ex.Message);
            diag["↩ 오류"] = ex.Message;
        }
        finally
        {
            if (visited)
            {
                // 받은메일함으로 돌아온다(다음 확인이 받은메일함 목록을 읽도록)
                try
                {
                    var back = (await JsAsync(core, MailList.OpenInboxJs, 10)).Trim('"');
                    if (back != "ok") DisconnectLog.Add($"메일함 목록 읽기: 받은메일함으로 돌아가기 실패({back})");
                    else await Task.Delay(wait);
                    diag["↩ 받은메일함으로 돌아오기"] = back == "ok" ? "됨" : $"실패({back})";
                }
                catch (Exception ex) { DisconnectLog.Add("받은메일함으로 돌아가기 오류: " + ex.Message); }
            }
        }
        return result;
    }

    private static async Task<List<MailRow>> ReadRowsAsync(CoreWebView2 core)
    {
        try { return MailList.Parse(await JsAsync(core, MailList.ReadRowsJs)); }
        catch { return new(); }
    }

    /// <summary>
    /// 알림 기준이 아직 없거나 새로고침 프레임 정보가 없으면, 메일함 목록 프레임의 '받은메일함 N'을 찾아 자동으로 기준을 잡는다
    /// (공단 웹메일 구조 기준. 못 찾으면 [설정] → 고급 → [알림 기준 찾기]로 직접 지정).
    /// </summary>
    private void TryAutoSetup(PageSnapshot page)
    {
        // 기준이 없거나, 이전 버전(v0.1)에서 잡아 새로고침할 프레임 정보가 없으면 다시 잡는다
        if (!string.IsNullOrWhiteSpace(_s.CountRegex) && !string.IsNullOrEmpty(_s.RefreshFramePath)) return;
        var c = MailAnalyzer.FindCandidates(page).FirstOrDefault(x =>
            x.FramePath != "" && (x.Label.StartsWith("받은메일함") || x.Label.StartsWith("받은편지함")));
        if (c is null) return;
        _s.CountRegex = c.Pattern;
        _s.CountIndex = c.Index;
        _s.RefreshFramePath = c.FramePath;
        _s.RefreshFrameUrl = c.FrameUrl;
        _s.Save();
    }

    /// <summary>받은메일함·감시 메일함의 안읽은 수가 늘었으면 한 번에 알린다.</summary>
    private void NotifyNewMail(CheckResult r, PageSnapshot page, List<MailRow> rows, Dictionary<string, List<MailRow>> folderNew)
    {
        var parts = new List<string>();
        var folderHits = new List<string>();
        int total = 0, inboxIncrease = 0;
        if (_s.InboxAlerts && _s.LastCount >= 0 && r.Count > _s.LastCount)
        {
            inboxIncrease = r.Count - _s.LastCount;
            parts.Add($"받은메일함 +{inboxIncrease}");
            total += inboxIncrease;
        }
        _s.LastCount = r.Count;

        // 새로 들어온 메일 줄(처음 보는 줄)을 찾고, 본 목록을 갱신
        // 받은메일함 목록이 아닌 화면(다른 메일함)의 줄은 알림·기록·Gmail에 쓰지 않는다
        var inboxRows = _inboxShown ? rows : new List<MailRow>();
        _rowsMissing = _inboxShown && rows.Count == 0;
        var seenSet = new HashSet<string>(_s.SeenMailKeys);
        int inboxHeld = _phoneHold.Held(PhoneHold.InboxKey);
        var newMails = MailList.FindNew(inboxRows, seenSet, inboxIncrease);
        // 휴대폰 알림용: 미뤄 둔 받은메일함 메일까지 포함해 찾는다
        var phoneInboxMails = inboxHeld > 0 ? MailList.FindNew(inboxRows, seenSet, inboxIncrease + inboxHeld) : newMails;
        var unseen = MailList.FindUnseen(inboxRows, seenSet);
        WriteMailLog(unseen);
        QueueGmail(unseen, r.Count);
        if (inboxRows.Count > 0) _s.SeenMailKeys = MailList.Remember(_s.SeenMailKeys, inboxRows);

        var prevFolderCounts = _s.Folders.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First().LastCount);
        var folderInc = new Dictionary<string, int>();
        foreach (var f in _s.Folders)
        {
            var n = MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath);
            if (n is not { } c) continue; // 메일함이 화면에 안 보이면 이번엔 건너뜀
            if (f.LastCount >= 0 && c > f.LastCount)
            {
                parts.Add($"{f.Name} +{c - f.LastCount}");
                folderHits.Add(f.Name);
                folderInc[f.Name] = c - f.LastCount;
                total += c - f.LastCount;
            }
            f.LastCount = c;
        }

        SendPhoneNewMail(r.Count, inboxIncrease, inboxRows.Count > 0, phoneInboxMails, folderInc, folderNew);
        if (parts.Count == 0) return;
        // v0.6.8: PC 알림은 메일함을 따로 적고 중요 메일(국회·의원실·국토부·긴급 등)을 앞세워 강조한다. 텔레그램은 위 SendPhoneNewMail.
        var kws = MailAlert.ParseKeywords(_s.ImportantKeywords);
        var items = newMails.Select(m => MailAlert.Classify(m, "받은메일함", kws, _s.ImportantEnabled)).ToList();
        var impFolders = new List<(string Folder, string Hit, int Inc)>();
        foreach (var name in folderHits)
        {
            if (folderNew.TryGetValue(name, out var fr0))
                items.AddRange(fr0.Select(m => MailAlert.Classify(m, name, kws, _s.ImportantEnabled)));
            if (MailAlert.FolderHit(name, kws, _s.ImportantEnabled) is { } fh)
                impFolders.Add((name, fh, Math.Max(0, (MailAnalyzer.ExtractFolderCount(page, name, _s.RefreshFramePath) ?? 0) - (prevFolderCounts.TryGetValue(name, out var pc) ? pc : 0))));
        }
        var (title, pcText, important) = MailAlert.BuildPc(items, parts, folderHits, impFolders.Select(x => x.Hit).ToList(), r.Count, _s.PcDetail, total);
        Notify(title, pcText, important ? ToolTipIcon.Warning : ToolTipIcon.Info);
        if (important)
        {
            if (_s.ImportantSound) System.Media.SystemSounds.Exclamation.Play();
            if (_s.ImportantPopup) ShowImportantPopup(title, MailAlert.PopupLines(items, impFolders, _s.PcDetail));
        }
    }

    /// <summary>휴대폰(텔레그램) 새 메일 알림(v0.7.4): 목록을 못 읽은 메일함은 잠깐 미뤘다가 보낸 사람·제목과 함께 보낸다(PhoneHold).</summary>
    private void SendPhoneNewMail(int inboxUnread, int inboxIncrease, bool inboxRead, List<MailRow> inboxMails,
        Dictionary<string, int> folderInc, Dictionary<string, List<MailRow>> folderNew)
    {
        var folders = _s.Folders.GroupBy(f => f.Name).Select(g => g.Key).Select(n => new PhoneHold.Folder(
            n, folderInc.TryGetValue(n, out var inc) ? inc : 0, folderNew.ContainsKey(n), _folderTried.Contains(n),
            folderNew.TryGetValue(n, out var rows) ? rows : new List<MailRow>())).ToList();
        var res = _phoneHold.Build(DateTime.Now, _s.PhoneDetail, _s.TelegramEnabled, inboxUnread, inboxIncrease, inboxRead, inboxMails, folders,
            _s.ImportantEnabled ? MailAlert.ParseKeywords(_s.ImportantKeywords) : null);
        if (res.NewlyHeld.Count > 0)
            DisconnectLog.Add($"휴대폰 알림 잠깐 미룸(다음 확인에서 보낸 사람·제목을 읽어 보냄): {string.Join(", ", res.NewlyHeld)}" +
                              (_inboxShown ? " — 알리미 창 사용 중" : " — 받은메일함 목록이 아닌 화면"));
        if (res.Message is not null)
            Enqueue(new PhoneItem { At = DateTime.Now, Topic = PhoneOutbox.Mail, Text = res.Message, Html = res.Html, Detail = _s.PhoneDetail, CountText = res.CountText });
    }

    // ───────────────────────── v0.6.8: 점검 결과 창 ─────────────────────────

    private async Task ShowDiagAsync(CheckResult r, PageSnapshot? page, List<MailRow> rows, string reloadNote,
        Dictionary<string, string> folderDiag, Dictionary<string, int> prevCounts)
    {
        var core = _web.CoreWebView2;
        LoginAssist.LoginState? login = null;
        if (core is not null && (r.Status != CheckStatus.Ok || page?.PwVisible == true))
            try { login = LoginAssist.ParseState(await JsAsync(core, LoginAssist.LoginStateJs, 5)); } catch { /* 화면 멈춤 */ }
        var d = new DiagReport.Data
        {
            Version = AppSettings.CurrentVersion,
            At = DateTime.Now,
            Status = r.Message,
            Kind = r.Status,
            TopNavFailed = _topNavFailed,
            LooksWebmail = page is not null && MailAnalyzer.LooksLikeWebmail(page),
            PwVisible = page?.PwVisible == true,
            CriteriaSet = !string.IsNullOrWhiteSpace(_s.CountRegex),
            InboxHeader = page is not null && MailAnalyzer.InboxListShown(page),
            FramePath = _s.RefreshFramePath,
            FrameUrl = _s.RefreshFrameUrl,
            FrameReload = reloadNote,
            Screen = page is null ? "" : MailAnalyzer.ScreenSnippet(page),
            Rows = rows,
            Folders = FolderLines(page, folderDiag, prevCounts),
            Login = login,
            LastPick = _lastPick,
            LastFill = _lastFill,
            LastAssistAt = _lastAssistAt,
            LoginSaved = !string.IsNullOrEmpty(_s.LoginProtected),
            LoginHint = _s.LoginIdHint,
            PreferBio = _s.PreferBioLogin,
            BioAlerts = _s.BioLoginAlerts,
            BioState = BioStateText(),
            AutoStart = SafeAutoStart(),
            LoginAt = _s.LoginAt,
            Session = SessionStats.Analyze(_s.SessionHistory, DateTime.Now, _s.KeepAliveIdleLimitMin).Summary,
            LastDialog = _lastDialog,
            RecentLog = DisconnectLog.ReadRecent(6).Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0).ToList(),
            Phone = !_s.TelegramEnabled ? "꺼짐" : (_s.PhoneDetail switch { 0 => "켜짐(메일 수만)", 1 => "켜짐(보낸 사람까지)", _ => "켜짐(보낸 사람+제목)" }) +
                    (_s.PhonePending.Count > 0 ? $" · 다시 보낼 알림 {_s.PhonePending.Count}건" : "") +
                    (_s.LastPhoneError.Length > 0 ? " · 마지막 실패 " + _s.LastPhoneError : ""),
            Gmail = _s.GmailAlertEnabled ? (_s.LastGmailError.Length == 0 ? "켜짐" : "실패 " + _s.LastGmailError) : "꺼짐",
            MailLog = _s.MailLogEnabled ? (_s.LastMailLogError.Length == 0 ? "켜짐" : "실패 " + _s.LastMailLogError) : "꺼짐",
            Important = _s.ImportantEnabled
                ? $"켜짐 (낱말 {MailAlert.ParseKeywords(_s.ImportantKeywords).Count}개{(_s.ImportantPopup ? ", 빨간 알림창" : "")}{(_s.ImportantSound ? ", 경고음" : "")})"
                : "꺼짐",
        };
        using var f = new DiagForm(d, r.Status == CheckStatus.Ok,
            r.Status == CheckStatus.Ok && _s.Folders.Count > 0 ? (Func<Task<List<DiagReport.FolderLine>>>)(() => TestFolderListsAsync(prevCounts)) : null,
            ShowDisconnectLog);
        f.ShowDialog(this);
    }

    private static bool SafeAutoStart()
    {
        try { return SettingsForm.IsAutoStart(); } catch { return false; }
    }

    private string BioStateText() => _bio.Current switch
    {
        BioWatch.State.Idle => "",
        BioWatch.State.Ready => "로그인 화면에서 생체인증이 골라져 있음(로그인 버튼 기다림)",
        BioWatch.State.Waiting => $"휴대폰 인증 기다리는 중({(int)(DateTime.Now - _bio.Since).TotalSeconds}초째)",
        BioWatch.State.Failed => $"실패({_bio.Since:HH:mm:ss}) {_bio.LastFail}",
        BioWatch.State.TimedOut => $"시간 초과({_bio.Since:HH:mm:ss})",
        BioWatch.State.Done => $"로그인 완료({_bio.Since:HH:mm:ss})",
        _ => "",
    };

    private List<DiagReport.FolderLine> FolderLines(PageSnapshot? page, Dictionary<string, string> diag, Dictionary<string, int> prevCounts)
    {
        var list = new List<DiagReport.FolderLine>();
        foreach (var f in _s.Folders)
        {
            int? now = page is null ? null : MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath);
            var prev = prevCounts.TryGetValue(f.Name, out var p) ? p : f.LastCount;
            var res = diag.TryGetValue(f.Name, out var x) ? x
                : now is null ? "화면에서 이 메일함을 못 찾음"
                : prev >= 0 && now > prev ? "늘었지만 목록은 안 읽음(창을 쓰는 중이었거나 받은메일함 화면이 아님)"
                : "숫자 그대로 → 목록은 안 읽음(늘었을 때만 읽음)";
            list.Add(new DiagReport.FolderLine(f.Name, now, prev, res));
        }
        foreach (var kv in diag.Where(k => k.Key.StartsWith("↩")))
            list.Add(new DiagReport.FolderLine(kv.Key, null, -1, kv.Value));
        return list;
    }

    /// <summary>점검 창의 [감시 메일함 목록 읽기 시험]: 감시 메일함 최대 3곳의 이름을 눌러 목록을 읽어 보고 받은메일함으로 돌아온다(메일은 열지 않음).</summary>
    private async Task<List<DiagReport.FolderLine>> TestFolderListsAsync(Dictionary<string, int> prevCounts)
    {
        var core = _web.CoreWebView2 ?? throw new InvalidOperationException("웹메일 화면이 아직 없습니다.");
        if (_checking) throw new InvalidOperationException("지금 새 메일을 확인하는 중입니다. 잠시 뒤 다시 눌러 주세요.");
        _checking = true;
        try
        {
            var page = MailAnalyzer.ParseScriptResult(await JsAsync(core, MailAnalyzer.ExtractJs));
            if (!MailAnalyzer.InboxListShown(page))
                throw new InvalidOperationException("받은메일함 목록 화면에서 눌러 주세요(시험 뒤 받은메일함으로 돌아오기 위함).");
            var inbox = await ReadRowsAsync(core);
            var kws = MailAlert.ParseKeywords(_s.ImportantKeywords);
            var skip = new Regex(@"스팸|휴지통|보낸|임시|비우기|사용량|청구서|나에게|첨부한");
            var pick = _s.Folders
                .Where(f => !skip.IsMatch(f.Name) && MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath) is not null)
                .OrderBy(f => MailAlert.Match(kws, f.Name) is null ? 1 : 0)
                .ThenByDescending(f => MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath) ?? 0)
                .Take(MaxFolderVisits).ToList();
            var diag = new Dictionary<string, string>();
            if (pick.Count == 0) diag["↩ 시험"] = "화면에서 찾은 감시 메일함이 없습니다(스팸·휴지통·보낸메일함 등은 시험에서 뺌).";
            else await ReadFolderRowsAsync(core, page, inbox, diag, pick);
            var lines = FolderLines(page, diag, prevCounts);
            // 시험한 메일함을 위로
            return lines.OrderBy(l => diag.ContainsKey(l.Name) ? 0 : 1).ToList();
        }
        finally { _checking = false; }
    }

    private void OpenExtraSettings()
    {
        using var f = new ExtraSettingsForm(_s, SessionStats.Analyze(_s.SessionHistory, DateTime.Now, _s.KeepAliveIdleLimitMin).Summary);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            _s.Save();
            if (!_s.BioLoginAlerts) { _bioTimer.Stop(); _bio.Reset(); }
        }
    }

    // ───────────────────────── v0.6.8: 웹메일 안내창 ─────────────────────────

    private static readonly Regex SessionDialogRe = new(@"세션|로그아웃|로그인|만료|중복|접속|인증|시간\s*초과|연장|비밀번호|OTP|생체", RegexOptions.IgnoreCase);
    private static readonly Regex ExtendRe = new(@"연장|계속\s*(사용|이용)|로그인\s*(상태\s*)?유지", RegexOptions.None);

    private static string KindName(CoreWebView2ScriptDialogKind k) => k switch
    {
        CoreWebView2ScriptDialogKind.Alert => "안내",
        CoreWebView2ScriptDialogKind.Confirm => "확인",
        CoreWebView2ScriptDialogKind.Prompt => "입력",
        CoreWebView2ScriptDialogKind.Beforeunload => "페이지 나가기",
        _ => k.ToString(),
    };

    /// <summary>
    /// 웹메일 안내창(v0.6.8). 창을 쓰는 중이면 지금처럼 사용자에게 그대로 보여 준다.
    /// 창을 안 쓰는 중(트레이·최소화·자리 비움)이면 아무도 누를 수 없어 화면이 멈추므로:
    /// 안내(alert)는 [확인]을 누른 것으로 닫고, '세션 연장' 확인창만 수락하고, 그 밖의 확인·입력창은 취소한다. 로그인 버튼은 누르지 않는다.
    /// 세션·로그인 관련 안내 글자만 끊김 기록에 남긴다(다른 안내는 글자 수만).
    /// </summary>
    private void OnScriptDialog(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        if (_loggingOut) { e.Accept(); return; }
        var kind = e.Kind;
        var msg = (e.Message ?? "").Trim();
        if (kind == CoreWebView2ScriptDialogKind.Alert) NoteDialogReason(msg);
        bool related = SessionDialogRe.IsMatch(msg);
        var shown = msg.Length == 0 ? "(글자 없음)" : related ? MailList.Short(Regex.Replace(msg, @"\s+", " "), 120) : $"(업무 내용일 수 있어 생략, {msg.Length}자)";
        _lastDialog = $"{DateTime.Now:MM-dd HH:mm} {KindName(kind)}창: {shown}";
        if (NotInActiveUse)
        {
            switch (kind)
            {
                case CoreWebView2ScriptDialogKind.Alert:
                    e.Accept();
                    DisconnectLog.Add($"웹메일 안내창 자동 닫음(창을 안 쓰는 중): {shown}");
                    return;
                case CoreWebView2ScriptDialogKind.Confirm when ExtendRe.IsMatch(msg) && !msg.Contains("로그아웃"):
                    e.Accept();
                    DisconnectLog.Add($"세션 연장 확인창 자동 수락(창을 안 쓰는 중): {shown}");
                    return;
                case CoreWebView2ScriptDialogKind.Beforeunload:
                    e.Accept();   // 최상위 이동은 알리미가 할 때만 일어남(다시 접속 등)
                    return;
                default:
                    DisconnectLog.Add($"웹메일 {KindName(kind)}창 자동 취소(창을 안 쓰는 중): {shown}");
                    return;       // Accept 하지 않으면 취소
            }
        }
        if (related) DisconnectLog.Add($"웹메일 {KindName(kind)}창: {shown}");
        var deferral = e.GetDeferral();
        BeginInvoke(() =>
        {
            try
            {
                switch (kind)
                {
                    case CoreWebView2ScriptDialogKind.Alert:
                        MessageBox.Show(this, msg, "웹메일", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        e.Accept();
                        break;
                    case CoreWebView2ScriptDialogKind.Confirm:
                        if (MessageBox.Show(this, msg, "웹메일", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) e.Accept();
                        break;
                    case CoreWebView2ScriptDialogKind.Beforeunload:
                        if (MessageBox.Show(this, "이 페이지를 나가시겠습니까? 작성 중인 내용은 저장되지 않을 수 있습니다.", "웹메일",
                                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) e.Accept();
                        break;
                    case CoreWebView2ScriptDialogKind.Prompt:
                        var v = Dialogs.Prompt(this, "웹메일", msg, e.DefaultText ?? "");
                        if (v is not null) { e.ResultText = v; e.Accept(); }
                        break;
                }
            }
            catch { /* 창이 닫히는 중 */ }
            finally { deferral.Complete(); }
        });
    }

    // ───────────────────────── v0.6.8: 생체인증 진행 알림 ─────────────────────────

    private void StartBioWatch()
    {
        if (!_s.BioLoginAlerts || _bioTimer.Enabled) return;
        _bio.TimeoutSec = Math.Clamp(_s.BioTimeoutSec, 60, 600);
        _bioIdleTicks = 0;
        _bioTimer.Interval = 2500;
        _bioTimer.Start();
    }

    /// <summary>로그인 화면을 몇 초마다 읽기만 해서(누르지 않음) 생체인증 대기·실패·시간 초과를 알린다.</summary>
    private async Task BioTickAsync()
    {
        var core = _web.CoreWebView2;
        if (_bioBusy || core is null || _loggingOut) return;
        if (!_s.BioLoginAlerts) { _bioTimer.Stop(); _bio.Reset(); return; }
        _bioBusy = true;
        try
        {
            LoginAssist.LoginState? st;
            try { st = LoginAssist.ParseState(await JsAsync(core, LoginAssist.LoginStateJs, 5)); }
            catch { return; }    // 화면 전환 중·안내창이 떠 있음 → 다음에
            if (st is null) return;
            var before = _bio.Current;
            var ev = _bio.Step(new BioWatch.Snap(st.Form, st.Bio == "checked", st.Wait, st.Fail, st.Webmail), DateTime.Now);
            var min = _bio.TimeoutSec >= 120 ? $"{_bio.TimeoutSec / 60.0:0.#}분" : $"{_bio.TimeoutSec}초";
            switch (ev)
            {
                case BioWatch.Event.WaitStarted:
                    _status.Text = "휴대폰 인증을 기다리는 중입니다. 휴대폰 인증 앱 알림을 눌러 승인해 주세요.";
                    if (NotInActiveUse || !ContainsFocus)
                        Notify("휴대폰에서 인증을 승인해 주세요", $"웹메일 로그인 요청을 보냈습니다. 휴대폰 인증 앱 알림을 눌러 승인해 주세요. {min} 안에 끝나지 않으면 다시 알려 드립니다.", ToolTipIcon.Info);
                    DisconnectLog.Add("생체인증 로그인: 휴대폰 인증 대기 시작" + (st.Wait.Length > 0 ? $" [안내: {MailList.Short(st.Wait, 60)}]" : ""));
                    break;
                case BioWatch.Event.Failed:
                    var why = st.Fail.Length > 0 ? MailList.Short(st.Fail, 80) : "인증 없이 로그인 화면으로 돌아왔습니다";
                    Notify("생체인증 로그인이 안 됐습니다", $"{why}\n알리미를 열어 [로그인]을 다시 누르거나 OTP로 로그인해 주세요.", ToolTipIcon.Warning);
                    _status.Text = "생체인증 로그인 실패: " + why;
                    DisconnectLog.Add("생체인증 로그인 실패: " + why);
                    break;
                case BioWatch.Event.TimedOut:
                    Notify("휴대폰 인증 시간 초과", $"휴대폰 인증이 {min} 넘게 끝나지 않았습니다. 휴대폰 알림이 안 왔다면 알리미를 열어 [로그인]을 다시 누르거나 OTP로 로그인해 주세요.", ToolTipIcon.Warning);
                    _status.Text = $"휴대폰 인증이 {min} 넘게 끝나지 않았습니다.";
                    DisconnectLog.Add($"생체인증 로그인: {min} 넘게 대기(시간 초과로 알림)");
                    break;
                case BioWatch.Event.Succeeded:
                    if (before is BioWatch.State.TimedOut or BioWatch.State.Failed)
                        Notify("로그인됐습니다", "웹메일에 로그인됐습니다. 새 메일 확인을 이어 갑니다.", ToolTipIcon.Info);
                    DisconnectLog.Add("생체인증 로그인: 완료");
                    break;
            }
            _bioTimer.Interval = _bio.Active ? 2500 : 5000;
            if (!_bio.Active && !st.Form)
            {
                if (++_bioIdleTicks >= 4) { _bioTimer.Stop(); if (_bio.Current == BioWatch.State.Done) _bio.Reset(); }
            }
            else _bioIdleTicks = 0;
        }
        finally { _bioBusy = false; }
    }

    // ───────────────────────── v0.6.8: 세션 끊김 주기 ─────────────────────────

    /// <summary>로그인 한 번이 끝난 것을 기록(한 로그인에 한 번). 끊김 기록에도 한 줄 남긴다.</summary>
    private void RecordSessionEnd(string kind)
    {
        if (_s.LoginAt is not { } la || _dropRecordedFor == la) return;
        _dropRecordedFor = la;
        var now = DateTime.Now;
        double alive = _lastOkAt is { } ok && ok >= la ? (ok - la).TotalMinutes : 0;
        double idle = UserIdle.Get().TotalMinutes;
        _s.SessionHistory = SessionStats.Add(_s.SessionHistory, new SessionEnd
        {
            At = now, Kind = kind, LoginAt = la, AliveMin = Math.Round(alive, 1), DetectMin = Math.Round((now - la).TotalMinutes, 1),
            IdleMin = Math.Round(idle, 1), KeepAlivePaused = _keepAlivePaused,
        });
        DisconnectLog.Add($"세션 끝({kind}): {la:MM-dd HH:mm} 로그인 → " +
                          (alive > 0 ? $"{SessionStats.Hm(alive)}~{SessionStats.Hm((now - la).TotalMinutes)} 유지" : $"{SessionStats.Hm((now - la).TotalMinutes)} 뒤 알아챔") +
                          $" (PC 입력 없던 시간 {idle:0}분{(_keepAlivePaused ? ", 로그인 유지 멈춤" : "")})");
    }

    /// <summary>
    /// 화면이 '세션이 끝났다'는 안내일 때(v0.6.8): 목록 프레임을 3번 다시 불러와도 소용없으므로 바로 첫 화면(로그인 화면)으로 돌아가 알린다.
    /// 로그인 버튼은 누르지 않는다(저장된 값 채우기·생체인증 고르기까지만).
    /// </summary>
    private void SessionEndedScreen(CoreWebView2 core, bool manual, string snip)
    {
        DisconnectLog.Add($"세션 끝 안내 화면: {snip} → 첫 화면으로 다시 접속(다시 로그인 필요)");
        RecordSessionEnd(SessionStats.Server);
        try { core.Navigate(_s.HomeUrl); } catch (Exception ex) { DisconnectLog.Add("다시 접속 실패: " + ex.Message); }
        _errorStreak = 0;
        if (!manual && !_s.SessionNotified) AlertLoginNeeded(DropReason(snip));
        if (!manual) _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// 세션 관리(v0.6.8, 30초마다): ① 끊길 때가 일정하면 10분 전에 미리 알림 ② 끊김 예상 3분 전,
    /// 또는 10분 넘게 목록 프레임 새로고침(서버 요청)이 없었으면 목록 프레임만 새로 고침. 창을 쓰는 중에는 새로 고치지 않는다.
    /// </summary>
    private async void SessionCare(DateTime now)
    {
        var core = _web.CoreWebView2;
        if (core is null || _loggingOut || _checking || !_sessionOk || _s.LoginAt is null) return;
        var st = SessionStats.Analyze(_s.SessionHistory, now, _s.KeepAliveIdleLimitMin);
        if (_s.SessionWarnEnabled && SessionStats.ShouldWarn(st, _s.LoginAt, _s.SessionWarnedFor, now))
        {
            _s.SessionWarnedFor = _s.LoginAt;
            _s.Save();
            Notify("웹메일 로그인이 곧 끊길 수 있습니다",
                $"지금까지 로그인 뒤 보통 {SessionStats.Hm(st.MedianMin ?? 0)}쯤 끊겼습니다(지금 {SessionStats.Hm((now - _s.LoginAt.Value).TotalMinutes)}째). 끊기면 바로 알려 드리고 로그인 화면에 칸을 채워 둡니다.",
                ToolTipIcon.Info);
        }
        if (!_s.SessionRefresh || string.IsNullOrEmpty(_s.RefreshFramePath) || !NotInActiveUse) return;
        bool beforeDrop = SessionStats.InRefreshWindow(st, _s.LoginAt, now) && _refreshedFor != _s.LoginAt;
        bool quiet = now - _lastFrameReload >= TimeSpan.FromMinutes(10) && _s.KeepAliveEnabled && !_keepAlivePaused;
        if (!beforeDrop && !quiet) return;
        if (beforeDrop) _refreshedFor = _s.LoginAt;
        _lastFrameReload = now;
        try
        {
            var res = (await JsAsync(core, MailAnalyzer.BuildReloadFrameJs(_s.RefreshFramePath, _s.RefreshFrameUrl), 10)).Trim('"');
            if (beforeDrop) DisconnectLog.Add($"끊김 예상 3분 전: 목록 화면만 새로 고침({res})");
        }
        catch { /* 다음 확인에 맡김 */ }
    }

    private void ShowImportantPopup(string title, List<string> lines)
    {
        if (lines.Count == 0) return;
        try
        {
            if (_impPopup is null || _impPopup.IsDisposed) _impPopup = new ImportantPopup(ShowMain);
            _impPopup.AddLines(title, lines);
            if (!_impPopup.Visible) _impPopup.Show();
        }
        catch { /* 알림창 실패는 무시 */ }
    }

    // ───────────────────────── 로그아웃 ─────────────────────────

    /// <summary>
    /// 웹메일을 정상 로그아웃한다. ① 웹메일의 [로그아웃] 버튼을 눌러 서버 세션을 끊고
    /// ② 최상위 페이지를 비운 뒤(forceLogout 이 동작하는 환경이면 그것도 실행됨) ③ 쿠키를 지운다.
    /// 그 사이 뜨는 '로그아웃 하시겠습니까?'·'페이지를 나가시겠습니까?' 확인창은 자동 수락한다.
    /// </summary>
    private async Task LogoutAsync(bool goHome)
    {
        var core = _web.CoreWebView2;
        if (core is null || _loggingOut) return;
        _loggingOut = true;

        // start 가 true 를 돌려주면(이동이 일어날 동작을 했으면) 최상위 이동 완료를 최대 timeoutMs 기다린다
        async Task RunAndWaitNavigationAsync(Func<Task<bool>> start, int timeoutMs)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNav(object? s, CoreWebView2NavigationCompletedEventArgs e) => tcs.TrySetResult();
            core.NavigationCompleted += OnNav;
            try
            {
                if (await start()) await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            }
            finally
            {
                core.NavigationCompleted -= OnNav;
            }
        }

        // 그 사이 뜨는 확인창은 OnScriptDialog 가 자동 수락한다(_loggingOut)
        try
        {
            if (!core.Source.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                await RunAndWaitNavigationAsync(async () =>
                    await core.ExecuteScriptAsync(MailAnalyzer.ClickLogoutJs) == "true", 5000);
                await Task.Delay(1500); // 로그아웃 요청 처리 시간
            }
            await RunAndWaitNavigationAsync(() =>
            {
                core.Navigate("about:blank");
                return Task.FromResult(true);
            }, 5000);
            await Task.Delay(500);
        }
        catch { /* 로그아웃 중 오류는 무시하고 쿠키를 지운다 */ }

        core.CookieManager.DeleteAllCookies();
        _prevPwVisible = false;
        _loginFilled = false;
        _bioPicked = false;
        _bio.Reset();
        _dropHint = null;
        _s.LoginAt = null;
        _s.Save();
        _loggingOut = false;
        if (goHome) core.Navigate(_s.HomeUrl);
    }

    /// <summary>최대 로그인 유지시간이 지나면 로그아웃시켜 재로그인(재인증)을 강제한다.</summary>
    private async Task ExpireSessionAsync()
    {
        if (_loggingOut) return;
        RecordSessionEnd(SessionStats.MaxTime);
        await LogoutAsync(goHome: true);
        if (!_s.SessionNotified)
        {
            Notify("다시 로그인해 주세요",
                $"보안을 위해 로그인 후 {_s.MaxSessionHours}시간이 지나 자동 로그아웃했습니다.", ToolTipIcon.Warning);
            SendPhone($"🔒 보안을 위해 로그인 후 {_s.MaxSessionHours}시간이 지나 업무메일에서 자동 로그아웃했습니다.\n다시 로그인할 때까지 새 메일 알림이 오지 않습니다. PC에서 로그인해 주세요.", PhoneOutbox.Login);
            MarkLoginLost($"로그인 후 {_s.MaxSessionHours}시간이 지나 자동 로그아웃함");
        }
        _s.LastStatus = "최대 로그인 유지시간이 지나 로그아웃됨";
        _s.Save();
        SetTrayIcon(-1, warn: true);
        UpdateStatus();
    }

    private async Task ManualLogoutAsync()
    {
        RecordSessionEnd(SessionStats.Manual);
        await LogoutAsync(goHome: true);
        _s.LastCount = -1;
        ClearLoginLost();
        _loggedOutByUser = true;
        _s.LastStatus = "로그아웃함";
        _s.Save();
        SetTrayIcon(-1);
        UpdateStatus();
    }

    // ───────────────────────── 알림 기준 찾기 ─────────────────────────

    private async Task FindCriteriaAsync()
    {
        if (_web.CoreWebView2 is null) return;
        PageSnapshot page;
        try
        {
            page = MailAnalyzer.ParseScriptResult(await _web.CoreWebView2.ExecuteScriptAsync(MailAnalyzer.ExtractJs));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "화면을 읽지 못했습니다: " + ex.Message, Text);
            return;
        }

        var candidates = MailAnalyzer.FindCandidates(page);
        if (candidates.Count == 0)
        {
            MessageBox.Show(this,
                "이 화면에서 안읽은 메일 수로 보이는 숫자를 찾지 못했습니다.\n\n" +
                "받은편지함 화면(메뉴에 '받은편지함 3'처럼 숫자가 보이는 화면)에서 다시 실행하거나,\n" +
                "[설정]에서 패턴을 직접 입력하세요.",
                "알림 기준 찾기", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var pick = Dialogs.PickCandidate(this, candidates);
        if (pick is null) return;
        _s.CountRegex = pick.Pattern;
        _s.CountIndex = pick.Index;
        _s.RefreshFramePath = pick.FramePath;
        _s.RefreshFrameUrl = pick.FrameUrl;
        _s.LastCount = pick.Count;
        _s.Save();
        SetTrayIcon(_s.LastCount);
        await RunCheckAsync(manual: true);
    }

    // ───────────────────────── 알림 받을 메일함 ─────────────────────────

    private async Task PickFoldersAsync()
    {
        if (_web.CoreWebView2 is null) return;
        List<(string Name, int Count)> folders;
        try
        {
            var page = MailAnalyzer.ParseScriptResult(await _web.CoreWebView2.ExecuteScriptAsync(MailAnalyzer.ExtractJs));
            folders = MailAnalyzer.ListFolders(page);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "메일함 목록을 읽지 못했습니다: " + ex.Message, Text);
            return;
        }
        if (folders.Count == 0)
        {
            MessageBox.Show(this, "메일함 목록을 찾지 못했습니다. 웹메일에 로그인해 왼쪽에 메일함 목록이 보이는 상태에서 다시 눌러 주세요.",
                "알림 받을 메일함", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var inboxName = folders.Select(f => f.Name).FirstOrDefault(n => n.StartsWith("받은메일함") || n.StartsWith("받은편지함"));
        var firstTime = _s.FoldersNeverPicked;
        // v0.7.3: 처음 고를 때는 스팸·휴지통·보낸메일함 등을 뺀 전부를 기본 체크. 한 번 저장한 뒤로는 저장한 선택 그대로.
        var selected = firstTime
            ? new HashSet<string>(AppSettings.DefaultFolderPick(folders.Select(f => f.Name)))
            : new HashSet<string>(_s.Folders.Select(f => f.Name));
        // 예전 버전에서 '국토부'처럼 번호 없이 적은 이름도 목록의 '1 국토부'에 체크되도록
        foreach (var f in folders)
            if (_s.Folders.Any(w => w.Name.Replace(" ", "") == f.Name.Replace(" ", "") ||
                                    f.Name.Replace(" ", "").EndsWith(w.Name.Replace(" ", ""))))
                selected.Add(f.Name);
        if (inboxName is not null && (_s.InboxAlerts || firstTime)) selected.Add(inboxName);

        var picked = Dialogs.PickFolders(this, folders, selected);
        if (picked is null) return;

        _s.FoldersPicked = true;
        _s.InboxAlerts = inboxName is not null && picked.Contains(inboxName);
        var counts = folders.ToDictionary(f => f.Name, f => f.Count);
        _s.Folders = picked.Where(n => n != inboxName)
            .Select(n => new FolderWatch
            {
                Name = n,
                LastCount = counts.TryGetValue(n, out var c) ? c : -1,
                // v0.7.4: 다시 골라도 그 메일함에서 이미 본 메일 기록은 이어 간다(새 메일 판별용)
                SeenKeys = _s.Folders.FirstOrDefault(w => w.Name == n)?.SeenKeys ?? new List<string>(),
            })
            .ToList();
        _s.Save();
        UpdateStatus();
        var summary = (_s.InboxAlerts ? "받은메일함" : "") +
                      (_s.Folders.Count > 0 ? (_s.InboxAlerts ? ", " : "") + string.Join(", ", _s.Folders.Select(f => f.Name)) : "");
        MessageBox.Show(this, summary.Length > 0 ? $"다음 메일함에 새 메일이 오면 알립니다:\n{summary}" : "알림 받을 메일함이 없습니다.",
            "알림 받을 메일함", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ───────────────────────── 설정 ─────────────────────────

    private void OpenSettings()
    {
        var oldHome = _s.HomeUrl;
        using var f = new SettingsForm(_s, () => _ = ManualLogoutAsync(), () => BeginInvoke(() => _ = FindCriteriaAsync()));
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            _s.Save();
            if (_s.HomeUrl != oldHome && !string.IsNullOrWhiteSpace(_s.HomeUrl)) _web.CoreWebView2?.Navigate(_s.HomeUrl);
            UserIdle.PreventSleep(_s.PreventSleep);
            UpdateStatus();
            _ = FlushPhoneAsync(force: true);   // 텔레그램 설정을 고쳤으면 보관한 알림을 바로 보낸다
        }
    }

    // ───────────────────────── 창 · 트레이 ─────────────────────────

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        RememberBounds();
        if (!_exiting && _s.CloseToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray(silent: false);
            return;
        }

        // 윈도우 종료: 아직 확정이 아니다(다른 프로그램이 막으면 취소됨). 확정되면 OnSessionEnding 에서 알리고 정리한다.
        // v0.7.6까지는 여기서 확인을 멈춰, 종료가 취소되면 알리미가 켜진 채로 알림만 멈췄다.
        if (e.CloseReason == CloseReason.WindowsShutDown) return;

        // 종료할 때는 웹메일을 정상 로그아웃시키고 닫는다. 업데이트·자동 다시 시작은 '꺼짐'으로 알리지 않는다.
        if (!_readyToClose && !_restarting) StartOffNotice(PhoneStatus.Off.UserExit, 8000);
        if (!_readyToClose && _web.CoreWebView2 is not null)
        {
            e.Cancel = true;
            _ = CloseAfterLogoutAsync();
            return;
        }

        MarkOff(!_restarting && _offTask is not null && WaitResult(_offTask, 3000));
        StopAndHideTray();
    }

    private void StopAndHideTray()
    {
        _timer.Stop();
        _bioTimer.Stop();
        UserIdle.PreventSleep(false);
        _tray.Visible = false;
        _tray.Dispose();
    }

    private async Task CloseAfterLogoutAsync()
    {
        Hide();
        try { await LogoutAsync(goHome: false); } catch { /* 무시 */ }
        if (_offTask is not null) try { await _offTask; } catch { /* 못 보냈으면 다시 켤 때 알린다 */ }
        _readyToClose = true;
        Close();
    }

    /// <summary>트레이로 숨긴다. 웹메일 화면(로그인 상태)은 그대로 유지된다.</summary>
    private void HideToTray(bool silent)
    {
        Hide();
        if (!silent && !_trayTipShown)
        {
            _trayTipShown = true;
            Notify("업무메일 알리미", "창을 닫아도 트레이에서 새 메일을 계속 확인합니다. 끝내려면 트레이 아이콘 우클릭 → 종료.",
                ToolTipIcon.None);
        }
    }

    /// <summary>창 크기·위치를 기억한다(최소화 중이거나 숨김 중이면 안 함).</summary>
    private void RememberBounds()
    {
        if (!Visible || WindowState == FormWindowState.Minimized || Opacity < 1) return;
        _s.WindowMaximized = WindowState == FormWindowState.Maximized;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _s.WindowBounds = new[] { b.X, b.Y, b.Width, b.Height };
        try { _s.Save(); } catch { /* 무시 */ }
    }

    public void ShowMain()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = _s.WindowMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    /// <summary>새 버전 실행 시 요청을 받아 종료(일반 종료와 같이 로그아웃 후 닫음).</summary>
    // ───────────────────────── 업데이트 (v0.7.0) ─────────────────────────

    private bool _updating;

    /// <summary>
    /// 팀 배포본의 새 버전을 확인한다. 자동(하루 한 번)일 때는 새 버전이 있으면 알림만, 수동([업데이트 확인])일 때는 받아서 바꿀지 묻는다.
    /// 서명·해시가 맞을 때만 설치한다. 설정·로그인 정보는 그대로 남는다.
    /// </summary>
    private async Task CheckUpdateAsync(bool manual)
    {
        if (_updating) return;
        var token = Updater.Token;
        if (token is null)
        {
            if (manual) MessageBox.Show(this, "이 실행파일은 팀 배포본이 아니어서 업데이트 확인을 쓸 수 없습니다.\n배포 담당자에게 배포본 exe를 받아 주세요.",
                "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _updating = true;
        try
        {
            _s.LastUpdateCheck = DateTime.Now;
            _s.Save();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var r = await Updater.FetchLatestAsync(token, cts.Token);
            var m = r.Manifest;
            if (!Updater.IsNewer(m.Version, AppSettings.CurrentVersion))
            {
                if (manual) MessageBox.Show(this, $"최신 버전(v{AppSettings.CurrentVersion})을 쓰고 있습니다.", "업데이트 확인",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!manual)
            {
                if (_s.UpdateNotifiedVersion == m.Version) return;
                _s.UpdateNotifiedVersion = m.Version;
                _s.Save();
                Notify("새 버전이 있습니다", $"업무메일 알리미 v{m.Version}. 트레이 아이콘 우클릭 → [업데이트 확인]으로 받으세요.", ToolTipIcon.Info);
                return;
            }
            var notes = m.Notes.Length > 800 ? m.Notes[..800] + "…" : m.Notes;
            var ask = MessageBox.Show(this,
                $"새 버전 v{m.Version}이 있습니다 (지금 v{AppSettings.CurrentVersion}).\n\n{notes}\n\n" +
                "[예]를 누르면 받아서 서명·해시를 확인한 뒤 새 버전으로 다시 시작합니다. 설정·로그인 정보는 그대로입니다.",
                "업데이트", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ask != DialogResult.Yes) return;
            _status.Text = $"v{m.Version} 받는 중…";
            using var cts2 = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var path = await Updater.DownloadExeAsync(r, token, Path.Combine(AppSettings.Dir, "app"), cts2.Token);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, Visible ? "--restart" : "--tray --restart")
                { UseShellExecute = false });
            ExitForUpgrade();
        }
        catch (Exception ex)
        {
            var msg = ex is InvalidOperationException ? ex.Message : "업데이트 확인 실패: " + ex.Message;
            DisconnectLog.Add("업데이트: " + msg);
            if (manual) MessageBox.Show(this, msg, "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _updating = false;
            UpdateStatus();
        }
    }

    private bool _restarting;   // 업데이트·자동 다시 시작으로 닫는 중(꺼짐 알림 안 함)

    public void ExitForUpgrade()
    {
        _restarting = true;
        _exiting = true;
        Close();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    /// <summary>로그인이 필요하다고 까닭과 함께 PC·휴대폰으로 알린다(v0.7.7).</summary>
    private void AlertLoginNeeded(string reason)
    {
        DisconnectLog.Add("로그인 필요 알림: " + reason);
        Notify("로그인이 필요합니다", $"까닭: {reason}\n업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
        SendPhone(PhoneStatus.LoginText(reason), PhoneOutbox.Login);
        MarkLoginLost(reason);
    }

    private void Notify(string title, string text, ToolTipIcon icon)
    {
        _tray.BalloonTipTitle = title;
        _tray.BalloonTipText = text;
        _tray.BalloonTipIcon = icon;
        _tray.ShowBalloonTip(10_000);
    }

    private void SetTrayIcon(int count, bool warn = false)
    {
        var old = _trayIcon;
        _trayIcon = Icons.Create(count, warn, 32);
        _tray.Icon = _trayIcon;
        old?.Dispose();
        var tip = warn ? "업무메일 알리미 - 로그인 필요"
            : count > 0 ? $"업무메일 알리미 - 안읽은 메일 {count}통"
            : "업무메일 알리미";
        _tray.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    private void UpdateStatus()
    {
        var parts = new List<string>();
        parts.Add(_s.Enabled ? $"{_s.IntervalMin}분마다 확인" : "자동 확인 꺼짐");
        if (_s.LastCheckAt is { } t) parts.Add($"마지막 확인 {t:HH:mm} · {_s.LastStatus}");
        if (_s.LoginAt is { } l && _s.MaxSessionHours > 0)
            parts.Add($"자동 로그아웃 {l.AddHours(_s.MaxSessionHours):MM-dd HH:mm}");
        if (string.IsNullOrWhiteSpace(_s.CountRegex)) parts.Add("알림 기준 미설정 → 받은메일함 화면에서 [설정] → 고급 → [알림 기준 찾기]");
        if (_s.KeepAliveEnabled && _s.LoginAt is not null)
            parts.Add(_s.KeepAliveAlways ? "로그인 항상 유지" : _keepAlivePaused ? "로그인 유지 멈춤(PC 미사용)" : "로그인 유지 중");
        if (_s.PreventSleep) parts.Add("절전 막는 중");
        if (_s.Folders.Count > 0) parts.Add("알림 메일함: " + (_s.InboxAlerts ? "받은메일함, " : "") + string.Join(", ", _s.Folders.Select(f => f.Name)));
        if (_rowsMissing) parts.Add("메일 줄 못 읽음 → [지금 확인] 결과 창을 캡처해 주세요");
        if (_s.GmailAlertEnabled) parts.Add(_s.LastGmailError.Length == 0
            ? "Gmail 알림 켜짐" + (_s.GmailPending.Count > 0 ? $"(대기 {_s.GmailPending.Count}통)" : "")
            : "Gmail 알림 실패: " + _s.LastGmailError);
        if (_s.MailLogEnabled) parts.Add(_s.LastMailLogError.Length == 0 ? "메일 기록 켜짐" : "메일 기록 실패: " + _s.LastMailLogError);
        if (_s.TelegramEnabled) parts.Add(_s.PhonePending.Count > 0 && _phoneFailStreak > 0
            ? $"휴대폰 알림 {_s.PhonePending.Count}건 보관 중(연결되면 보냄): " + _s.LastPhoneError.Split('\n')[0]
            : _s.LastPhoneError.Length == 0 ? "휴대폰 알림 켜짐" : "휴대폰 알림 실패: " + _s.LastPhoneError);
        _status.Text = string.Join("   |   ", parts);
    }
}
