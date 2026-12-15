using Microsoft.Web.WebView2.Core;

namespace WebmailNotifier;

internal static class Program
{
    private const string MutexName = "WebmailNotifier.SingleInstance";
    private const string ShowEventName = "WebmailNotifier.ShowWindow";
    private const string ExitEventName = "WebmailNotifier.ExitForUpgrade";

    [STAThread]
    private static void Main(string[] args)
    {
        bool trayStart = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        using var mutex = new Mutex(true, MutexName, out bool firstInstance);
        ApplicationConfiguration.Initialize();
        if (!firstInstance)
        {
            if (args.Contains("--restart", StringComparer.OrdinalIgnoreCase))
            {
                // 엔진 오류로 스스로 다시 시작하는 경우: 이전 프로세스가 끝나길 기다린다
                bool got;
                try { got = mutex.WaitOne(TimeSpan.FromSeconds(60)); }
                catch (AbandonedMutexException) { got = true; }
                if (!got) return;
            }
            else if (trayStart) return; // 자동 실행 중복이면 조용히 끝냄
            else
            {
            var r = MessageBox.Show(
                $"업무메일 알리미가 이미 실행 중입니다.\n\n" +
                $"[예]  실행 중인 것을 종료하고 이 버전(v{AppSettings.CurrentVersion})으로 다시 시작 — 버전업할 때\n" +
                "[아니요]  실행 중인 창 열기\n\n설정·봇 토큰은 그대로 유지됩니다.",
                "업무메일 알리미", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.No)
            {
                try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { /* 무시 */ }
                return;
            }
            if (r != DialogResult.Yes) return;

            try { using var ex = EventWaitHandle.OpenExisting(ExitEventName); ex.Set(); } catch { /* 무시 */ }
            bool acquired;
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                MessageBox.Show("이전 버전이 종료되지 않았습니다. 트레이 아이콘 우클릭 → 종료 후 다시 실행해 주세요.",
                    "업무메일 알리미", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            }
        }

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

        var form = new MainForm(startHidden: trayStart);

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
        {
            if (form.IsHandleCreated) form.BeginInvoke(form.ShowMain);
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exitEvent, (_, _) =>
        {
            if (form.IsHandleCreated) form.BeginInvoke(form.ExitForUpgrade);
        }, null, Timeout.Infinite, executeOnlyOnce: true);

        Application.Run(form);
        exitWait.Unregister(null);
        wait.Unregister(null);
    }
}
