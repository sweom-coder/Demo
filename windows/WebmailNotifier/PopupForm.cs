using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebmailNotifier;

/// <summary>웹메일이 window.open 으로 여는 팝업(메일 쓰기, 주소록 등)을 담는 창.</summary>
public sealed class PopupForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CoreWebView2Environment _env;
    private readonly string _homeUrl;
    private readonly EventHandler<CoreWebView2NewWindowRequestedEventArgs> _onNewWindow;

    public CoreWebView2 Core => _web.CoreWebView2;

    public PopupForm(CoreWebView2Environment env, string homeUrl, CoreWebView2WindowFeatures features,
        EventHandler<CoreWebView2NewWindowRequestedEventArgs> onNewWindow)
    {
        _env = env;
        _homeUrl = homeUrl;
        _onNewWindow = onNewWindow;
        Text = "업무메일";
        Icon = Icons.Create(size: 32);
        StartPosition = FormStartPosition.CenterParent;
        Size = features.HasSize
            ? new Size((int)Math.Max(400, features.Width) + 16, (int)Math.Max(300, features.Height) + 39)
            : new Size(1000, 800);
        Controls.Add(_web);
    }

    public async Task ReadyAsync()
    {
        await _web.EnsureCoreWebView2Async(_env);
        var core = _web.CoreWebView2;
        WebViewSetup.ApplySettings(core);
        core.WindowCloseRequested += (_, _) => Close();
        core.DocumentTitleChanged += (_, _) => Text = core.DocumentTitle;
        core.NewWindowRequested += _onNewWindow;
        core.NavigationStarting += (_, e) =>
        {
            if (e.IsUserInitiated && WebViewSetup.IsExternal(e.Uri, _homeUrl))
            {
                e.Cancel = true;
                WebViewSetup.OpenInBrowser(e.Uri);
            }
        };
    }
}
