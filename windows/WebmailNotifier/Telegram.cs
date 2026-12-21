using System.Net.Http;
using System.Text.Json;

namespace WebmailNotifier;

/// <summary>
/// 텔레그램 봇으로 휴대폰에 알림을 보낸다. 메일 수·메일함 이름만 보내고 보낸 사람·제목·본문은 보내지 않는다.
/// HttpClient 는 윈도우 시스템 프록시 설정을 그대로 따른다.
/// </summary>
public static class Telegram
{
    // 기관 프록시가 윈도우 로그인 인증(NTLM/Kerberos)을 요구하는 경우를 위해 기본 자격 증명을 프록시에 전달
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        UseProxy = true,
        DefaultProxyCredentials = System.Net.CredentialCache.DefaultCredentials,
        // 검증은 윈도우 기본 그대로(오류가 있으면 거부). 진단용으로 받은 인증서 정보만 기록한다.
        ServerCertificateCustomValidationCallback = (req, cert, chain, errors) =>
        {
            try
            {
                var root = chain is { ChainElements.Count: > 0 } ? chain.ChainElements[chain.ChainElements.Count - 1].Certificate : null;
                _lastCert = $"인증서 {cert?.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false)}" +
                            $" / 발급자 {cert?.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, true)}" +
                            (root is null ? "" : $" / 최상위 {root.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false)}") +
                            (errors == System.Net.Security.SslPolicyErrors.None ? " (정상)" : $" (오류: {errors})");
            }
            catch { /* 진단 정보만 */ }
            if (errors == System.Net.Security.SslPolicyErrors.None) return true;
            // 최상위 인증서를 몰라서(체인 오류)만 실패한 경우 → 내장 Mozilla 공인 CA 목록으로 재검증
            if (errors == System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors && cert is not null
                && RootTrust.ValidateWithBundledRoots(cert, chain))
            {
                _lastCert += " → 내장 공인 CA 목록으로 재검증 통과";
                return true;
            }
            return false;
        },
    })
    { Timeout = TimeSpan.FromSeconds(15) };

    private static volatile string _lastCert = "";

    /// <summary>
    /// 외부 연결 진단: 텔레그램·카카오·구글(비교용)에 접속해 보고, 받은 인증서의 발급자를 보여준다.
    /// 토큰 등 개인정보는 보내지 않는다.
    /// </summary>
    public static async Task<string> DiagnoseAsync()
    {
        var targets = new[]
        {
            ("텔레그램 봇 서버", "https://api.telegram.org/"),
            ("카카오 API 서버", "https://kapi.kakao.com/"),
            ("구글 (비교용)", "https://www.google.com/generate_204"),
        };
        var lines = new List<string>();
        foreach (var (name, url) in targets)
        {
            _lastCert = "";
            try
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                lines.Add($"✔ {name}: 연결됨 (HTTP {(int)resp.StatusCode})\n    {_lastCert}");
            }
            catch (Exception ex)
            {
                var msg = (ex.InnerException?.Message ?? ex.Message);
                if (msg.Length > 120) msg = msg[..120] + "…";
                lines.Add($"✖ {name}: {msg}\n    {(_lastCert.Length > 0 ? _lastCert : "(인증서 정보 없음)")}");
            }
        }
        return string.Join("\n\n", lines);
    }

    /// <summary>연결 실패 원인을 사람이 알아볼 수 있게(프록시 인증·차단·DNS·시간초과·인증서).</summary>
    public static string DescribeFailure(Exception ex)
    {
        var all = ex.Message + " " + ex.InnerException?.Message + " " + ex.InnerException?.InnerException?.Message;
        string hint =
            all.Contains("407") ? "기관 프록시 인증이 필요합니다(407)." :
            all.Contains("403") ? "기관 프록시가 이 사이트를 차단했습니다(403)." :
            ex is TaskCanceledException ? "응답이 없습니다(15초 초과). 방화벽에서 차단됐을 가능성이 큽니다." :
            all.Contains("No such host", StringComparison.OrdinalIgnoreCase) || all.Contains("알려진 호스트") ? "api.telegram.org 주소를 찾지 못했습니다(DNS 차단)." :
            all.Contains("SSL", StringComparison.OrdinalIgnoreCase) || all.Contains("certificate", StringComparison.OrdinalIgnoreCase) ? "보안 연결(인증서) 단계에서 실패했습니다." :
            all.Contains("refused", StringComparison.OrdinalIgnoreCase) || all.Contains("거부") ? "연결이 거부됐습니다(방화벽)." :
            "기관 네트워크에서 차단됐을 수 있습니다.";
        var detail = all.Trim();
        if (detail.Length > 200) detail = detail[..200] + "…";
        var cert = _lastCert.Length > 0 ? "\n[받은 인증서] " + _lastCert : "";
        return $"텔레그램 서버에 연결하지 못했습니다. {hint}\n\n[상세] {ex.GetType().Name}: {detail}{cert}";
    }
    private const string Api = "https://api.telegram.org/bot";

    public sealed record SendResult(bool Ok, string Error);

    public static async Task<SendResult> SendAsync(string token, string chatId, string text)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            return new SendResult(false, "봇 토큰 또는 Chat ID가 비어 있습니다.");
        try
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["chat_id"] = chatId.Trim(),
                ["text"] = text,
                ["disable_web_page_preview"] = "true",
            });
            using var resp = await Http.PostAsync($"{Api}{token.Trim()}/sendMessage", body);
            var json = await resp.Content.ReadAsStringAsync();
            return ParseOk(json);
        }
        catch (Exception ex)
        {
            return new SendResult(false, DescribeFailure(ex));
        }
    }

    /// <summary>봇에게 마지막으로 말을 건 대화의 Chat ID 를 찾는다(사용자가 봇에게 /start 를 보낸 뒤 호출).</summary>
    public static async Task<(string? chatId, string info)> FindChatIdAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return (null, "봇 토큰을 먼저 입력하세요.");
        try
        {
            var json = await Http.GetStringAsync($"{Api}{token.Trim()}/getUpdates");
            return ParseChatIdFromUpdates(json);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized ||
                                              ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return (null, "봇 토큰이 올바르지 않습니다.");
        }
        catch (Exception ex)
        {
            return (null, DescribeFailure(ex));
        }
    }

    // ── 순수 로직 (단위 테스트 대상) ──

    public static SendResult ParseOk(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True) return new SendResult(true, "");
            var desc = r.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            if (desc.Contains("chat not found", StringComparison.OrdinalIgnoreCase))
                desc = "Chat ID를 찾을 수 없습니다. 휴대폰에서 봇에게 먼저 /start 를 보냈는지 확인하세요.";
            else if (desc.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase))
                desc = "봇 토큰이 올바르지 않습니다.";
            return new SendResult(false, desc.Length > 0 ? desc : "알 수 없는 오류");
        }
        catch (JsonException)
        {
            return new SendResult(false, "텔레그램 응답을 해석하지 못했습니다.");
        }
    }

    public static (string? chatId, string info) ParseChatIdFromUpdates(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            return (null, "봇 토큰이 올바르지 않습니다.");
        if (!root.TryGetProperty("result", out var result) || result.GetArrayLength() == 0)
            return (null, "아직 받은 메시지가 없습니다. 휴대폰 텔레그램에서 만든 봇을 찾아 [시작]을 누르거나 아무 말이나 보낸 뒤 다시 누르세요.");

        // 가장 최근 메시지의 개인 대화(private chat)
        foreach (var upd in result.EnumerateArray().Reverse())
        {
            if (!upd.TryGetProperty("message", out var msg) && !upd.TryGetProperty("edited_message", out msg)) continue;
            if (!msg.TryGetProperty("chat", out var chat)) continue;
            var type = chat.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type != "private") continue;
            var id = chat.GetProperty("id").GetRawText();
            var name = chat.TryGetProperty("first_name", out var fn) ? fn.GetString() : "";
            return (id, $"찾았습니다: {name} (Chat ID {id})");
        }
        return (null, "개인 대화를 찾지 못했습니다. 봇과의 1:1 대화에서 메시지를 보낸 뒤 다시 누르세요.");
    }

    public static string NewMailMessage(IReadOnlyList<string> folderHits, IReadOnlyList<string> parts, int inboxUnread) =>
        NewMailMessage(folderHits, parts, inboxUnread, Array.Empty<MailRow>(), 0);

    /// <summary>
    /// detail: 0 = 메일 수만, 1 = 보낸 사람(이름)까지, 2 = 보낸 사람 + 제목.
    /// missing: 보낸 사람·제목을 읽지 못한 메일 수(detail 1·2일 때만 한 줄로 알림), missingWhy: 그 까닭.
    /// </summary>
    public static string NewMailMessage(IReadOnlyList<string> folderHits, IReadOnlyList<string> parts, int inboxUnread,
        IReadOnlyList<MailRow> mails, int detail, int missing = 0, string? missingWhy = null)
    {
        var lines = new List<string>
        {
            folderHits.Count > 0 ? $"📬 [{string.Join(", ", folderHits)}] 새 메일" : "📬 새 업무메일",
        };
        if (detail > 0 && mails.Count > 0)
        {
            foreach (var m in mails)
                lines.Add(detail >= 2
                    ? $"• {MailList.NameOnly(m.Sender)}\n   {MailList.Short(m.Subject, 80)}"
                    : $"• {MailList.NameOnly(m.Sender)}");
            lines.Add(string.Join(", ", parts));   // v0.7.4: 받은메일함만이어도 몇 통인지 함께
        }
        else
        {
            lines.Add(string.Join(", ", parts));
        }
        if (detail > 0 && missing > 0)
            lines.Add($"({(mails.Count > 0 ? "그 밖 " : "")}{missing}통은 보낸 사람·제목을 읽지 못함" +
                      (string.IsNullOrEmpty(missingWhy) ? ")" : $": {missingWhy})"));
        lines.Add($"받은메일함 안읽음 {inboxUnread}통");
        return string.Join("\n", lines);
    }
}
