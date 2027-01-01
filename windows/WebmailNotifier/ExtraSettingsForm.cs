namespace WebmailNotifier;

/// <summary>v0.6.8 설정: 중요 메일 강조·생체인증 진행 알림·세션 끊김 미리 알림.</summary>
public sealed class ExtraSettingsForm : Form
{
    private readonly AppSettings _s;
    private readonly CheckBox _imp = new() { Text = "중요 메일 강조 (PC는 경고 아이콘·'⚠ 중요', 휴대폰은 맨 위에 ⚠️)", AutoSize = true };
    private readonly TextBox _kw = new() { Width = 520, Multiline = true, Height = 48 };
    private readonly CheckBox _popup = new() { Text = "중요 메일이면 닫을 때까지 남는 빨간 알림창 띄우기 (화면 오른쪽 아래)", AutoSize = true };
    private readonly CheckBox _sound = new() { Text = "중요 메일이면 경고음", AutoSize = true };
    private readonly CheckBox _bio = new() { Text = "생체인증 로그인 진행 알림 (휴대폰 인증 대기·실패·시간 초과를 트레이로)", AutoSize = true };
    private readonly NumericUpDown _bioSec = new() { Minimum = 60, Maximum = 600, Increment = 30, Width = 70 };
    private readonly CheckBox _warn = new() { Text = "세션이 끊길 때가 일정하면 10분 전에 미리 알림", AutoSize = true };
    private readonly CheckBox _refresh = new() { Text = "끊길 때가 가까우면·10분 넘게 서버 요청이 없으면 목록 화면만 새로 고침 (로그인 버튼은 누르지 않음)", AutoSize = true };

    public ExtraSettingsForm(AppSettings s, string sessionSummary)
    {
        _s = s;
        Text = "중요 메일 강조·로그인 알림 - 업무메일 알리미";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Label Hint(string t) => new() { Text = t, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(560, 0) };
        Label Sec(string t) => new() { Text = t, AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont ?? DefaultFont, FontStyle.Bold), Padding = new Padding(0, 8, 0, 2) };
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        p.Controls.Add(Sec("중요 메일 (PC 알림과 휴대폰 알림)"));
        p.Controls.Add(_imp);
        p.Controls.Add(Hint("중요 낱말 (쉼표로 구분, 보낸 사람·주소·제목·메일함 이름에 들어 있으면 중요):"));
        p.Controls.Add(_kw);
        var reset = new Button { Text = "기본값으로", AutoSize = true };
        reset.Click += (_, _) => _kw.Text = MailAlert.DefaultKeywords;
        p.Controls.Add(reset);
        p.Controls.Add(_popup);
        p.Controls.Add(_sound);
        p.Controls.Add(Sec("로그인"));
        var bioRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        bioRow.Controls.Add(new Label { Text = "인증 대기 시간 초과로 볼 시간", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        bioRow.Controls.Add(_bioSec);
        bioRow.Controls.Add(new Label { Text = "초", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        p.Controls.Add(_bio);
        p.Controls.Add(bioRow);
        p.Controls.Add(Sec("세션 끊김"));
        p.Controls.Add(_warn);
        p.Controls.Add(_refresh);
        p.Controls.Add(Hint(sessionSummary));
        var ok = new Button { Text = "저장", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Save();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        p.Controls.Add(buttons);
        Controls.Add(p);
        AcceptButton = ok;
        CancelButton = cancel;
        _imp.Checked = s.ImportantEnabled;
        _kw.Text = s.ImportantKeywords;
        _popup.Checked = s.ImportantPopup;
        _sound.Checked = s.ImportantSound;
        _bio.Checked = s.BioLoginAlerts;
        _bioSec.Value = Math.Clamp(s.BioTimeoutSec, 60, 600);
        _warn.Checked = s.SessionWarnEnabled;
        _refresh.Checked = s.SessionRefresh;
    }

    private void Save()
    {
        _s.ImportantEnabled = _imp.Checked;
        _s.ImportantKeywords = string.Join(", ", MailAlert.ParseKeywords(_kw.Text));
        _s.ImportantPopup = _popup.Checked;
        _s.ImportantSound = _sound.Checked;
        _s.BioLoginAlerts = _bio.Checked;
        _s.BioTimeoutSec = (int)_bioSec.Value;
        _s.SessionWarnEnabled = _warn.Checked;
        _s.SessionRefresh = _refresh.Checked;
    }
}
