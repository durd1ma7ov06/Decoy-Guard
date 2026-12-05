using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DecoyGuard.Application.Audit;
using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Desktop.Services;

public sealed record DocumentOpenApiResponse(
    string Title,
    string Body,
    DocumentClassification Classification,
    string Message);

public sealed record ApiErrorResponse(string Message);

public sealed class ApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private string? _token;

    public ApiClient(string? baseUrl = null)
    {
        var url = baseUrl
                  ?? Environment.GetEnvironmentVariable("DECOYGUARD_API_URL")
                  ?? "http://127.0.0.1:5077";

        _http = new HttpClient
        {
            BaseAddress = new Uri(url),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public HttpClient HttpClient => _http;
    public string? CurrentToken => _token;

    public async Task<bool> IsReadyAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync("/health/ready", ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(LoginResponse? Session, string? Error)> LoginAsync(
        string username,
        string password,
        CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.PostAsJsonAsync(
                "/api/session/login",
                new LoginRequest(username, password),
                JsonOptions,
                ct);

            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions, ct);
                return (null, err?.Message ?? "Kirishda xatolik yuz berdi.");
            }

            var session = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions, ct);
            _token = session?.Token;
            return (session, null);
        }
        catch
        {
            return (null, "API bilan bog‘lanib bo‘lmadi. Server ishlayotganini tekshiring.");
        }
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_token))
        {
            return;
        }

        try
        {
            using var req = CreateAuthorizedRequest(HttpMethod.Post, "/api/session/logout");
            await _http.SendAsync(req, ct);
        }
        catch
        {
            // Ignore network errors on logout
        }
        finally
        {
            _token = null;
        }
    }

    public async Task<IReadOnlyList<DocumentSummary>> GetDocumentsAsync(CancellationToken ct = default)
    {
        using var req = CreateAuthorizedRequest(HttpMethod.Get, "/api/documents");
        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<List<DocumentSummary>>(JsonOptions, ct)
               ?? new List<DocumentSummary>();
    }

    public async Task<(bool Allowed, DocumentOpenApiResponse? Data, string Message)> OpenDocumentAsync(
        Guid documentId,
        CancellationToken ct = default)
    {
        using var req = CreateAuthorizedRequest(HttpMethod.Post, $"/api/documents/{documentId}/open");
        using var resp = await _http.SendAsync(req, ct);

        if (resp.IsSuccessStatusCode)
        {
            var data = await resp.Content.ReadFromJsonAsync<DocumentOpenApiResponse>(JsonOptions, ct);
            return (true, data, data?.Message ?? "Hujjat ochildi.");
        }

        var err = await resp.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions, ct);
        return (false, null, err?.Message ?? "Hujjatni ochish rad etildi.");
    }

    public async Task<PagedResult<AuditEvent>> GetAuditEventsAsync(
        AuditSource? source = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        var query = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        if (source is not null)
        {
            query.Add($"source={source}");
        }
        if (fromUtc is not null)
        {
            query.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToString("O"))}");
        }
        if (toUtc is not null)
        {
            query.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToString("O"))}");
        }

        using var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/audit/events?{string.Join("&", query)}");
        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<PagedResult<AuditEvent>>(JsonOptions, ct)
               ?? new PagedResult<AuditEvent>(Array.Empty<AuditEvent>(), 0, page, pageSize);
    }

    public async Task<PagedResult<AlertListItem>> GetAlertsAsync(
        AlertStatus? status = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        var query = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        if (status is not null)
        {
            query.Add($"status={status}");
        }

        using var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/alerts?{string.Join("&", query)}");
        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<PagedResult<AlertListItem>>(JsonOptions, ct)
               ?? new PagedResult<AlertListItem>(Array.Empty<AlertListItem>(), 0, page, pageSize);
    }

    public async Task<bool> AcknowledgeAlertAsync(Guid alertId, CancellationToken ct = default)
    {
        using var req = CreateAuthorizedRequest(HttpMethod.Post, $"/api/alerts/{alertId}/acknowledge");
        using var resp = await _http.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    private HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(_token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        }
        return req;
    }
}

