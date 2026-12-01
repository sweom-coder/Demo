using Microsoft.Web.WebView2.Core;

namespace WebmailNotifier;

internal static class Program
{
    private const string MutexName = "WebmailNotifier.SingleInstance";
    private const string ShowEventName = "WebmailNotifier.ShowWindow";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out bool firstInstance);
        if (!firstInstance)
        {
            // 이미 실행 중이면 기존 창을 띄우고 끝낸다
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { /* 무시 */ }
            return;
        }

        ApplicationConfiguration.Initialize();

        try
        {
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            var r = MessageBox.Show(
                "이 PC에 Microsoft Edge WebView2 런타임이 없습니다.\n(윈도우 10/11 대부분은 기본 설치되어 있습니다)\n\n설치 안내 페이지를 열까요?",
                "업무메일 알리미", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes)
                WebViewSetup.OpenInBrowser("https://developer.microsoft.com/microsoft-edge/webview2/");
            return;
        }

        var form = new MainForm(startHidden: args.Contains("--tray", StringComparer.OrdinalIgnoreCase));

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
        {
            if (form.IsHandleCreated) form.BeginInvoke(form.ShowMain);
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        Application.Run(form);
        wait.Unregister(null);
    }
}
