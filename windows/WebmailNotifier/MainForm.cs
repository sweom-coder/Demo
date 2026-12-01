using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebmailNotifier;

public sealed class MainForm : Form
{
    private readonly AppSettings _s = AppSettings.Load();
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly bool _startHidden;

    private CoreWebView2Environment? _env;
    private CheckService? _checker;
    private bool _initStarted, _checking, _exiting, _prevPwVisible, _trayTipShown;
    private DateTime _lastAttempt = DateTime.MinValue;
    private string? _resumeUrl;
    private Icon? _trayIcon;

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        Text = "업무메일 알리미";
        Size = new Size(1280, 900);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icons.Create(size: 32);

        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(20, 20) };
        bar.Items.Add(Btn("◀ 뒤로", () => { if (_web.CanGoBack) _web.GoBack(); }));
        bar.Items.Add(Btn("새로고침", () => _web.Reload()));
        bar.Items.Add(Btn("처음 화면", GoHome));
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(Btn("지금 확인", () => _ = RunCheckAsync(manual: true)));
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
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("종료", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.Text = "업무메일 알리미";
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
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) _lastAttempt = DateTime.MinValue;
        };
        UpdateStatus();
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
        core.NavigationCompleted += async (_, _) => await DetectLoginAsync();
        core.NewWindowRequested += OnNewWindowRequested;
        core.DocumentTitleChanged += (_, _) => Text = $"{core.DocumentTitle} - 업무메일 알리미";
        _checker = new CheckService(this, _env);

        if (string.IsNullOrWhiteSpace(_s.HomeUrl))
        {
            if (_startHidden) ShowMain();
            var url = Dialogs.Prompt(this, "처음 설정",
                "웹메일 주소를 입력하세요. (휴대폰·PC 브라우저에서 접속하는 그 주소)\n예: https://mail.example.or.kr", "https://");
            if (!string.IsNullOrWhiteSpace(url) && url != "https://")
            {
                _s.HomeUrl = NormalizeUrl(url);
                _s.Save();
            }
        }

        if (!_startHidden) GoHome();
        else _resumeUrl = null;

        _timer.Start();
        UpdateStatus();
    }

    private static string NormalizeUrl(string url)
    {
        url = url.Trim();
        return url.Contains("://") ? url : "https://" + url;
    }

    private void GoHome()
    {
        if (_web.CoreWebView2 is null || string.IsNullOrWhiteSpace(_s.HomeUrl)) return;
        _web.CoreWebView2.Navigate(_s.HomeUrl);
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

    /// <summary>비밀번호 칸이 보이던 화면에서 사라지면 '직접 로그인 완료'로 본다.</summary>
    private async Task DetectLoginAsync()
    {
        if (_web.CoreWebView2 is null) return;
        try
        {
            await Task.Delay(800);
            if (_web.CoreWebView2.Source.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
            var r = await _web.CoreWebView2.ExecuteScriptAsync(MailAnalyzer.PasswordVisibleJs);
            bool pwVisible = r == "true";
            if (_prevPwVisible && !pwVisible)
            {
                _s.LoginAt = DateTime.Now;
                _s.SessionNotified = false;
                _s.Save();
                SetTrayIcon(_s.LastCount);
                UpdateStatus();
                _lastAttempt = DateTime.Now - TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)) + TimeSpan.FromSeconds(20);
            }
            _prevPwVisible = pwVisible;
        }
        catch
        {
            // 페이지 전환 중 오류는 무시
        }
    }

    // ───────────────────────── 새 메일 확인 ─────────────────────────

    private void OnTimer()
    {
        if (_checking) return;
        var now = DateTime.Now;
        if (_s.SessionExpired(now))
        {
            ExpireSession();
            return;
        }
        if (now - _lastAttempt >= TimeSpan.FromMinutes(Math.Max(1, _s.IntervalMin)))
            _ = RunCheckAsync(manual: false);
    }

    private async Task RunCheckAsync(bool manual)
    {
        if (_checking || _checker is null) return;
        var now = DateTime.Now;
        if (!manual && (!_s.Enabled || !_s.InActiveHours(now))) return;
        if (string.IsNullOrWhiteSpace(_s.EffectiveCheckUrl))
        {
            if (manual) MessageBox.Show(this, "웹메일 주소가 설정되지 않았습니다. [설정]에서 입력하세요.", Text);
            return;
        }
        if (_s.SessionExpired(now))
        {
            ExpireSession();
            return;
        }

        _checking = true;
        _lastAttempt = now;
        _status.Text = "새 메일 확인 중…";
        CheckResult r;
        try
        {
            var page = await _checker.FetchAsync(_s.EffectiveCheckUrl, _s.RenderWaitSec);
            r = MailAnalyzer.Analyze(page, _s);
        }
        catch (Exception ex)
        {
            r = new CheckResult(CheckStatus.Error, -1, "확인 실패: " + ex.Message);
        }
        finally
        {
            _checker.Reset();
        }

        _s.LastCheckAt = DateTime.Now;
        _s.LastStatus = r.Message;
        switch (r.Status)
        {
            case CheckStatus.Ok:
                _s.SessionNotified = false;
                _s.LoginAt ??= DateTime.Now;
                if (_s.LastCount >= 0 && r.Count > _s.LastCount)
                    Notify("새 메일 " + (r.Count - _s.LastCount) + "통", $"안읽은 메일 {r.Count}통", ToolTipIcon.Info);
                _s.LastCount = r.Count;
                SetTrayIcon(r.Count);
                break;
            case CheckStatus.LoginRequired:
                SetTrayIcon(-1, warn: true);
                if (!manual && !_s.SessionNotified)
                {
                    Notify("로그인이 필요합니다", "업무메일 알리미를 열어 다시 로그인해 주세요.", ToolTipIcon.Warning);
                    _s.SessionNotified = true;
                }
                break;
        }
        _s.Save();
        _checking = false;
        UpdateStatus();

        if (manual)
            MessageBox.Show(this, r.Message, "확인 결과", MessageBoxButtons.OK,
                r.Status == CheckStatus.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>최대 로그인 유지시간이 지나면 쿠키를 지워 재로그인(재인증)을 강제한다.</summary>
    private void ExpireSession()
    {
        _web.CoreWebView2?.CookieManager.DeleteAllCookies();
        _s.LoginAt = null;
        _prevPwVisible = false;
        if (!_s.SessionNotified)
        {
            Notify("다시 로그인해 주세요",
                $"보안을 위해 로그인 후 {_s.MaxSessionHours}시간이 지나 자동 로그아웃했습니다.", ToolTipIcon.Warning);
            _s.SessionNotified = true;
        }
        _s.LastStatus = "최대 로그인 유지시간이 지나 로그아웃됨";
        _s.Save();
        SetTrayIcon(-1, warn: true);
        UpdateStatus();
        if (Visible) GoHome();
    }

    private void Logout()
    {
        _web.CoreWebView2?.CookieManager.DeleteAllCookies();
        _s.LoginAt = null;
        _s.LastCount = -1;
        _s.SessionNotified = false;
        _s.LastStatus = "로그아웃함";
        _s.Save();
        SetTrayIcon(-1);
        UpdateStatus();
        GoHome();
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
                "받은편지함 화면(왼쪽 메뉴에 '받은편지함 3'처럼 숫자가 보이는 화면)에서 다시 실행하거나,\n" +
                "[설정]에서 패턴을 직접 입력하세요.",
                "알림 기준 찾기", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var pick = Dialogs.PickCandidate(this, candidates, page.Url);
        if (pick is null) return;
        _s.CountRegex = pick.Value.candidate.Pattern;
        _s.CountIndex = pick.Value.candidate.Index;
        if (pick.Value.useThisUrl) _s.CheckUrl = page.Url;
        _s.LastCount = pick.Value.candidate.Count;
        _s.Save();
        SetTrayIcon(_s.LastCount);
        await RunCheckAsync(manual: true);
    }

    // ───────────────────────── 설정 ─────────────────────────

    private void OpenSettings()
    {
        using var f = new SettingsForm(_s, Logout);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            _s.Save();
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
        _timer.Stop();
        _checker?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
    }

    /// <summary>
    /// 트레이로 숨길 때 메인 화면을 비운다. 숨은 창에서 웹메일 스크립트가 계속 돌며
    /// 세션을 붙잡아 두지 않게 하기 위함(새 메일 확인은 주기적으로만 접속).
    /// </summary>
    private void HideToTray(bool silent)
    {
        if (_web.CoreWebView2 is { } core && core.Source != "about:blank")
        {
            _resumeUrl = core.Source;
            core.Navigate("about:blank");
        }
        Hide();
        if (!silent && !_trayTipShown)
        {
            _trayTipShown = true;
            Notify("업무메일 알리미", "창을 닫아도 트레이에서 새 메일을 계속 확인합니다. 종료는 트레이 아이콘 우클릭 → 종료.",
                ToolTipIcon.None);
        }
    }

    public void ShowMain()
    {
        if (!Visible)
        {
            Show();
            if (_web.CoreWebView2 is not null)
            {
                if (!string.IsNullOrEmpty(_resumeUrl) && !WebViewSetup.IsExternal(_resumeUrl, _s.HomeUrl))
                    _web.CoreWebView2.Navigate(_resumeUrl);
                else GoHome();
                _resumeUrl = null;
            }
        }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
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
        _status.Text = string.Join("   |   ", parts);
    }
}
