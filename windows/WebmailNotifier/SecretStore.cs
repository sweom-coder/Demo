using System.Security.Cryptography;
using System.Text;

namespace WebmailNotifier;

/// <summary>텔레그램 봇 토큰 같은 비밀값을 윈도우 사용자 계정 기준(DPAPI)으로 암호화해 보관.</summary>
public static class SecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WebmailNotifier.v1");

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    public static string Unprotect(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return ""; // 다른 PC·계정으로 옮긴 설정이면 복호화 불가 → 다시 입력
        }
    }
}
