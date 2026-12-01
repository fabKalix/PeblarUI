using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PeblarApp;

/// <summary>Thin client for the Peblar local REST API (http://&lt;ip&gt;/api/wlac/v1).</summary>
public sealed class PeblarClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;

    public PeblarClient(string host, string token)
    {
        host = host.Trim().TrimEnd('/');
        if (!host.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            host = "http://" + host;

        _http = new HttpClient { BaseAddress = new Uri(host + "/api/wlac/v1/"), Timeout = TimeSpan.FromSeconds(8) };
        if (!string.IsNullOrWhiteSpace(token))
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", token.Trim());
    }

    public Task<HealthInfo?> GetHealthAsync(CancellationToken ct = default) => SendAsync<HealthInfo>(HttpMethod.Get, "health", null, ct);
    public Task<SystemInfo?> GetSystemAsync(CancellationToken ct = default) => SendAsync<SystemInfo>(HttpMethod.Get, "system", null, ct);
    public Task<EvInterfaceInfo?> GetEvInterfaceAsync(CancellationToken ct = default) => SendAsync<EvInterfaceInfo>(HttpMethod.Get, "evinterface", null, ct);
    public Task<MeterInfo?> GetMeterAsync(CancellationToken ct = default) => SendAsync<MeterInfo>(HttpMethod.Get, "meter", null, ct);

    /// <summary>PATCH /evinterface. Pass only the fields to change.</summary>
    public async Task SetEvInterfaceAsync(int? chargeCurrentLimitMilliAmp, bool? force1Phase, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object>();
        if (chargeCurrentLimitMilliAmp is { } c) body["ChargeCurrentLimit"] = c;
        if (force1Phase is { } f) body["Force1Phase"] = f;
        await SendAsync<object>(HttpMethod.Patch, "evinterface", body, ct);
    }

    /// <summary>POST /authorization/charge-session using a token or alias from the charger's local list.</summary>
    public Task AuthorizeAsync(string? token, string? name, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object> { ["Method"] = "Rfid" };
        if (!string.IsNullOrWhiteSpace(token)) body["Token"] = token.Trim();
        else if (!string.IsNullOrWhiteSpace(name)) body["Name"] = name.Trim();
        else throw new ArgumentException("Provide an RFID token or a name.");
        return SendAsync<object>(HttpMethod.Post, "authorization/charge-session", body, ct);
    }

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        // The API allows 5 req/s; retry a few times on 429 with backoff.
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, new MediaTypeHeaderValue("application/json"));

            using var resp = await _http.SendAsync(req, ct);

            if (resp.StatusCode == HttpStatusCode.TooManyRequests && attempt < 3)
            {
                await Task.Delay(400 * (attempt + 1), ct);
                continue;
            }

            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new ApiException((int)resp.StatusCode, Describe(resp.StatusCode, text));

            if (string.IsNullOrWhiteSpace(text)) return default;
            try { return JsonSerializer.Deserialize<T>(text, Json); }
            catch (JsonException) { return default; }
        }
    }

    private static string Describe(HttpStatusCode code, string body)
    {
        var detail = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("statusmsg", out var m)) detail = m.GetString() ?? "";
        }
        catch { /* not JSON */ }

        var hint = code switch
        {
            HttpStatusCode.Unauthorized => "Unauthorized - check the API token.",
            HttpStatusCode.Forbidden => "Forbidden - the API may be in ReadOnly mode, or the request is not allowed.",
            HttpStatusCode.BadRequest => "Bad request.",
            HttpStatusCode.TooManyRequests => "Rate limited by the charger (max 5 requests/second).",
            _ => code.ToString()
        };
        return string.IsNullOrEmpty(detail) ? $"{(int)code}: {hint}" : $"{(int)code}: {hint} ({detail})";
    }

    public void Dispose() => _http.Dispose();
}
