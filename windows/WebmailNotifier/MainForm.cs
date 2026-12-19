using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebmailNotifier;

/// <summary>
/// 공단 웹메일은 최상위 페이지(frameset)를 벗어나거나 새로고침하면 forceLogout 으로 강제 로그아웃된다.
/// 그래서 이 창은 로그인한 웹메일 화면을 계속 띄워 둔 채(트레이로 숨겨도 유지),
/// 안읽은 메일 수가 표시되는 '하위 프레임'만 새로고침해서 숫자를 읽는다. 최상위는 절대 이동시키지 않는다.
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppSettings _s = AppSettings.Load();
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly bool _startHidden;

    private CoreWebView2Environment? _env;
    private bool _initStarted, _checking, _exiting, _readyToClose, _loggingOut, _prevPwVisible, _trayTipShown;
    private DateTime _lastAttempt = DateTime.MinValue;
    private DateTime _lastKeepAlive = DateTime.MinValue;
    private bool _keepAlivePaused;
    private bool _inboxShown;            // 이번 확인에서 받은메일함 목록이 화면에 떠 있었는지
    private bool _rowsMissing;           // 목록은 떠 있는데 메일 줄을 하나도 못 읽음
    private bool _gmailSending;
    private bool _topNavFailed;          // 최상위 페이지가 연결 오류로 안 열린 상태
    private DateTime _lastRecover = DateTime.MinValue;
    private int _errorStreak;
    private readonly SemaphoreSlim _loginLock = new(1, 1);
    private bool _loginFilled;           // 이번에 뜬 로그인 화면에 저장된 값을 채웠는지(또는 채울 게 없는지)

    private DateTime _errorSince;
    private DateTime? _lastOkAt;
    private Icon? _trayIcon;

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        Text = $"업무메일 알리미 v{AppSettings.CurrentVersion}";
        Size = new Size(1280, 900);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icons.Create(size: 32);

        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        bar.Items.Add(Btn("지금 확인", () => _ = RunCheckAsync(manual: true)));
        bar.Items.Add(Btn("알림 받을 메일함", () => _ = PickFoldersAsync()));
        bar.Items.Add(Btn("알림 기준 찾기", () => _ = FindCriteriaAsync()));
        bar.Items.Add(Btn("설정", OpenSettings));

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);

        Controls.Add(_web);
        Controls.Add(bar);
        Controls.Add(statusStrip);

        var menu = new ContextMenuStrip();
        menu.Items.Add("열기", null, (_, _) => ShowMain());
        menu.Items.Add("지금 확인", null, (_, _) => _ = RunCheckAsync(manual: true));
        menu.Items.Add("설정", null, (_, _) => { ShowMain(); OpenSettings(); });
        menu.Items.Add("메일 기록 폴더 열기", null, (_, _) => OpenMailLogFolder());
        menu.Items.Add("끊김 기록 보기", null, (_, _) => ShowDisconnectLog());
        menu.Items.Add("업데이트 확인", null, (_, _) => _ = CheckUpdateAsync(manual: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료 (로그아웃)", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += (_, _) => ShowMain();
        SetTrayIcon(-1);
        _tray.Visible = true;

        _timer.Tick += (_, _) => OnTimer();

        if (_startHidden)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Opacity = 0;
        }

        Load += async (_, _) => await InitAsync();
        Shown += (_, _) =>
        {
            if (!_startHidden) return;
            HideToTray(silent: true);
            WindowState = FormWindowState.Normal;
            ShowInTaskbar = true;
            Opacity = 1;
        };
        FormClosing += OnFormClosing;
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
            _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(30);
            _lastRecover = DateTime.MinValue; // 깨어나면 30초 안에 연결 상태 확인
        };
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (_, e) =>
        {
            if (e.IsAvailable && IsHandleCreated) BeginInvoke(() => { _lastRecover = DateTime.MinValue; TryRecover(); });
        };
        UpdateStatus();
    }

    private void ShowDisconnectLog()
    {
        var text = DisconnectLog.ReadRecent();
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

    private static ToolStripButton Btn(string text, Action onClick)
    {
        var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text };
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
        UserIdle.PreventSleep(_s.PreventSleep);
        SettingsForm.RefreshAutoStartPath();
        // 이전 버전의 메일함 선택 창에서 잘못 고를 수 있었던 항목(상단 메뉴·메일 목록 글자) 정리
        if (_s.Folders.RemoveAll(f => MailAnalyzer.IsNoiseLine(f.Name)) > 0) _s.Save();
        if (_s.LoadProblem.Length > 0)
            MessageBox.Show(this, _s.LoadProblem, "설정 파일", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        UpdateStatus();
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
                    DisconnectLog.Add("브라우저 엔진이 종료돼 알리미를 다시 시작합니다(다시 로그인 필요)");
                    SendPhone("🔒 업무메일 알리미: 브라우저 엔진이 멈춰 알리미를 다시 시작했습니다.\nPC에서 다시 로그인해 주세요.", isStatus: true);
                    RestartApp();
                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    try { _web.CoreWebView2?.Reload(); } catch (Exception ex) { DisconnectLog.Add("다시 불러오기 실패: " + ex.Message); }
                    Notify("다시 로그인해 주세요", "웹메일 화면이 멈춰 다시 불러왔습니다. 업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                    SendPhone("🔒 업무메일 알리미: 웹메일 화면이 멈춰 다시 불러왔습니다.\nPC에서 다시 로그인해 주세요.", isStatus: true);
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
                    _s.SessionNotified = false;
                    _s.Save();
                    SetTrayIcon(_s.LastCount);
                    UpdateStatus();
                    // 로그인 직후 20초 뒤 첫 확인
                    _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(20);
                    await SaveLoginIfTypedAsync(core);
                }
                _prevPwVisible = pwVisible;
                if (!pwVisible) { _loginFilled = false; return; }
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

    /// <summary>로그인 화면: 지켜보기 시작 + 저장된 값 채우기(한 번만). 로그인 칸을 찾았으면 true.</summary>
    private async Task<bool> AssistLoginFormAsync(CoreWebView2 core)
    {
        if (!_s.SaveLogin) return true;
        var watch = LoginAssist.JsString(await core.ExecuteScriptAsync(LoginAssist.WatchJs));
        if (watch is not ("ok" or "watching")) return false;
        if (_loginFilled) return true;
        var saved = LoginAssist.Load(_s, SecretStore.Unprotect);
        if (saved is null) { _loginFilled = true; return true; }
        var fill = LoginAssist.JsString(await core.ExecuteScriptAsync(LoginAssist.BuildFillJs(saved.Id, saved.Pw)));
        _loginFilled = fill != "noform";
        if (fill == "ok")
            _status.Text = $"저장된 로그인 정보({_s.LoginIdHint})를 채웠습니다. [로그인] 버튼을 누르고 OTP는 직접 입력하세요.";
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
        if (_checking || _loggingOut) return;
        var now = DateTime.Now;
        if (_s.SessionExpired(now))
        {
            _ = ExpireSessionAsync();
            return;
        }
        if (now - _lastAttempt >= TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)))
            _ = RunCheckAsync(manual: false);
        KeepAlive(now);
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
        try
        {
            // 목록 프레임만 새로고침 — 최상위는 건드리지 않음.
            // 창을 쓰는 중에는 (메일 작성 중일 수 있으므로) 수동 확인일 때만 새로고침.
            if ((manual || NotInActiveUse) && !string.IsNullOrEmpty(_s.RefreshFramePath))
            {
                var reloaded = await JsAsync(core,
                    MailAnalyzer.BuildReloadFrameJs(_s.RefreshFramePath, _s.RefreshFrameUrl));
                if (reloaded == "true")
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_s.RenderWaitSec, 1, 30)));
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
                    folderNew = await ReadFolderRowsAsync(core, page, rows);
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
            await RecoverAsync(core, manual, r.Message);
            if (_errorStreak >= 3 && !_s.DisconnectNotified && !manual && _topNavFailed)
            {
                Notify("웹메일 연결 끊김", "웹메일에 연결하지 못하고 있습니다. 인터넷 연결을 확인해 주세요.", ToolTipIcon.Warning);
                SendPhone("⚠️ 업무메일 알리미: 웹메일 연결이 끊겼습니다.\n그동안 새 메일 알림이 오지 않습니다. PC의 인터넷 연결을 확인해 주세요.", isStatus: true);
                _s.DisconnectNotified = true;
            }
        }
        else
        {
            if (_errorStreak > 0)
                DisconnectLog.Add($"다시 읽힘: {r.Message} ({_errorStreak}번 실패 뒤, {(DateTime.Now - _errorSince).TotalMinutes:0}분 만)");
            _errorStreak = 0;
            if (_s.DisconnectNotified)
            {
                _s.DisconnectNotified = false;
                SendPhone("✅ 업무메일 알리미: 웹메일에 다시 연결됐습니다.", isStatus: true);
            }
        }

        switch (r.Status)
        {
            case CheckStatus.Ok:
                _lastOkAt = DateTime.Now;
                _s.SessionNotified = false;
                _s.LoginAt ??= DateTime.Now;
                NotifyNewMail(r, page!, rows, folderNew);
                SetTrayIcon(r.Count);
                break;
            case CheckStatus.LoginRequired:
                SetTrayIcon(-1, warn: true);
                if (!manual && !_s.SessionNotified)
                {
                    Notify("로그인이 필요합니다", "업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                    SendPhone("🔒 업무메일 로그인이 필요합니다.\n세션이 끊겼습니다. PC에서 다시 로그인해 주세요.", isStatus: true);
                    _s.SessionNotified = true;
                }
                break;
        }
        _s.Save();
        _checking = false;
        UpdateStatus();

        if (manual)
            MessageBox.Show(this, r.Message + (r.Status == CheckStatus.Ok ? FolderSummary() : FolderSummaryStale()) + (r.Status == CheckStatus.Ok ? RowsSummary(page, rows) : ""), "확인 결과", MessageBoxButtons.OK,
                r.Status == CheckStatus.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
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
                SendPhone($"⚠️ 업무메일 알리미: Gmail 알림을 보내지 못했습니다({batch.Count}통 분). PC의 [설정] → Gmail 알림을 확인해 주세요.", isStatus: true);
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
                try { core.Navigate(_s.HomeUrl); } catch (Exception ex) { DisconnectLog.Add("다시 접속 실패: " + ex.Message); }
                Notify("다시 로그인해 주세요", "웹메일 화면이 멈춰 다시 접속했습니다. 업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                SendPhone("🔒 업무메일 알리미: 웹메일 화면이 멈춰 다시 접속했습니다.\nPC에서 다시 로그인해 주세요. 그동안 새 메일 알림이 오지 않습니다.", isStatus: true);
                _s.DisconnectNotified = true;
                _s.SessionNotified = true;   // 이어서 뜨는 '로그인 필요' 알림을 겹쳐 보내지 않음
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
    private async Task<Dictionary<string, List<MailRow>>> ReadFolderRowsAsync(CoreWebView2 core, PageSnapshot page, List<MailRow> inboxRows)
    {
        var result = new Dictionary<string, List<MailRow>>();
        var targets = new List<(FolderWatch f, int inc)>();
        foreach (var f in _s.Folders)
        {
            var n = MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath);
            if (n is { } c && f.LastCount >= 0 && c > f.LastCount) targets.Add((f, c - f.LastCount));
        }
        if (targets.Count == 0) return result;
        var inboxKeys = inboxRows.Select(x => x.Key).ToList();
        var wait = TimeSpan.FromSeconds(Math.Clamp(_s.RenderWaitSec, 1, 30));
        bool visited = false;
        try
        {
            foreach (var (f, inc) in targets.Take(MaxFolderVisits))
            {
                var res = (await JsAsync(core, MailList.BuildOpenFolderJs(f.Name), 10)).Trim('"');
                if (res == "editing") { DisconnectLog.Add($"메일함 목록 읽기: 작성 중인 글이 있어 '{f.Name}'을 누르지 않음"); break; }
                if (res != "ok") { DisconnectLog.Add($"메일함 목록 읽기: '{f.Name}' 누르기 실패({res})"); continue; }
                visited = true;
                await Task.Delay(wait);
                var p2 = MailAnalyzer.ParseScriptResult(await JsAsync(core, MailAnalyzer.ExtractJs));
                bool stillInbox = MailAnalyzer.InboxListShown(p2);
                var shown = stillInbox ? false : MailAnalyzer.FolderListShown(p2, f.Name);
                var rows = await ReadRowsAsync(core);
                bool sameAsInbox = rows.Count > 0 && rows.Select(x => x.Key).SequenceEqual(inboxKeys);
                // 눌러도 목록이 바뀌지 않았으면 쓰지 않는다. 머리글을 못 읽었으면 받은메일함과 다른 줄일 때만 그 메일함 목록으로 본다.
                bool ok = !stillInbox && !sameAsInbox && (shown == true || (shown is null && rows.Count > 0 && inboxKeys.Count > 0));
                if (!ok) { DisconnectLog.Add($"메일함 목록 읽기: '{f.Name}' 목록이 뜨지 않음(머리글 {shown?.ToString() ?? "없음"}, 줄 {rows.Count})"); continue; }
                var seen = new HashSet<string>(f.SeenKeys);
                result[f.Name] = MailList.FindNewInFolder(rows, seen, inc);
                if (rows.Count > 0) f.SeenKeys = MailList.Remember(f.SeenKeys, rows);
            }
        }
        catch (Exception ex)
        {
            DisconnectLog.Add("메일함 목록 읽기 오류: " + ex.Message);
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

    /// <summary>[지금 확인] 결과 창에 붙이는 메일 목록 읽기 점검(PC 화면에만 표시, 외부 전송 없음).</summary>
    private static string RowsSummary(PageSnapshot? page, List<MailRow> rows)
    {
        if (page is null) return "";
        if (!MailAnalyzer.InboxListShown(page))
            return rows.Count == 0
                ? "\n\n[메일 목록 읽기] 받은메일함 목록이 화면에 없고, 메일 줄도 읽지 못했습니다."
                : $"\n\n[메일 목록 읽기] 메일 줄 {rows.Count}개를 읽었지만 '받은메일함 N / M통' 글자를 못 찾아 받은메일함으로 보지 않았습니다(알림·기록·Gmail에 안 씀). 이 창을 캡처해 주세요.";
        if (rows.Count == 0)
            return "\n\n[메일 목록 읽기] 받은메일함 목록에서 메일 줄을 찾지 못했습니다. 새 메일 알림에 보낸 사람·제목이 나오지 않습니다.";
        var sample = rows.Take(3).Select(m =>
            $"· {(m.Unread ? "●" : "○")} {MailList.NameOnly(m.Sender)} | {MailList.Short(m.Subject, 40)} | {m.Date}");
        return $"\n\n[메일 목록 읽기] {rows.Count}줄 읽음 (●안읽음 {rows.Count(m => m.Unread)}줄). 위에서 3줄:\n" +
               string.Join("\n", sample) + "\n보낸 사람·제목이 바뀌어 보이면 이 창을 캡처해 주세요.";
    }

    /// <summary>
    /// 알림 기준이 아직 없거나 새로고침 프레임 정보가 없으면, 메일함 목록 프레임의 '받은메일함 N'을 찾아 자동으로 기준을 잡는다
    /// (공단 웹메일 구조 기준. 못 찾으면 [알림 기준 찾기]로 직접 지정).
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
        var newMails = MailList.FindNew(inboxRows, seenSet, inboxIncrease);
        var unseen = MailList.FindUnseen(inboxRows, seenSet);
        WriteMailLog(unseen);
        QueueGmail(unseen, r.Count);
        if (inboxRows.Count > 0) _s.SeenMailKeys = MailList.Remember(_s.SeenMailKeys, inboxRows);

        foreach (var f in _s.Folders)
        {
            var n = MailAnalyzer.ExtractFolderCount(page, f.Name, _s.RefreshFramePath);
            if (n is not { } c) continue; // 메일함이 화면에 안 보이면 이번엔 건너뜀
            if (f.LastCount >= 0 && c > f.LastCount)
            {
                parts.Add($"{f.Name} +{c - f.LastCount}");
                folderHits.Add(f.Name);
                total += c - f.LastCount;
            }
            f.LastCount = c;
        }

        if (parts.Count == 0) return;
        // 다른 메일함에서 읽은 새 메일은 [메일함] 표시를 붙여 함께 알린다(받은메일함 것 다음에)
        foreach (var name in folderHits)
            if (folderNew.TryGetValue(name, out var fr))
                newMails.AddRange(fr.Select(m => m with { Subject = $"[{name}] {m.Subject}" }));
        if (newMails.Count > 8) newMails = newMails.Take(8).ToList();
        var title = folderHits.Count > 0
            ? $"[{string.Join(", ", folderHits)}] 새 메일"
            : $"새 메일 {total}통";
        var pcText = _s.PcDetail && newMails.Count > 0
            ? string.Join("\n", newMails.Select(m => $"{MailList.NameOnly(m.Sender)}: {MailList.Short(m.Subject, 70)}")) +
              (folderHits.Count > 0 ? "\n" + string.Join(", ", parts) : "") + $"\n(받은메일함 안읽음 {r.Count}통)"
            : string.Join(", ", parts) + $"  (받은메일함 안읽음 {r.Count}통)";
        Notify(title, pcText.Length > 250 ? pcText[..250] + "…" : pcText, ToolTipIcon.Info);
        SendPhone(Telegram.NewMailMessage(folderHits, parts, r.Count, newMails, _s.PhoneDetail), isStatus: false);
    }

    /// <summary>확인에 실패했을 때: 메일함 숫자는 지금 읽은 값이 아니라 마지막으로 읽은 값임을 밝힌다.</summary>
    private string FolderSummaryStale()
    {
        var f = FolderSummary();
        if (f.Length == 0) return "";
        var when = _lastOkAt is { } t ? t.ToString("HH:mm") : "?";
        return $"\n\n[아래 메일함 숫자는 지금 읽은 값이 아니라 마지막으로 읽은 값({when})입니다]" + f +
               "\n\n자동 복구를 시도했습니다. 트레이 메뉴 [끊김 기록 보기]에서 과정을 볼 수 있습니다.";
    }

    private string FolderSummary() =>
        _s.Folders.Count == 0 ? "" :
        "\n" + string.Join("\n", _s.Folders.Select(f => $"· {f.Name}: {(f.LastCount >= 0 ? f.LastCount + "통" : "확인 안 됨")}"));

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

        static void OnDialog(object? s, CoreWebView2ScriptDialogOpeningEventArgs e) => e.Accept();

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

        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.ScriptDialogOpening += OnDialog;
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
        finally
        {
            core.ScriptDialogOpening -= OnDialog;
            core.Settings.AreDefaultScriptDialogsEnabled = true;
        }

        core.CookieManager.DeleteAllCookies();
        _prevPwVisible = false;
        _loginFilled = false;
        _s.LoginAt = null;
        _s.Save();
        _loggingOut = false;
        if (goHome) core.Navigate(_s.HomeUrl);
    }

    /// <summary>최대 로그인 유지시간이 지나면 로그아웃시켜 재로그인(재인증)을 강제한다.</summary>
    private async Task ExpireSessionAsync()
    {
        if (_loggingOut) return;
        await LogoutAsync(goHome: true);
        if (!_s.SessionNotified)
        {
            Notify("다시 로그인해 주세요",
                $"보안을 위해 로그인 후 {_s.MaxSessionHours}시간이 지나 자동 로그아웃했습니다.", ToolTipIcon.Warning);
            SendPhone($"🔒 보안을 위해 로그인 후 {_s.MaxSessionHours}시간이 지나 업무메일에서 자동 로그아웃했습니다.", isStatus: true);
            _s.SessionNotified = true;
        }
        _s.LastStatus = "최대 로그인 유지시간이 지나 로그아웃됨";
        _s.Save();
        SetTrayIcon(-1, warn: true);
        UpdateStatus();
    }

    private async Task ManualLogoutAsync()
    {
        await LogoutAsync(goHome: true);
        _s.LastCount = -1;
        _s.SessionNotified = false;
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
        var selected = new HashSet<string>(_s.Folders.Select(f => f.Name));
        // 예전 버전에서 '국토부'처럼 번호 없이 적은 이름도 목록의 '1 국토부'에 체크되도록
        foreach (var f in folders)
            if (_s.Folders.Any(w => w.Name.Replace(" ", "") == f.Name.Replace(" ", "") ||
                                    f.Name.Replace(" ", "").EndsWith(w.Name.Replace(" ", ""))))
                selected.Add(f.Name);
        if (inboxName is not null && _s.InboxAlerts) selected.Add(inboxName);

        var picked = Dialogs.PickFolders(this, folders, selected);
        if (picked is null) return;

        _s.InboxAlerts = inboxName is not null && picked.Contains(inboxName);
        var counts = folders.ToDictionary(f => f.Name, f => f.Count);
        _s.Folders = picked.Where(n => n != inboxName)
            .Select(n => new FolderWatch { Name = n, LastCount = counts.TryGetValue(n, out var c) ? c : -1 })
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
        using var f = new SettingsForm(_s, () => _ = ManualLogoutAsync());
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            _s.Save();
            if (_s.HomeUrl != oldHome && !string.IsNullOrWhiteSpace(_s.HomeUrl)) _web.CoreWebView2?.Navigate(_s.HomeUrl);
            UserIdle.PreventSleep(_s.PreventSleep);
            UpdateStatus();
        }
    }

    // ───────────────────────── 창 · 트레이 ─────────────────────────

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_exiting && _s.CloseToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray(silent: false);
            return;
        }

        // 종료할 때는 웹메일을 정상 로그아웃시키고 닫는다 (윈도우 종료 중이면 생략)
        if (!_readyToClose && _web.CoreWebView2 is not null && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            _ = CloseAfterLogoutAsync();
            return;
        }

        _timer.Stop();
        UserIdle.PreventSleep(false);
        _tray.Visible = false;
        _tray.Dispose();
    }

    private async Task CloseAfterLogoutAsync()
    {
        Hide();
        try { await LogoutAsync(goHome: false); } catch { /* 무시 */ }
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

    public void ShowMain()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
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

    public void ExitForUpgrade()
    {
        _exiting = true;
        Close();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    /// <summary>휴대폰(텔레그램)으로 한 줄 알림. 실패해도 프로그램 동작에는 영향 없음.</summary>
    private async void SendPhone(string text, bool isStatus)
    {
        if (!_s.TelegramEnabled || (isStatus && !_s.TelegramStatusAlerts)) return;
        var token = SecretStore.Unprotect(_s.TelegramTokenProtected);
        if (token.Length == 0 || _s.TelegramChatId.Length == 0) return;
        var r = await Telegram.SendAsync(token, _s.TelegramChatId, text);
        _s.LastPhoneError = r.Ok ? "" : $"{DateTime.Now:MM-dd HH:mm} {r.Error}";
        _s.Save();
        UpdateStatus();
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
        if (string.IsNullOrWhiteSpace(_s.CountRegex)) parts.Add("알림 기준 미설정 → 받은편지함에서 [알림 기준 찾기]");
        if (_s.KeepAliveEnabled && _s.LoginAt is not null)
            parts.Add(_s.KeepAliveAlways ? "로그인 항상 유지" : _keepAlivePaused ? "로그인 유지 멈춤(PC 미사용)" : "로그인 유지 중");
        if (_s.PreventSleep) parts.Add("절전 막는 중");
        if (_s.Folders.Count > 0) parts.Add("알림 메일함: " + (_s.InboxAlerts ? "받은메일함, " : "") + string.Join(", ", _s.Folders.Select(f => f.Name)));
        if (_rowsMissing) parts.Add("메일 줄 못 읽음 → [지금 확인] 결과 창을 캡처해 주세요");
        if (_s.GmailAlertEnabled) parts.Add(_s.LastGmailError.Length == 0
            ? "Gmail 알림 켜짐" + (_s.GmailPending.Count > 0 ? $"(대기 {_s.GmailPending.Count}통)" : "")
            : "Gmail 알림 실패: " + _s.LastGmailError);
        if (_s.MailLogEnabled) parts.Add(_s.LastMailLogError.Length == 0 ? "메일 기록 켜짐" : "메일 기록 실패: " + _s.LastMailLogError);
        if (_s.TelegramEnabled) parts.Add(_s.LastPhoneError.Length == 0 ? "휴대폰 알림 켜짐" : "휴대폰 알림 실패: " + _s.LastPhoneError);
        _status.Text = string.Join("   |   ", parts);
    }
}
