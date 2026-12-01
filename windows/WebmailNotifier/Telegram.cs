using System.Net.Http;
using System.Text.Json;

namespace WebmailNotifier;

/// <summary>
/// 텔레그램 봇으로 휴대폰에 알림을 보낸다. 메일 수·메일함 이름만 보내고 보낸 사람·제목·본문은 보내지 않는다.
/// HttpClient 는 윈도우 시스템 프록시 설정을 그대로 따른다.
/// </summary>
public static class Telegram
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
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
            return new SendResult(false, "텔레그램 서버에 연결하지 못했습니다(" + ex.GetType().Name + "). 기관 네트워크에서 차단됐을 수 있습니다.");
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
            return (null, "텔레그램 서버에 연결하지 못했습니다(" + ex.GetType().Name + "). 기관 네트워크에서 차단됐을 수 있습니다.");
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
        (folderHits.Count > 0 ? $"📬 [{string.Join(", ", folderHits)}] 새 메일" : "📬 새 업무메일") + "\n" +
        string.Join(", ", parts) + $"\n받은메일함 안읽음 {inboxUnread}통";
}
