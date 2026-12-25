using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebmailNotifier;

/// <summary>
/// 팀 배포본 업데이트(v0.7.0). 비공개 배포 저장소의 최신 릴리스에서 latest.json·latest.json.sig·exe 를 받는다.
/// - 배포 저장소 읽기 토큰은 비공개 저장소에서 빌드할 때만 exe 에 들어간다(AssemblyMetadata "UpdateToken"). 공개 빌드에는 없다.
/// - latest.json 은 배포 담당자 PC에만 있는 열쇠로 서명(ECDSA P-256, SHA-256, r||s)하고, 앱은 아래 공개키로만 확인한다.
///   서명이 맞지 않거나, 받은 exe 의 크기·SHA-256 이 latest.json 과 다르면 설치하지 않는다.
/// </summary>
public static class Updater
{
    public const string Owner = "sweom-coder", Repo = "mail-notifier-releases";
    public const string ManifestName = "latest.json", SignatureName = "latest.json.sig";
    // 배포 서명 공개키(’26.12.19 생성, 개인키는 배포 담당자 PC의 DPAPI 파일에만 있음)
    public const string PublicKeyX = "a2c43feaf5b5759ef25953e5914813a14c00a5931e08d1fc0a718024231bfb87";
    public const string PublicKeyY = "eb79a5c46888edc390802b9cb469b49b88a8ce5c5d4ac8727fc5b5c66dfe6b9e";
    public const long MaxExeBytes = 300L * 1024 * 1024;

    public sealed record Manifest(int V, string Version, string File, string Sha256, long Size, string Notes, string Date);

    /// <summary>배포본에 들어 있는 저장소 읽기 토큰. 공개 빌드(토큰 없음)면 null.</summary>
    public static string? Token =>
        typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateToken")?.Value is { Length: > 0 } t ? t : null;

    public static bool VerifySignature(byte[] data, string? signatureBase64, string x = PublicKeyX, string y = PublicKeyY)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(signatureBase64)) return false;
            var sig = Convert.FromBase64String(signatureBase64.Trim());
            if (sig.Length != 64) return false;
            using var ec = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = Convert.FromHexString(x), Y = Convert.FromHexString(y) },
            });
            return ec.VerifyData(data, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch { return false; }
    }

    private static readonly Regex SafeFile = new(@"^WebmailNotifier-\d+(\.\d+){1,3}\.exe$", RegexOptions.IgnoreCase);
    private static readonly Regex Hex64 = new("^[0-9a-f]{64}$");

    /// <summary>latest.json 해석. 필수 값이 없거나 이상하면 null.</summary>
    public static Manifest? ParseManifest(byte[] json)
    {
        try
        {
            var m = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (m is null || m.V != 1 || !Version.TryParse(m.Version, out _)) return null;
            if (!SafeFile.IsMatch(m.File ?? "") || !Hex64.IsMatch(m.Sha256 ?? "")) return null;
            if (m.Size <= 0 || m.Size > MaxExeBytes) return null;
            return m with { Notes = m.Notes ?? "", Date = m.Date ?? "" };
        }
        catch { return null; }
    }

    public static bool IsNewer(string candidate, string current) =>
        Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && Norm(a) > Norm(b);

    private static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public static bool CheckFile(byte[] bytes, Manifest m) =>
        bytes.LongLength == m.Size && Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == m.Sha256;

    // ───────── 네트워크 ─────────

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var h = new HttpClientHandler
        {
            UseProxy = true,
            DefaultProxyCredentials = System.Net.CredentialCache.DefaultCredentials,
            // 윈도우 기본 검증, 최상위 인증서를 몰라서만 실패하면 내장 공인 CA 목록으로 재검증(텔레그램과 같음)
            ServerCertificateCustomValidationCallback = (_, cert, chain, errors) =>
                errors == System.Net.Security.SslPolicyErrors.None ||
                (errors == System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors && cert is not null
                 && RootTrust.ValidateWithBundledRoots(cert, chain)),
        };
        var c = new HttpClient(h) { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WebmailNotifier-Updater/1");
        return c;
    }

    public sealed record Release(Manifest Manifest, string ExeAssetUrl);

    /// <summary>최신 릴리스를 확인한다. 서명까지 맞아야 Release 를 돌려준다. 실패하면 까닭을 예외로.</summary>
    public static async Task<Release> FetchLatestAsync(string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException("배포된 버전이 아직 없거나, 이 실행파일의 업데이트 열쇠가 만료됐습니다.");
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new InvalidOperationException("업데이트 열쇠가 만료됐습니다. 배포 담당자에게 새 버전 exe를 받아 주세요.");
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(ct));
        var assets = doc.RootElement.GetProperty("assets").EnumerateArray()
            .ToDictionary(a => a.GetProperty("name").GetString() ?? "", a => a.GetProperty("url").GetString() ?? "");
        if (!assets.TryGetValue(ManifestName, out var mUrl) || !assets.TryGetValue(SignatureName, out var sUrl))
            throw new InvalidOperationException("배포 파일(latest.json·서명)이 없습니다.");
        var mBytes = await DownloadAssetAsync(mUrl, token, 1024 * 1024, ct);
        var sig = Encoding.ASCII.GetString(await DownloadAssetAsync(sUrl, token, 4096, ct));
        if (!VerifySignature(mBytes, sig)) throw new InvalidOperationException("배포 파일의 서명이 맞지 않아 쓰지 않았습니다.");
        var m = ParseManifest(mBytes) ?? throw new InvalidOperationException("배포 파일(latest.json)을 읽지 못했습니다.");
        if (!assets.TryGetValue(m.File, out var exeUrl)) throw new InvalidOperationException($"배포 파일 {m.File}이 없습니다.");
        return new Release(m, exeUrl);
    }

    /// <summary>새 exe 를 받아 크기·SHA-256 을 확인한 뒤 dir 에 저장하고 경로를 돌려준다(같은 파일이 이미 있으면 그대로 씀).</summary>
    public static async Task<string> DownloadExeAsync(Release r, string token, string dir, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, r.Manifest.File);
        if (File.Exists(path) && CheckFile(await File.ReadAllBytesAsync(path, ct), r.Manifest)) return path;
        var bytes = await DownloadAssetAsync(r.ExeAssetUrl, token, MaxExeBytes, ct);
        if (!CheckFile(bytes, r.Manifest)) throw new InvalidOperationException("받은 파일의 크기·해시가 배포 정보와 달라 설치하지 않았습니다.");
        var tmp = path + ".part";
        await File.WriteAllBytesAsync(tmp, bytes, ct);
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    private static async Task<byte[]> DownloadAssetAsync(string url, string token, long max, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.ParseAdd("application/octet-stream");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);   // 다른 호스트로 넘어갈 때는 HttpClient 가 빼고 보냄
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > max) throw new InvalidOperationException("배포 파일이 너무 큽니다.");
        await using var s = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidOperationException("배포 파일이 너무 큽니다.");
        }
        return ms.ToArray();
    }
}
