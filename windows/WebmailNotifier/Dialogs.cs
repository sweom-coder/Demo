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

    public static Candidate? PickCandidate(IWin32Window owner, List<Candidate> items)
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
                   "(보통 메뉴의 '받은편지함 N' 또는 창 제목의 (N))\n" +
                   "고른 숫자가 들어 있는 프레임만 주기적으로 새로고침합니다. 웹메일 전체 화면은 그대로 둡니다.",
        };
        var list = new ListBox { Width = 640, Height = 240, IntegralHeight = false, HorizontalScrollbar = true };
        foreach (var c in items) list.Items.Add($"{c.Count}통  ←  {c.Label}");
        list.SelectedIndex = 0;
        var ok = new Button { Text = "이걸로 설정", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[] { label, list, buttons });
        f.Controls.Add(layout);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        list.DoubleClick += (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); };

        if (f.ShowDialog(owner) != DialogResult.OK || list.SelectedIndex < 0) return null;
        return items[list.SelectedIndex];
    }

    /// <summary>메일함 목록을 체크박스로 보여주고 알림 받을 메일함을 고르게 한다. 취소하면 null.</summary>
    public static List<string>? PickFolders(IWin32Window owner, List<(string Name, int Count)> folders, ICollection<string> selected)
    {
        using var f = new Form
        {
            Text = "메일함 고르기",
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
            Text = "웹메일 왼쪽 메일함 목록입니다. 새 메일이 오면 알림을 받을 메일함을 체크하세요.\n" +
                   "(괄호 안은 지금 안읽은 메일 수. 체크한 메일함의 숫자가 늘면 PC·휴대폰으로 알립니다)\n" +
                   "스팸메일함·휴지통·보낸메일함은 빼 두는 것을 권장합니다. [추천대로]를 누르면 그렇게 체크됩니다.",
        };
        var list = new CheckedListBox { Width = 460, Height = 360, CheckOnClick = true, IntegralHeight = false };
        foreach (var (name, count) in folders)
            list.Items.Add($"{name}  ({count})", selected.Contains(name));
        var all = new Button { Text = "모두 해제", AutoSize = true };
        all.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
        var rec = new Button { Text = "추천대로", AutoSize = true };
        rec.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, !AppSettings.IsSkipByDefault(folders[i].Name)); };
        var ok = new Button { Text = "저장", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(all);
        buttons.Controls.Add(rec);
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[] { label, list, buttons });
        f.Controls.Add(layout);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return list.CheckedIndices.Cast<int>().Select(i => folders[i].Name).ToList();
    }
}
