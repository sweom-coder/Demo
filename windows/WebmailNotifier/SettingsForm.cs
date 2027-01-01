using Microsoft.Win32;

namespace WebmailNotifier;

public sealed class SettingsForm : Form
{
    private readonly AppSettings _s;
    private readonly TextBox _home = new() { Width = 420 };
    private readonly TextBox _regex = new() { Width = 330 };
    private readonly NumericUpDown _index = Num(0, 50);
    private readonly TextBox _folders = new() { Width = 420, PlaceholderText = "맨 위 [메일함 고르기]에서 체크로 고르는 것을 권장" };
    private readonly TextBox _loginKw = new() { Width = 200, PlaceholderText = "예: login (선택)" };
    private readonly NumericUpDown _interval = Num(2, 120);
    private readonly NumericUpDown _start = Num(0, 24);
    private readonly NumericUpDown _end = Num(0, 24);
    private readonly NumericUpDown _maxSession = Num(0, 24);
    private readonly CheckBox _keepAlive = new() { Text = "웹메일 로그인 유지 (유휴 로그아웃 방지)", AutoSize = true };
    private readonly NumericUpDown _keepIdle = Num(1, 60);
    private readonly CheckBox _keepAlways = new() { Text = "PC를 안 쓸 때(자리 비움·화면 잠금)도 로그인 유지", AutoSize = true };
    private readonly CheckBox _preferBio = new() { Text = "로그인 화면에서 '모바일생체인증'을 기본으로 골라 두기 (OTP로 바꾸려면 화면에서 직접 고름)", AutoSize = true };
    private readonly CheckBox _saveLogin = new() { Text = "로그인 정보 저장 (로그인 성공 뒤 이 PC에만 암호화 저장, 다음 로그인 화면에 칸만 채움)", AutoSize = true };
    private readonly Label _loginSaved = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly CheckBox _preventSleep = new() { Text = "앱 실행 중 PC 절전 막기 (화면 꺼짐·잠금은 그대로, 배터리 소모 증가)", AutoSize = true };
    private readonly NumericUpDown _wait = Num(1, 30);
    private readonly CheckBox _missingZero = new() { Text = "화면에 숫자가 없으면 안읽은 메일 0통으로 봄", AutoSize = true };
    private readonly CheckBox _enabled = new() { Text = "새 메일 자동 확인 사용", AutoSize = true };
    private readonly CheckBox _closeToTray = new() { Text = "창을 닫으면 트레이에서 계속 실행", AutoSize = true };
    private readonly CheckBox _autoStart = new() { Text = "윈도우 시작 시 자동 실행 (트레이로)", AutoSize = true };
    private readonly CheckBox _tgEnabled = new() { Text = "새 메일이 오면 텔레그램으로도 알림", AutoSize = true };
    private readonly TextBox _tgToken = new() { Width = 330, UseSystemPasswordChar = true, PlaceholderText = "BotFather가 알려준 봇 토큰" };
    private readonly TextBox _tgChat = new() { Width = 160, PlaceholderText = "[찾기]로 자동 입력" };
    private readonly CheckBox _tgStatus = new() { Text = "로그인 필요·알리미 꺼짐·PC 절전도 휴대폰으로 알림", AutoSize = true };
    private readonly ComboBox _tgDetail = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly CheckBox _pcDetail = new() { Text = "PC 알림에 보낸 사람·제목 표시 (PC 밖으로 나가지 않음)", AutoSize = true };

    private readonly CheckBox _mlEnabled = new() { Text = "Claude 할 일 정리용 메일 기록 (받은메일함 새 메일의 보낸 사람·제목만, 기본 꺼짐)", AutoSize = true };
    private readonly TextBox _mlDir = new() { Width = 330 };
    private readonly NumericUpDown _mlKeep = Num(1, 90);
    private readonly CheckBox _mlDomain = new() { Text = "보낸 사람 주소는 @도메인만 기록", AutoSize = true };

    private readonly CheckBox _gmEnabled = new() { Text = "Gmail로 새 메일 요약 보내기 (「메일관련-알림」 채널용, 기본 꺼짐)", AutoSize = true };
    private readonly TextBox _gmAddr = new() { Width = 260, PlaceholderText = "본인 Gmail (보내는·받는 주소 겸용)" };
    private readonly TextBox _gmPw = new() { Width = 200, UseSystemPasswordChar = true, PlaceholderText = "앱 비밀번호 16자리" };
    private readonly ComboBox _gmDetail = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly NumericUpDown _gmStart = Num(0, 24);
    private readonly NumericUpDown _gmEnd = Num(0, 24);
    private readonly CheckBox _gmWeekdays = new() { Text = "평일만", AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
    private readonly NumericUpDown _gmMax = Num(1, 300);

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "WebmailNotifier";

    public SettingsForm(AppSettings s, Action onLogout, Action? onFindCriteria = null)
    {
        _s = s;
        Text = "설정 - 업무메일 알리미";
        // v0.7.5: 화면보다 길면 [저장]이 잘리던 문제 — 창은 화면 안 크기로, 내용은 스크롤, [저장]·[취소]는 아래 고정
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        Padding = new Padding(12, 12, 0, 0);

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = Point.Empty, Margin = new Padding(0, 0, 12, 12) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 0) });
            t.Controls.Add(c);
        }
        void Full(Control c)
        {
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
        }
        Control Inline(params Control[] cs)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            foreach (var c in cs) p.Controls.Add(c);
            return p;
        }
        Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 6, 0, 0) };

        Full(Section("웹메일"));
        Row("웹메일 주소", _home);
        Row("안읽은 메일 수 패턴", Inline(_regex, Hint("순번"), _index));
        Row("따로 알릴 메일함", _folders);
        Row("로그인 화면 주소 키워드", _loginKw);
        Full(Hint("※ 패턴은 알리미가 받은메일함 숫자로 자동으로 잡습니다(직접 고를 일은 아래 '고급' 참고).\n" +
                  "※ '따로 알릴 메일함'은 왼쪽 메일함 목록의 이름 그대로(앞 번호 제외) 적으세요. 그 메일함에 안읽은 메일이 늘면 따로 알립니다."));

        Full(Section("확인 주기"));
        Row("확인 간격", Inline(_interval, Hint("분")));
        Row("확인 시간대", Inline(_start, Hint("시 ~"), _end, Hint("시  (0~24 = 항상)")));
        Row("화면 로딩 대기", Inline(_wait, Hint("초 (숫자가 늦게 뜨면 늘리세요)")));
        Full(_missingZero);
        Full(_enabled);

        Full(Section("보안"));
        Row("최대 로그인 유지", Inline(_maxSession, Hint("시간 후 자동 로그아웃 (0 = 웹메일 정책에 맡김)")));
        Full(_keepAlive);
        Full(_keepAlways);
        Row("PC 미사용 기준", Inline(_keepIdle, Hint("분 동안 입력이 없으면 유지를 멈춤 (위 '안 쓸 때도 유지'를 끈 경우)")));
        Full(_preventSleep);
        Full(Hint("※ '안 쓸 때도 유지'를 켜면 자리를 비울 때 윈도우 화면 잠금(Win+L)을 꼭 사용하세요."));
        _keepAlways.CheckedChanged += (_, _) => _keepIdle.Enabled = !_keepAlways.Checked;
        var logout = new Button { Text = "지금 로그아웃", AutoSize = true };
        logout.Click += (_, _) => { onLogout(); DialogResult = DialogResult.Cancel; Close(); };
        Full(logout);
        Full(_preferBio);
        Full(_saveLogin);
        var clearLogin = new Button { Text = "저장된 로그인 정보 지우기", AutoSize = true };
        clearLogin.Click += (_, _) =>
        {
            LoginAssist.Clear(_s);
            _s.Save();
            ShowLoginSaved();
        };
        Full(Inline(clearLogin, _loginSaved));
        Full(Hint("로그인 버튼과 2차 인증(휴대폰 생체인증·OTP)은 항상 직접 합니다. OTP는 저장하지 않습니다. 저장값은 이 윈도우 계정에서만 풀립니다(DPAPI).\n기관 보안지침상 업무용 비밀번호 저장이 허용되는지 확인하고 쓰세요. 끄면 저장된 값도 지웁니다."));

        Full(Section("휴대폰 알림 (텔레그램)"));
        var findChat = new Button { Text = "찾기", AutoSize = true };
        var testSend = new Button { Text = "테스트 메시지 보내기", AutoSize = true };
        var showToken = new CheckBox { Text = "보기", AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        showToken.CheckedChanged += (_, _) => _tgToken.UseSystemPasswordChar = !showToken.Checked;
        findChat.Click += async (_, _) =>
        {
            findChat.Enabled = false;
            var (id, info) = await Telegram.FindChatIdAsync(_tgToken.Text);
            findChat.Enabled = true;
            if (id is not null) _tgChat.Text = id;
            MessageBox.Show(this, info, "Chat ID 찾기", MessageBoxButtons.OK, id is null ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        };
        testSend.Click += async (_, _) =>
        {
            testSend.Enabled = false;
            var r = await Telegram.SendAsync(_tgToken.Text, _tgChat.Text, "✅ 업무메일 알리미 연결 확인\n새 메일이 오면 이 대화로 알려 드립니다.");
            testSend.Enabled = true;
            MessageBox.Show(this, r.Ok ? "보냈습니다. 휴대폰 텔레그램에서 알림이 왔는지 확인하세요." : "보내지 못했습니다.\n" + r.Error,
                "테스트", MessageBoxButtons.OK, r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        };
        var diag = new Button { Text = "연결 진단", AutoSize = true };
        diag.Click += async (_, _) =>
        {
            diag.Enabled = false;
            var text = await Telegram.DiagnoseAsync();
            diag.Enabled = true;
            try { Clipboard.SetText(text); } catch { /* 무시 */ }
            MessageBox.Show(this, text + "\n\n(이 결과는 클립보드에 복사됐습니다. 토큰 등 개인정보는 포함되지 않습니다.)",
                "연결 진단", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        var guide = new LinkLabel { Text = "처음이세요? → 설정 방법 보기 (봇 만들기·토큰·Chat ID)", AutoSize = true, Padding = new Padding(0, 2, 0, 4) };
        guide.LinkClicked += (_, _) => { using var g = new TelegramGuideForm(); g.ShowDialog(this); };
        Full(_tgEnabled);
        Full(guide);
        Row("봇 토큰", Inline(_tgToken, showToken));
        Row("Chat ID", Inline(_tgChat, findChat, testSend, diag));
        Full(_tgStatus);
        _tgDetail.Items.AddRange(new object[] { "메일 수만 (기본)", "보낸 사람까지", "보낸 사람 + 제목" });
        Row("휴대폰 알림 내용", _tgDetail);
        Full(Hint("※ '보낸 사람 + 제목'은 메일 제목이 텔레그램(해외 메신저) 서버를 거칩니다.\n" +
                  "   제목에 업무 내용이 드러날 수 있으니 기관 보안지침을 확인한 뒤 선택하세요."));
        Full(_pcDetail);
        Full(Hint("순서: 봇 만들기 → 토큰 붙여넣기 → 내 봇에서 [시작] → [찾기] → [테스트 메시지 보내기]. 자세한 방법은 위 '설정 방법 보기'."));

        Full(Section("Claude 할 일 정리용 메일 기록"));
        var mlPick = new Button { Text = "폴더 고르기", AutoSize = true };
        mlPick.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = Directory.Exists(_mlDir.Text) ? _mlDir.Text : "", ShowNewFolderButton = true };
            if (d.ShowDialog(this) == DialogResult.OK) _mlDir.Text = d.SelectedPath;
        };
        var mlOpen = new Button { Text = "폴더 열기", AutoSize = true };
        mlOpen.Click += (_, _) =>
        {
            try
            {
                var dir = MlDir();
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        var mlClear = new Button { Text = "기록 모두 지우기", AutoSize = true };
        mlClear.Click += (_, _) =>
        {
            var dir = MlDir();
            if (MessageBox.Show(this, $"이 폴더의 메일 기록(mail-*.jsonl)과 Claude 정리 표시 파일을 지웁니다.\n{dir}", "기록 모두 지우기",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                var n = MailLog.DeleteAll(dir);
                MessageBox.Show(this, $"{n}개 파일을 지웠습니다.", "기록 모두 지우기", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        _mlEnabled.CheckedChanged += (_, _) =>
        {
            if (!_mlEnabled.Checked || _loading) return;
            var ans = MessageBox.Show(this,
                "받은메일함에 새로 온 메일의 보낸 사람·제목·시각·크기를 아래 폴더에 기록합니다.\n" +
                "· 메일을 열지 않고, 본문·첨부·비밀번호·OTP는 기록하지 않습니다.\n" +
                "· 이 프로그램은 기록을 어디로도 보내지 않습니다.\n" +
                "· 다만 Claude가 이 파일을 읽으면 그 내용(보낸 사람·제목)은 Anthropic 서버로 전달되어 처리됩니다.\n" +
                "· 폴더가 OneDrive 등으로 동기화되면 기록이 클라우드에도 올라갑니다.\n\n" +
                "기관 보안 지침을 확인하셨으면 [확인]을 눌러 켜세요.",
                "메일 기록 켜기", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (ans != DialogResult.OK) _mlEnabled.Checked = false;
        };
        Full(_mlEnabled);
        Row("기록 폴더", Inline(_mlDir, mlPick));
        Row("보관 기간", Inline(_mlKeep, Hint("일 (지난 파일은 자동 삭제)")));
        Full(_mlDomain);
        Full(Inline(mlOpen, mlClear));
        Full(Hint("※ Claude에게 \"메일 할 일 정리해줘\"라고 하면 이 폴더의 기록을 읽어 해야 할 일·회신 필요·기한을 정리합니다.\n" +
                  "※ 메일함 수만 세는 '따로 알릴 메일함'(국토부 등)의 메일은 기록되지 않습니다."));

        Full(Section("Gmail 알림 (할 일 정리 채널용)"));
        var gmShow = new CheckBox { Text = "보기", AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        gmShow.CheckedChanged += (_, _) => _gmPw.UseSystemPasswordChar = !gmShow.Checked;
        var gmTest = new Button { Text = "시험 발송", AutoSize = true };
        gmTest.Click += async (_, _) =>
        {
            gmTest.Enabled = false;
            var err = await GmailAlert.SendAsync(_gmAddr.Text, _gmPw.Text, GmailAlert.Tag + " 시험 발송",
                "업무메일 알리미 Gmail 알림 시험입니다. 이 메일이 보이면 설정이 맞습니다.\n이 메일은 업무메일 알리미가 자동으로 보낸 것입니다.\n");
            gmTest.Enabled = true;
            MessageBox.Show(this, err.Length == 0 ? "보냈습니다. Gmail 받은편지함을 확인하세요." : "보내지 못했습니다.\n" + err,
                "Gmail 시험 발송", MessageBoxButtons.OK, err.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        };
        _gmEnabled.CheckedChanged += (_, _) =>
        {
            if (!_gmEnabled.Checked || _loading) return;
            var ans = MessageBox.Show(this,
                "새 업무 메일을 확인할 때마다 보낸 사람 이름·기관 도메인·제목만 담은 메일 한 통을 본인 Gmail로 보냅니다.\n" +
                "· 메일을 열지 않고, 본문·첨부·받는 사람·주소 앞부분·웹메일 링크는 넣지 않습니다.\n" +
                "· 보낸 사람·제목이 Google(Gmail) 서버를 거치고, Claude 채널이 읽을 때 Anthropic 서버로도 전달됩니다.\n\n" +
                "기관 보안 지침을 확인하셨으면 [확인]을 눌러 켜세요.",
                "Gmail 알림 켜기", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (ans != DialogResult.OK) _gmEnabled.Checked = false;
        };
        _gmDetail.Items.AddRange(new object[] { "보낸 사람만", "보낸 사람 + 제목 (기본)" });
        Full(_gmEnabled);
        Row("Gmail 주소", _gmAddr);
        Row("앱 비밀번호", Inline(_gmPw, gmShow, gmTest));
        Row("알림 내용", _gmDetail);
        Row("보낼 시간대", Inline(_gmStart, Hint("시 ~"), _gmEnd, Hint("시"), _gmWeekdays));
        Row("하루 최대", Inline(_gmMax, Hint("통 (이상 동작 방지)")));
        Full(Hint("※ 앱 비밀번호: Google 계정 → 보안 → 2단계 인증을 켠 뒤 '앱 비밀번호'에서 만듭니다(언제든 폐기 가능).\n" +
                  "※ 제목은 [WMN-ALERT]로 시작하고 받는 사람은 본인 주소로 고정됩니다. 시간대 밖에 온 메일은 다음 시간대 첫 확인 때 묶어 보냅니다."));

        Full(Section("실행"));
        Full(_closeToTray);
        Full(_autoStart);

        Full(Section("고급"));
        var findCriteria = new Button { Text = "알림 기준 찾기", AutoSize = true, Enabled = onFindCriteria is not null };
        findCriteria.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); onFindCriteria?.Invoke(); };
        Full(findCriteria);
        Full(Hint("※ 평소에는 쓸 일이 없습니다. 웹메일 화면이 바뀌어 새 메일 알림이 멈췄을 때만, 받은메일함 화면을 띄운 채 눌러\n" +
                  "   화면의 숫자 가운데 '안읽은 메일 수'를 직접 고릅니다. (지금 기준은 아래 '상태'의 새로고침 프레임)"));

        Full(Section("상태"));
        Full(new Label
        {
            AutoSize = true,
            Text = $"마지막 확인: {(s.LastCheckAt is { } c ? c.ToString("yyyy-MM-dd HH:mm") : "-")}  {s.LastStatus}\n" +
                   $"로그인 확인 시각: {(s.LoginAt is { } l ? l.ToString("yyyy-MM-dd HH:mm") : "-")}\n" +
                   $"새로고침 프레임: {(s.RefreshFramePath.Length > 0 ? s.RefreshFramePath + " (" + s.RefreshFrameUrl + ")" : "없음")}\n" +
                   $"설정 파일: {AppSettings.Dir}",
        });

        var ok = new Button { Text = "저장", DialogResult = DialogResult.None, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        ok.Click += (_, _) => SaveAndClose();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 12, 8) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(t);
        KeepValuesOnWheel(t, scroll);
        Controls.Add(scroll);
        Controls.Add(buttons);
        scroll.BringToFront();   // 아래 버튼 줄을 먼저 자리 잡고 나머지를 내용이 채움
        Load += (_, _) =>
        {
            var content = t.GetPreferredSize(Size.Empty);
            content = new Size(content.Width + t.Margin.Horizontal + Padding.Horizontal,
                               content.Height + t.Margin.Vertical + Padding.Vertical + buttons.GetPreferredSize(Size.Empty).Height);
            var work = Screen.FromControl(Owner ?? this).WorkingArea;
            Bounds = WindowPlacement.FitDialog(content, Size - ClientSize, SystemInformation.VerticalScrollBarWidth, work, Owner?.Bounds);
            MinimumSize = new Size(Math.Min(Width, 480), Math.Min(Height, 320));
        };
        AcceptButton = ok;
        CancelButton = cancel;
        LoadValues();
    }

    /// <summary>v0.7.6: 휠로 창을 내리다가 고르기 칸·숫자 칸의 값이 바뀌지 않게, 그 칸 위의 휠도 창 스크롤로 쓴다(펼친 목록은 그대로).</summary>
    private static void KeepValuesOnWheel(Control parent, Panel scroll)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is ComboBox or NumericUpDown)
                c.MouseWheel += (_, e) =>
                {
                    if (c is ComboBox { DroppedDown: true }) return;
                    if (e is HandledMouseEventArgs h) h.Handled = true;
                    scroll.AutoScrollPosition = new Point(0, -scroll.AutoScrollPosition.Y - e.Delta);
                };
            else
                KeepValuesOnWheel(c, scroll);
        }
    }

    private bool _loading;

    private string MlDir() => string.IsNullOrWhiteSpace(_mlDir.Text) ? MailLog.DefaultDir : _mlDir.Text.Trim();

    private static NumericUpDown Num(int min, int max) => new() { Minimum = min, Maximum = max, Width = 60 };

    private static Label Section(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(SystemFonts.MessageBoxFont ?? DefaultFont, FontStyle.Bold),
        Padding = new Padding(0, 10, 0, 2),
    };

    private void LoadValues()
    {
        _loading = true;
        _mlEnabled.Checked = _s.MailLogEnabled;
        _mlDir.Text = _s.MailLogPath;
        _mlKeep.Value = Math.Clamp(_s.MailLogKeepDays, 1, 90);
        _mlDomain.Checked = _s.MailLogAddrDomainOnly;
        _gmEnabled.Checked = _s.GmailAlertEnabled;
        _gmAddr.Text = _s.GmailAddress;
        _gmPw.Text = SecretStore.Unprotect(_s.GmailAppPasswordProtected);
        _gmDetail.SelectedIndex = _s.GmailDetail <= 1 ? 0 : 1;
        _gmStart.Value = Math.Clamp(_s.GmailStartHour, 0, 24);
        _gmEnd.Value = Math.Clamp(_s.GmailEndHour, 0, 24);
        _gmWeekdays.Checked = _s.GmailWeekdaysOnly;
        _gmMax.Value = Math.Clamp(_s.GmailDailyMax, 1, 300);
        _home.Text = _s.HomeUrl;
        _regex.Text = _s.CountRegex;
        _index.Value = Math.Clamp(_s.CountIndex, 0, 50);
        _loginKw.Text = _s.LoginUrlKeyword;
        _folders.Text = string.Join(", ", _s.Folders.Select(f => f.Name));
        _interval.Value = Math.Clamp(_s.IntervalMin, 2, 120);
        _start.Value = Math.Clamp(_s.ActiveStartHour, 0, 24);
        _end.Value = Math.Clamp(_s.ActiveEndHour, 0, 24);
        _maxSession.Value = Math.Clamp(_s.MaxSessionHours, 0, 24);
        _keepAlive.Checked = _s.KeepAliveEnabled;
        _saveLogin.Checked = _s.SaveLogin;
        _preferBio.Checked = _s.PreferBioLogin;
        ShowLoginSaved();
        _keepIdle.Value = Math.Clamp(_s.KeepAliveIdleLimitMin, 1, 60);
        _keepAlways.Checked = _s.KeepAliveAlways;
        _keepIdle.Enabled = !_s.KeepAliveAlways;
        _preventSleep.Checked = _s.PreventSleep;
        _wait.Value = Math.Clamp(_s.RenderWaitSec, 1, 30);
        _missingZero.Checked = _s.MissingAsZero;
        _enabled.Checked = _s.Enabled;
        _closeToTray.Checked = _s.CloseToTray;
        _autoStart.Checked = IsAutoStart();
        _tgEnabled.Checked = _s.TelegramEnabled;
        _tgToken.Text = SecretStore.Unprotect(_s.TelegramTokenProtected);
        _tgChat.Text = _s.TelegramChatId;
        _tgStatus.Checked = _s.TelegramStatusAlerts;
        _tgDetail.SelectedIndex = Math.Clamp(_s.PhoneDetail, 0, 2);
        _pcDetail.Checked = _s.PcDetail;
        _loading = false;
    }

    private void SaveAndClose()
    {
        if (_tgEnabled.Checked && (_tgToken.Text.Trim().Length == 0 || _tgChat.Text.Trim().Length == 0))
        {
            MessageBox.Show(this, "텔레그램 알림을 켜려면 봇 토큰과 Chat ID가 필요합니다.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (_gmEnabled.Checked && (!GmailAlert.LooksLikeGmail(_gmAddr.Text) || _gmPw.Text.Trim().Length == 0))
        {
            MessageBox.Show(this, "Gmail 알림을 켜려면 Gmail 주소(@gmail.com)와 앱 비밀번호가 필요합니다.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!MailAnalyzer.IsValidPattern(_regex.Text, out var err))
        {
            MessageBox.Show(this, "패턴(정규식)이 올바르지 않습니다.\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var home = _home.Text.Trim();
        if (home.Length > 0 && !home.Contains("://")) home = "https://" + home;
        _s.HomeUrl = home;
        if (_s.CountRegex != _regex.Text || _s.CountIndex != (int)_index.Value)
        {
            _s.LastCount = -1;
            if (_regex.Text != _s.CountRegex) { _s.RefreshFramePath = ""; _s.RefreshFrameUrl = ""; }
        }
        _s.CountRegex = _regex.Text;
        _s.CountIndex = (int)_index.Value;
        _s.LoginUrlKeyword = _loginKw.Text.Trim();
        var names = _folders.Text.Split(new[] { ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct().ToList();
        _s.Folders = names.Select(n => _s.Folders.FirstOrDefault(f => f.Name == n) ?? new FolderWatch { Name = n }).ToList();
        _s.IntervalMin = (int)_interval.Value;
        _s.ActiveStartHour = (int)_start.Value;
        _s.ActiveEndHour = (int)_end.Value;
        _s.MaxSessionHours = (int)_maxSession.Value;
        _s.KeepAliveEnabled = _keepAlive.Checked;
        _s.SaveLogin = _saveLogin.Checked;
        _s.PreferBioLogin = _preferBio.Checked;
        if (!_s.SaveLogin) LoginAssist.Clear(_s);
        _s.KeepAliveIdleLimitMin = (int)_keepIdle.Value;
        _s.KeepAliveAlways = _keepAlways.Checked;
        _s.PreventSleep = _preventSleep.Checked;
        _s.RenderWaitSec = (int)_wait.Value;
        _s.MissingAsZero = _missingZero.Checked;
        _s.Enabled = _enabled.Checked;
        _s.CloseToTray = _closeToTray.Checked;
        SetAutoStart(_autoStart.Checked);
        _s.TelegramEnabled = _tgEnabled.Checked;
        _s.TelegramTokenProtected = SecretStore.Protect(_tgToken.Text.Trim());
        _s.TelegramChatId = _tgChat.Text.Trim();
        _s.TelegramStatusAlerts = _tgStatus.Checked;
        _s.PhoneDetail = Math.Max(0, _tgDetail.SelectedIndex);
        _s.PcDetail = _pcDetail.Checked;
        _s.MailLogEnabled = _mlEnabled.Checked;
        var mlDir = MlDir();
        _s.MailLogDir = string.Equals(mlDir, MailLog.DefaultDir, StringComparison.OrdinalIgnoreCase) ? "" : mlDir;
        _s.MailLogKeepDays = (int)_mlKeep.Value;
        _s.MailLogAddrDomainOnly = _mlDomain.Checked;
        _s.GmailAlertEnabled = _gmEnabled.Checked;
        _s.GmailAddress = _gmAddr.Text.Trim();
        _s.GmailAppPasswordProtected = SecretStore.Protect(_gmPw.Text.Replace(" ", "").Trim());
        _s.GmailDetail = _gmDetail.SelectedIndex == 0 ? 1 : 2;
        _s.GmailStartHour = (int)_gmStart.Value;
        _s.GmailEndHour = (int)_gmEnd.Value;
        _s.GmailWeekdaysOnly = _gmWeekdays.Checked;
        _s.GmailDailyMax = (int)_gmMax.Value;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>자동 실행이 켜져 있는데 다른 폴더의 exe(이전 버전)를 가리키면 지금 exe 로 고친다.</summary>
    internal static void RefreshAutoStartPath()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(RunName) is not string v) return;
            var want = $"\"{Environment.ProcessPath}\" --tray";
            if (!string.Equals(v, want, StringComparison.OrdinalIgnoreCase)) k.SetValue(RunName, want);
        }
        catch { /* 무시 */ }
    }

    internal static bool IsAutoStart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string;
    }

    internal static void SetAutoStart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
        else if (k.GetValue(RunName) is not null) k.DeleteValue(RunName);
    }

    private void ShowLoginSaved() =>
        _loginSaved.Text = string.IsNullOrEmpty(_s.LoginProtected) ? "저장된 값 없음" : $"저장됨: {_s.LoginIdHint}";
}
