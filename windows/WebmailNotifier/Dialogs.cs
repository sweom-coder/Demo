namespace WebmailNotifier;

public static class Dialogs
{
    public static string? Prompt(IWin32Window owner, string title, string message, string initial)
    {
        using var f = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
        };
        var label = new Label { Text = message, AutoSize = true };
        var box = new TextBox { Text = initial, Width = 460 };
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(label);
        layout.Controls.Add(box);
        layout.Controls.Add(buttons);
        f.Controls.Add(layout);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.Shown += (_, _) => { box.Focus(); box.SelectionStart = box.Text.Length; };
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }

    public static (Candidate candidate, bool useThisUrl)? PickCandidate(IWin32Window owner, List<Candidate> items, string currentUrl)
    {
        using var f = new Form
        {
            Text = "알림 기준 찾기",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
        };
        var label = new Label
        {
            AutoSize = true,
            Text = "화면에서 찾은 숫자입니다. '안읽은 메일 수'에 해당하는 항목을 고르세요.\n" +
                   "(보통 왼쪽 메뉴의 '받은편지함 N' 또는 창 제목의 (N))",
        };
        var list = new ListBox { Width = 520, Height = 220, IntegralHeight = false };
        foreach (var c in items) list.Items.Add($"{c.Label}    →  {c.Count}통");
        list.SelectedIndex = 0;
        var useUrl = new CheckBox
        {
            Text = "지금 보고 있는 화면 주소를 '확인할 주소'로 사용",
            Checked = true,
            AutoSize = true,
        };
        var urlLabel = new Label { Text = currentUrl.Length > 90 ? currentUrl[..90] + "…" : currentUrl, AutoSize = true, ForeColor = SystemColors.GrayText };
        var ok = new Button { Text = "이걸로 설정", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[] { label, list, useUrl, urlLabel, buttons });
        f.Controls.Add(layout);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        list.DoubleClick += (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); };

        if (f.ShowDialog(owner) != DialogResult.OK || list.SelectedIndex < 0) return null;
        return (items[list.SelectedIndex], useUrl.Checked);
    }
}
