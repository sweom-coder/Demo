namespace WebmailNotifier;

/// <summary>v0.7.2: 텔레그램 휴대폰 알림을 처음 켜는 사람을 위한 단계별 안내 창.</summary>
public sealed class TelegramGuideForm : Form
{
    public const string GuideText =
        "휴대폰 알림(텔레그램) 처음 설정하기 — 5분 정도 걸립니다\r\n" +
        "\r\n" +
        "1. 휴대폰에 텔레그램을 설치하고 가입합니다.\r\n" +
        "\r\n" +
        "2. 봇 만들기\r\n" +
        "   · 텔레그램 맨 위 검색에서 BotFather 를 찾습니다(이름 옆 파란 체크가 있는 공식 계정).\r\n" +
        "   · [시작]을 누르고 /newbot 이라고 보냅니다.\r\n" +
        "   · 봇 이름을 물으면 아무 이름이나 보냅니다. 예) 내 메일 알림\r\n" +
        "   · 봇 아이디를 물으면 영어로, 끝이 bot 으로 끝나게 보냅니다. 예) hong_mail_alarm_bot\r\n" +
        "\r\n" +
        "3. 봇 토큰 붙여넣기\r\n" +
        "   · BotFather 답장에 있는 긴 글자(숫자:영문 꼴, 예 1234567890:AAE...)가 '봇 토큰'입니다.\r\n" +
        "   · 길게 눌러 복사한 뒤, 이 알리미의 [봇 토큰] 칸에 붙여넣습니다.\r\n" +
        "     (휴대폰에서 PC로 옮기기 어려우면 PC용 텔레그램이나 web.telegram.org 에서 복사)\r\n" +
        "   · 토큰은 비밀번호와 같습니다. 다른 사람에게 보내지 마세요.\r\n" +
        "\r\n" +
        "4. 내 봇과 대화 시작하기\r\n" +
        "   · 텔레그램 검색에서 방금 만든 봇 아이디(예: hong_mail_alarm_bot)를 찾아 [시작]을 누릅니다.\r\n" +
        "   · 이걸 해야 봇이 나에게 메시지를 보낼 수 있습니다.\r\n" +
        "\r\n" +
        "5. 알리미에서 [찾기] → Chat ID 칸이 자동으로 채워집니다.\r\n" +
        "\r\n" +
        "6. [테스트 메시지 보내기] → 휴대폰에 '연결 확인' 메시지가 오면 성공입니다.\r\n" +
        "   맨 위 '새 메일이 오면 텔레그램으로도 알림'에 체크하고 [저장]을 누르면 끝.\r\n" +
        "\r\n" +
        "안 될 때\r\n" +
        "   · [찾기]가 못 찾으면: 내 봇에게 아무 말이나 한 번 보내고 다시 [찾기].\r\n" +
        "   · 그래도 안 되면 [연결 진단]을 누르고, 복사된 결과를 담당자에게 보내 주세요\r\n" +
        "     (토큰 같은 개인정보는 들어가지 않습니다).\r\n" +
        "\r\n" +
        "참고: 알림 내용 기본값은 '메일 수만'입니다. 보낸 사람·제목까지 받으려면 기관 보안지침을 확인하세요\r\n" +
        "(텔레그램은 해외 서버를 거칩니다).";

    public TelegramGuideForm()
    {
        Text = "텔레그램 알림 설정 방법";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(720, 620);
        Font = SystemFonts.MessageBoxFont ?? DefaultFont;

        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.None,
            Text = GuideText,
            Font = new Font(Font.FontFamily, Font.Size + 1f),
        };
        var close = new Button { Text = "닫기", AutoSize = true, DialogResult = DialogResult.OK };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        bottom.Controls.Add(close);
        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
        pad.Controls.Add(box);
        Controls.Add(pad);
        Controls.Add(bottom);
        AcceptButton = close;
        CancelButton = close;
        Shown += (_, _) => { box.SelectionStart = 0; box.SelectionLength = 0; close.Focus(); };
    }
}
