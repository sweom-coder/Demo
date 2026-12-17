using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DuetApp;

/// <summary>Duet(claude.ai) 화면만 띄우는 전용 창. 주소창 없음, 트레이 상주, 로그인 유지.</summary>
public sealed class MainForm : Form
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Malgun Gothic", 11f), ForeColor = Color.DimGray, Text = "Duet 여는 중…",
    };
    private readonly NotifyIcon _tray = new();
    private readonly ToolStripMenuItem _miCloseToTray = new("창 닫기(X)를 누르면 트레이로 숨기기");
    private readonly ToolStripMenuItem _miAutoStart = new("윈도우 시작할 때 자동 실행(트레이로)");
    private readonly ToolStripMenuItem _miTopMost = new("항상 위에 표시");

    private readonly string? _capturePath;
    private bool _allowShow;
    private bool _exiting;
    private bool _webStarted;
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 800 };

    public MainForm(bool startHidden, string? capturePath)
    {
        _capturePath = capturePath;
        _allowShow = !startHidden;

        Text = "Duet";
        Icon = LoadAppIcon();
        MinimumSize = new Size(420, 360);
        StartPosition = FormStartPosition.Manual;
        RestoreBounds_();
        TopMost = _settings.AlwaysOnTop && capturePath == null;
        BackColor = Color.White;

        Controls.Add(_web);
        Controls.Add(_status);
        _status.BringToFront();

        BuildTray();

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveBounds(); };
        Move += (_, _) => ScheduleSave();
        Resize += (_, _) => ScheduleSave();
        VisibleChanged += (_, _) => { if (Visible) StartWebOnce(); };
    }

    // ───────── 창 표시/숨김 ─────────

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow)
        {
            // 자동 실행(--tray): 창은 숨긴 채 트레이에서 시작
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    public void ShowMain()
    {
        _allowShow = true;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = _settings.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
        // 다른 창 뒤에 깔리지 않게 잠깐 맨 위로
        if (!TopMost) { TopMost = true; TopMost = false; }
        StartWebOnce();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && _capturePath == null && e.CloseReason == CloseReason.UserClosing && _settings.CloseToTray)
        {
            e.Cancel = true;
            SaveBounds();
            Hide();
            if (!_settings.TrayTipShown)
            {
                _tray.ShowBalloonTip(4000, "Duet 은 트레이에서 계속 실행 중",
                    "작업표시줄 오른쪽 아이콘을 두 번 누르면 다시 열립니다. 끝내려면 아이콘 우클릭 → 종료.", ToolTipIcon.Info);
                _settings.TrayTipShown = true;
                _settings.Save();
            }
            return;
        }
        SaveBounds();
        _tray.Visible = false;
        base.OnFormClosing(e);
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    // ───────── WebView2 ─────────

    private void StartWebOnce()
    {
        if (_webStarted) return;
        _webStarted = true;
        _ = InitWebAsync();
    }

    private async Task InitWebAsync()
    {
        try
        {
            var opts = new CoreWebView2EnvironmentOptions { Language = "ko-KR" };
            var env = await CoreWebView2Environment.CreateAsync(null, AppSettings.WebViewDataDir, opts);
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            _status.Text = "화면 엔진(WebView2)을 시작하지 못했습니다.\n" + ex.Message;
            return;
        }

        var core = _web.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = false;
        s.IsStatusBarEnabled = false;
        s.AreDefaultContextMenusEnabled = true;
        s.IsZoomControlEnabled = true;
        s.AreBrowserAcceleratorKeysEnabled = true;

        _web.ZoomFactor = Math.Clamp(_settings.Zoom, 0.25, 5.0);
        _web.ZoomFactorChanged += (_, _) => { _settings.Zoom = _web.ZoomFactor; ScheduleSave(); };

        core.DocumentTitleChanged += (_, _) => UpdateTitle();
        core.NewWindowRequested += OnNewWindowRequested;
        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.PermissionRequested += OnPermissionRequested;
        core.ProcessFailed += OnProcessFailed;

        core.Navigate(_settings.HomeUrl);
    }

    private void UpdateTitle()
    {
        var t = _web.CoreWebView2?.DocumentTitle?.Trim();
        Text = string.IsNullOrEmpty(t) ? "Duet" : $"Duet · {t}";
        _tray.Text = Trim63(Text);
    }

    private static string Trim63(string s) => s.Length <= 63 ? s : s[..63];

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // mailto:, tel: 같은 주소는 윈도우 기본 앱으로
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) &&
            u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp &&
            u.Scheme != "about" && u.Scheme != "data" && u.Scheme != "blob")
        {
            e.Cancel = true;
            Shell.Open(e.Uri);
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        _status.Visible = false;
        _web.BringToFront();
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            _tray.Text = Trim63($"Duet · 연결 안 됨({e.WebErrorStatus})");
        if (_capturePath != null) _ = CaptureAndExitAsync();
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var url = e.Uri;
        if (!LinkPolicy.IsInApp(url, _settings.HomeUrl))
        {
            // 대화 속 외부 링크는 기본 브라우저로
            e.Handled = true;
            Shell.Open(url);
            return;
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) &&
            (LinkPolicy.SameOrSub(u.Host, "claude.ai") || LinkPolicy.SameOrSub(u.Host, "claude.com")))
        {
            // Claude 안의 링크(새 탭으로 열기 등)는 이 창에서
            e.Handled = true;
            _web.CoreWebView2.Navigate(url);
            return;
        }
        // 구글·애플 로그인 같은 팝업은 WebView2 기본 팝업 창으로(로그인 결과가 이 창으로 돌아옴)
    }

    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u)) return;
        bool claude = LinkPolicy.SameOrSub(u.Host, "claude.ai") || LinkPolicy.SameOrSub(u.Host, "claude.com");
        if (!claude) return; // 그 외는 WebView2 기본 질문 창
        switch (e.PermissionKind)
        {
            case CoreWebView2PermissionKind.Notifications:
            case CoreWebView2PermissionKind.ClipboardRead:
                e.State = CoreWebView2PermissionState.Allow;
                break;
            // 마이크(음성 입력) 등은 처음 한 번 WebView2 가 묻는다
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        BeginInvoke(() =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                // 화면 엔진 전체가 꺼졌으면 앱을 다시 시작
                try
                {
                    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Visible ? "--restart" : "--restart --tray")
                        { UseShellExecute = false });
                }
                catch { /* 무시 */ }
                ExitApp();
            }
            else
            {
                try { _web.CoreWebView2?.Reload(); } catch { /* 무시 */ }
            }
        });
    }

    // ───────── 트레이 ─────────

    private void BuildTray()
    {
        _tray.Icon = Icon;
        _tray.Text = "Duet";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

        var menu = new ContextMenuStrip { Font = new Font("Malgun Gothic", 9f) };
        menu.Items.Add("Duet 열기", null, (_, _) => ShowMain());
        menu.Items.Add("새로고침", null, (_, _) => { ShowMain(); _web.CoreWebView2?.Reload(); });
        menu.Items.Add("처음 화면으로", null, (_, _) => { ShowMain(); _web.CoreWebView2?.Navigate(_settings.HomeUrl); });
        menu.Items.Add(new ToolStripSeparator());

        _miCloseToTray.Checked = _settings.CloseToTray;
        _miCloseToTray.Click += (_, _) =>
        {
            _settings.CloseToTray = !_settings.CloseToTray;
            _miCloseToTray.Checked = _settings.CloseToTray;
            _settings.Save();
        };
        _miAutoStart.Click += (_, _) =>
        {
            try { AutoStart.Set(!AutoStart.IsEnabled()); }
            catch (Exception ex) { MessageBox.Show("자동 실행 설정을 바꾸지 못했습니다.\n" + ex.Message, "Duet"); }
            _miAutoStart.Checked = AutoStart.IsEnabled();
        };
        _miTopMost.Checked = _settings.AlwaysOnTop;
        _miTopMost.Click += (_, _) =>
        {
            _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
            _miTopMost.Checked = TopMost = _settings.AlwaysOnTop;
            _settings.Save();
        };
        menu.Items.Add(_miCloseToTray);
        menu.Items.Add(_miAutoStart);
        menu.Items.Add(_miTopMost);
        menu.Items.Add("처음 화면 주소 바꾸기…", null, (_, _) => ChangeHomeUrl());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"정보 (v{AppSettings.Version})", null, (_, _) => ShowAbout());
        menu.Items.Add("종료", null, (_, _) => ExitApp());
        menu.Opening += (_, _) => _miAutoStart.Checked = AutoStart.IsEnabled();
        _tray.ContextMenuStrip = menu;
    }

    private void ChangeHomeUrl()
    {
        var input = Prompt.Ask(this, "처음 화면 주소",
            "앱을 켜면 열 주소입니다(https 만).\n기본값: " + AppSettings.DefaultHomeUrl, _settings.HomeUrl);
        if (input == null) return;
        var url = string.IsNullOrWhiteSpace(input) ? AppSettings.DefaultHomeUrl : AppSettings.NormalizeUrl(input);
        if (url == null)
        {
            MessageBox.Show(this, "https:// 로 시작하는 주소만 쓸 수 있습니다.", "Duet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.HomeUrl = url;
        _settings.Save();
        ShowMain();
        _web.CoreWebView2?.Navigate(url);
    }

    private void ShowAbout()
    {
        string engine;
        try { engine = CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch { engine = "?"; }
        MessageBox.Show(
            $"Duet 전용 창 v{AppSettings.Version}\n\n" +
            $"처음 화면: {_settings.HomeUrl}\n" +
            $"로그인 정보 폴더: {AppSettings.WebViewDataDir}\n" +
            $"설정 파일: {Path.Combine(AppSettings.DataDir, "settings.json")}\n" +
            $"화면 엔진(WebView2): {engine}\n\n" +
            "로그아웃하려면 Duet 화면에서 직접 로그아웃하세요.",
            "Duet 정보", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ───────── 창 위치 기억 ─────────

    private void RestoreBounds_()
    {
        if (_capturePath != null) { Bounds = new Rectangle(40, 40, 1280, 800); return; }
        var r = new Rectangle(_settings.X, _settings.Y, Math.Max(_settings.Width, 420), Math.Max(_settings.Height, 360));
        bool onScreen = _settings.X != int.MinValue &&
                        Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, 200, 80)));
        if (!onScreen)
        {
            var wa = Screen.PrimaryScreen!.WorkingArea;
            r.Width = Math.Min(r.Width, wa.Width);
            r.Height = Math.Min(r.Height, wa.Height);
            r.X = wa.Left + (wa.Width - r.Width) / 2;
            r.Y = wa.Top + (wa.Height - r.Height) / 2;
        }
        Bounds = r;
        if (_settings.Maximized) WindowState = FormWindowState.Maximized;
    }

    private void ScheduleSave()
    {
        if (_capturePath != null || !IsHandleCreated) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveBounds()
    {
        if (_capturePath != null) return;
        if (WindowState == FormWindowState.Normal && Visible)
        {
            _settings.X = Left; _settings.Y = Top; _settings.Width = Width; _settings.Height = Height;
        }
        if (WindowState != FormWindowState.Minimized && Visible)
            _settings.Maximized = WindowState == FormWindowState.Maximized;
        _settings.Save();
    }

    // ───────── 아이콘 ─────────

    private static Icon LoadAppIcon()
    {
        try
        {
            using var st = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico");
            if (st != null) return new Icon(st);
        }
        catch { /* 무시 */ }
        return SystemIcons.Application;
    }

    // ───────── 실행 화면 캡처(빌드 확인용: DuetApp.exe --capture 경로.png) ─────────

    private bool _capturing;

    private async Task CaptureAndExitAsync()
    {
        if (_capturing || _capturePath == null) return;
        _capturing = true;
        await Task.Delay(12000); // 화면이 다 그려질 때까지
        try
        {
            Activate();
            await Task.Delay(500);
            var b = Bounds;
            using var bmp = new Bitmap(b.Width, b.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            bmp.Save(_capturePath, System.Drawing.Imaging.ImageFormat.Png);

            using var fs = File.Create(Path.ChangeExtension(_capturePath, null) + "-web.png");
            await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(_capturePath + ".error.txt", ex.ToString()); } catch { /* 무시 */ }
        }
        ExitApp();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tray.Dispose(); _saveTimer.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>한 줄 입력 창.</summary>
internal static class Prompt
{
    public static string? Ask(IWin32Window owner, string title, string message, string value)
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 150),
            Font = new Font("Malgun Gothic", 9f), ShowInTaskbar = false,
        };
        var lbl = new Label { Text = message, Left = 12, Top = 12, Width = 496, Height = 44 };
        var box = new TextBox { Text = value, Left = 12, Top = 62, Width = 496 };
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Left = 336, Top = 104, Width = 80 };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Left = 428, Top = 104, Width = 80 };
        f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}
