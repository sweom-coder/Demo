using System.Reflection;
using System.Security.Cryptography.X509Certificates;

namespace WebmailNotifier;

/// <summary>
/// 윈도우에 공인 최상위 인증서가 빠져 있어(자동 루트 갱신 꺼짐 등) 검증이 UntrustedRoot 로만 실패할 때,
/// 앱에 내장한 Mozilla 공인 CA 목록으로 다시 검증한다. 사설·보안장비 인증서는 목록에 없으므로 계속 거부된다.
/// 주소 불일치·만료 등 다른 오류는 이 경로로 오지 않는다(호출 측에서 체인 오류만 넘김).
/// </summary>
public static class RootTrust
{
    private static readonly Lazy<X509Certificate2Collection> Bundled = new(LoadBundled);

    private static X509Certificate2Collection LoadBundled()
    {
        var col = new X509Certificate2Collection();
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("mozilla-roots.pem", StringComparison.Ordinal));
            if (name is null) return col;
            using var s = asm.GetManifestResourceStream(name)!;
            using var r = new StreamReader(s);
            col.ImportFromPem(r.ReadToEnd());
        }
        catch { /* 목록을 못 읽으면 재검증하지 않음(=거부) */ }
        return col;
    }

    public static int BundledCount => Bundled.Value.Count;

    public static bool ValidateWithBundledRoots(X509Certificate2 leaf, X509Chain? systemChain) =>
        ValidateWithRoots(leaf,
            systemChain?.ChainElements.Cast<X509ChainElement>().Select(e => e.Certificate).Skip(1) ?? Enumerable.Empty<X509Certificate2>(),
            Bundled.Value);

    /// <summary>지정한 최상위 목록만 신뢰해 체인을 만든다(테스트 가능하도록 분리).</summary>
    public static bool ValidateWithRoots(X509Certificate2 leaf, IEnumerable<X509Certificate2> intermediates, X509Certificate2Collection roots)
    {
        if (roots.Count == 0) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        foreach (var c in intermediates) chain.ChainPolicy.ExtraStore.Add(c);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // HttpClient 기본과 동일
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        // 서버 인증용 인증서인지(EKU) 확인
        chain.ChainPolicy.ApplicationPolicy.Add(new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.1"));
        return chain.Build(leaf);
    }
}
