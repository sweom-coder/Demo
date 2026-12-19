namespace WebmailNotifier;

/// <summary>[지금 확인] 점검 결과 창(v0.6.8). 캡처 한 장으로 진단할 수 있게 한 화면에 모은다. 외부로 보내지 않는다.</summary>
public sealed class DiagForm : Form
{
    private readonly TextBox _box = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
        Font = new Font("맑은 고딕", 9.5f), BackColor = SystemColors.Window,
    };
    private readonly CheckBox _mask = new() { Text = "보낸 사람·제목 가리기 (캡처용)", AutoSize = true, Checked = true, Padding = new Padding(0, 6, 12, 0) };
    private DiagReport.Data _data;

    public DiagForm(DiagReport.Data data, bool ok, Func<Task<List<DiagReport.FolderLine>>>? testFolders, Action showLog)
    {
        _data = data;
        Text = $"점검 결과 - 업무메일 알리미 v{data.Version}";
        Size = new Size(900, 700);
        StartPosition = FormStartPosition.CenterParent;
        Icon = Icons.Create(warn: !ok, size: 32);
        var head = new Label
        {
            Dock = DockStyle.Top, Height = 34, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
            Font = new Font("맑은 고딕", 11f, FontStyle.Bold), ForeColor = Color.White,
            BackColor = ok ? Color.FromArgb(31, 78, 121) : Color.FromArgb(200, 110, 0),
            Text = (ok ? "✔ " : "⚠ ") + data.Status,
        };
        var copy = new Button { Text = "복사", AutoSize = true };
        copy.Click += (_, _) => { try { Clipboard.SetText(_box.Text); copy.Text = "복사됨"; } catch { /* 무시 */ } };
        var log = new Button { Text = "끊김 기록 보기", AutoSize = true };
        log.Click += (_, _) => showLog();
        var close = new Button { Text = "닫기", AutoSize = true, DialogResult = DialogResult.OK };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(6) };
        buttons.Controls.Add(_mask);
        if (testFolders is not null)
        {
            var test = new Button { Text = "감시 메일함 목록 읽기 시험", AutoSize = true };
            test.Click += async (_, _) =>
            {
                test.Enabled = false;
                test.Text = "읽는 중… (메일함 이름을 눌렀다가 받은메일함으로 돌아옵니다)";
                try { _data.Folders = await testFolders(); Render(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
                test.Text = "감시 메일함 목록 읽기 시험";
                test.Enabled = true;
            };
            buttons.Controls.Add(test);
        }
        buttons.Controls.Add(copy);
        buttons.Controls.Add(log);
        buttons.Controls.Add(close);
        Controls.Add(_box);
        Controls.Add(head);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
        _mask.CheckedChanged += (_, _) => Render();
        Render();
    }

    private void Render()
    {
        _box.Text = DiagReport.Build(_data, _mask.Checked).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
        _box.SelectionStart = 0;
        _box.SelectionLength = 0;
    }
}
