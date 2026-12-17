using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace DuetApp;

internal static class Program
{
    private const string AppId = "KATRI.DuetApp";
    private const string MutexName = "DuetApp.SingleInstance";
    private const string ShowEventName = "DuetApp.ShowWindow";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    private static void Main(string[] args)
    {
        // Claude 데스크톱 앱과 다른 작업표시줄 아이콘으로 묶이도록 고유 ID 를 준다.
        try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch { /* 무시 */ }

        bool trayStart = HasArg(args, "--tray");
        string? capturePath = ArgValue(args, "--capture");

        using var mutex = new Mutex(true, MutexName, out bool firstInstance);
        ApplicationConfiguration.Initialize();

        if (!firstInstance && capturePath == null)
        {
            if (HasArg(args, "--restart"))
            {
                // 화면 엔진 오류로 스스로 다시 시작: 이전 프로세스가 끝나길 기다린다
                bool got;
                try { got = mutex.WaitOne(TimeSpan.FromSeconds(60)); }
                catch (AbandonedMutexException) { got = true; }
                if (!got) return;
            }
            else
            {
                // 이미 실행 중이면 그 창을 앞으로 가져오고 끝낸다(자동 실행 중복이면 조용히 끝냄)
                if (!trayStart)
                    try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { /* 무시 */ }
                return;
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
                "Duet", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes) Shell.Open("https://developer.microsoft.com/microsoft-edge/webview2/");
            return;
        }

        AutoStart.RefreshPathIfEnabled();

        var form = new MainForm(startHidden: trayStart && capturePath == null, capturePath: capturePath);

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
        {
            try { if (form.IsHandleCreated) form.BeginInvoke(form.ShowMain); } catch { /* 종료 중 */ }
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        Application.Run(form);
        wait.Unregister(null);
        GC.KeepAlive(mutex);
    }

    private static bool HasArg(string[] args, string name) =>
        args.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static string? ArgValue(string[] args, string name)
    {
        int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

internal static class Shell
{
    public static void Open(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { /* 무시 */ }
    }
}
