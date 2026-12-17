// Proxy chi phia may chu toi Mistral AI Studio cho tro ly cong benh nhan.
// API key chi nam trong cau hinh may chu (PatientAssistant:MistralKey), khong bao gio ra client/log/phan hoi.
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HospitalApi;

// Ket qua mot cuoc goi Mistral: id completion + noi dung text. null nghia la khong kha dung (HTTP 503).
internal sealed record MistralChatResult(string? ResponseId, string? Content);

// Mot turn lich su hoi thoai chi danh cho AnswerModel (chi gom cac turn duoc chap nhan).
internal sealed record PatientAssistantChatTurn(string Role, string Content);

// Hop dong client LLM cua tro ly cong benh nhan.
internal interface IPatientAssistantLlmClient
{
    Task<MistralChatResult?> ClassifyAsync(string wrappedUserMessage, CancellationToken cancellationToken);
    Task<MistralChatResult?> AnswerAsync(string systemPrompt, IReadOnlyList<PatientAssistantChatTurn> priorTurns, string wrappedUserMessage, CancellationToken cancellationToken);
}

// Client Mistral dung IHttpClientFactory ten "MistralPatientAssistant": khong redirect, khong cookie,
// gioi han buffer phan hoi va timeout rieng tung cuoc goi lien ket voi HttpContext.RequestAborted.
internal sealed class MistralPatientAssistantClient(IHttpClientFactory clients, IConfiguration config) : IPatientAssistantLlmClient
{
    private const string DefaultEndpoint = "https://api.mistral.ai/v1/chat/completions";
    private const string DefaultModel = "mistral-small-latest";
    private const long GuardMaxResponseBytes = 16384;
    private const long AnswerMaxResponseBytes = 65536;
    private static readonly TimeSpan GuardTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(30);

    // Endpoint phai la URI tuyet doi https; http loopback chi chap nhan khi cau hinh cho test/dev.
    private readonly Uri endpoint = Endpoint(
        config["PatientAssistant:MistralEndpoint"] is { Length: > 0 } configured ? configured : DefaultEndpoint,
        config.GetValue<bool>("PatientAssistant:AllowLoopback"));

    private static Uri Endpoint(string url, bool allowLoopback)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.Scheme == "https" || allowLoopback && uri.IsLoopback && uri.Scheme == "http"))
            throw new InvalidOperationException("Invalid PatientAssistant:MistralEndpoint URL.");
        return uri;
    }

    private string? ApiKey => config["PatientAssistant:MistralKey"] is { Length: > 0 } key ? key : null;

    private static string Model(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? DefaultModel : configured;

    // Cuoc goi GuardModel: temperature 0, json_object, toi da 80 token, buffer 16 KiB.
    public Task<MistralChatResult?> ClassifyAsync(string wrappedUserMessage, CancellationToken cancellationToken)
    {
        string? key = ApiKey;
        if (key is null) return Task.FromResult<MistralChatResult?>(null);
        var payload = new
        {
            model = Model(config["PatientAssistant:GuardModel"]),
            temperature = 0,
            max_tokens = 80,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = PatientAssistantGuard.GuardSystemPrompt },
                new { role = "user", content = wrappedUserMessage }
            }
        };
        return SendAsync(payload, key, GuardMaxResponseBytes, GuardTimeout, cancellationToken, requireResponseId: false);
    }

    // Cuoc goi AnswerModel: system prompt da render + lich su gioi han + user message dong goi.
    public Task<MistralChatResult?> AnswerAsync(string systemPrompt, IReadOnlyList<PatientAssistantChatTurn> priorTurns, string wrappedUserMessage, CancellationToken cancellationToken)
    {
        string? key = ApiKey;
        if (key is null) return Task.FromResult<MistralChatResult?>(null);
        var messages = new List<object> { new { role = "system", content = systemPrompt } };
        foreach (var turn in priorTurns)
            messages.Add(new { role = turn.Role, content = turn.Content });
        messages.Add(new { role = "user", content = wrappedUserMessage });
        var payload = new
        {
            model = Model(config["PatientAssistant:AnswerModel"]),
            temperature = 0.1,
            max_tokens = 700,
            messages
        };
        return SendAsync(payload, key, AnswerMaxResponseBytes, AnswerTimeout, cancellationToken, requireResponseId: true);
    }

    internal static string? NormalizeResponseId(string? id)
    {
        if (id is not { Length: > 0 and <= 128 }) return null;
        // Accept only opaque completion identifiers.
        // Do not trim provider data or treat arbitrary hyphenated prose as metadata.
        if (id.Length == 32 && id.All(char.IsAsciiHexDigit) ||
            id.Length == 36 && Guid.TryParseExact(id, "D", out _)) return id;
        if (id.StartsWith("chatcmpl-", StringComparison.Ordinal) &&
            id.Length > 9 && id[9..].All(char.IsAsciiLetterOrDigit)) return id;
        return null;
    }

    // Gui mot request chat completion; tra null khi thieu key, loi van chuyen, HTTP khong 2xx, timeout
    // hoac envelope JSON khong hop le (fail-closed phia service thanh 503).
    private async Task<MistralChatResult?> SendAsync(object payload, string apiKey, long maxResponseBytes,
        TimeSpan timeout, CancellationToken cancellationToken, bool requireResponseId)
    {
        using var http = clients.CreateClient("MistralPatientAssistant");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(payload, options: JsonSerializerOptions.Web);
        // Timeout rieng tung cuoc goi, lien ket voi token cua request goc.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!response.IsSuccessStatusCode) return null;
            // Doc body co gioi han dung luong; vuot qua coi nhu envelope khong hop le.
            string body;
            await using (var stream = await response.Content.ReadAsStreamAsync(linked.Token))
            {
                using var limited = new MemoryStream();
                var buffer = new byte[8192];
                long total = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, linked.Token)) > 0)
                {
                    total += read;
                    if (total > maxResponseBytes) return null;
                    await limited.WriteAsync(buffer.AsMemory(0, read), linked.Token);
                }
                body = Encoding.UTF8.GetString(limited.ToArray());
            }
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0
                || choices[0].ValueKind != JsonValueKind.Object
                || !choices[0].TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var contentProp) || contentProp.ValueKind != JsonValueKind.String)
                return null;
            string? content = contentProp.GetString();
            if (string.IsNullOrEmpty(content)) return null;
            string? id = root.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String ? idProp.GetString() : null;
            id = NormalizeResponseId(id);
            if (requireResponseId && id is null) return null;
            return new(id, content);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or OperationCanceledException
            or JsonException or InvalidOperationException or IOException) && !cancellationToken.IsCancellationRequested)
        {
            // Chi nuot loi khi request goc chua huy: timeout/transport/TLS -> 503, khong ghi noi dung.
            return null;
        }
    }
}
