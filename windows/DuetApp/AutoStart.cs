using Microsoft.Win32;

namespace DuetApp;

/// <summary>윈도우 로그인 때 자동 실행(현재 사용자 Run 키). 자동 실행은 트레이로 조용히 시작.</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DuetApp";

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    public static void Set(bool enable)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable) k.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>exe 를 다른 폴더로 옮겼으면 등록된 경로를 현재 위치로 고친다.</summary>
    public static void RefreshPathIfEnabled()
    {
        try { if (IsEnabled()) Set(true); } catch { /* 무시 */ }
    }
}
