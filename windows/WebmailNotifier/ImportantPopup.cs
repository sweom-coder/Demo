namespace WebmailNotifier;

/// <summary>
/// 중요 메일 알림창(v0.6.8). 화면 오른쪽 아래에 색 있는 작은 창으로 떠서 닫을 때까지 남는다(윈도우 알림은 몇 초 뒤 사라지므로).
/// 포커스를 빼앗지 않는다. 내용은 PC 안에서만.
/// </summary>
public sealed class ImportantPopup : Form
{
    private readonly Label _body = new() { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8), Font = new Font("맑은 고딕", 10f) };
    private readonly Label _head = new()
    {
        Dock = DockStyle.Top, Height = 32, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
        Font = new Font("맑은 고딕", 10.5f, FontStyle.Bold), ForeColor = Color.White, BackColor = Color.FromArgb(196, 43, 28),
    };
    private readonly List<string> _lines = new();

    public ImportantPopup(Action open)
    {
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        Text = "업무메일 알리미 - 중요 메일";
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(460, 220);
        BackColor = Color.FromArgb(255, 244, 240);
        var openBtn = new Button { Text = "웹메일 열기", AutoSize = true };
        openBtn.Click += (_, _) => { open(); Close(); };
        var closeBtn = new Button { Text = "닫기", AutoSize = true };
        closeBtn.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.Add(closeBtn);
        buttons.Controls.Add(openBtn);
        Controls.Add(_body);
        Controls.Add(_head);
        Controls.Add(buttons);
        _body.Click += (_, _) => { open(); Close(); };
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>새 중요 메일을 더한다(위에 최신, 최대 8줄).</summary>
    public void AddLines(string title, IEnumerable<string> lines)
    {
        _head.Text = "⚠ " + title;
        _lines.InsertRange(0, lines.Select(l => $"{DateTime.Now:HH:mm} {l}"));
        if (_lines.Count > 8) _lines.RemoveRange(8, _lines.Count - 8);
        _body.Text = string.Join("\n", _lines);
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
    }
}
