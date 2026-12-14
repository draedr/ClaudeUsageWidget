using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ClaudeUsageWidget;

/// <summary>
/// Handles reading the stored Claude Code OAuth token, refreshing it when near expiry,
/// and rotating the stored refresh token atomically (they are single-use).
/// </summary>
public sealed class ClaudeAuthService : IDisposable
{
    // Claude Code's public OAuth client id.
    private const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";
    // Refresh this many ms before actual expiry.
    private const long RefreshSkewMs = 10 * 60 * 1000;

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private CredentialsFile? _creds;
    private ClaudeAiOauth _oauth = null!;
    private string _cachedAccessToken = "";

    public event Action<string>? AuthFailed;

    public ClaudeAuthService()
    {
        _http = new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.BaseAddress = new Uri("https://api.anthropic.com/");
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("claude-cli", "1.0.0"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public string OrganizationUuid => _oauth.OrganizationUuid;
    public string SubscriptionType => _oauth.SubscriptionType;

    /// <summary>
    /// Returns a valid access token, refreshing (and atomically persisting rotated
    /// tokens) if the cached one is missing or within the expiry skew window.
    /// </summary>
    public async Task<string> GetValidAccessTokenAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            // Re-read from disk each call: Claude Code may have rotated tokens
            // since our last refresh (refresh tokens are single-use, so a stale
            // in-memory copy is worse than a stale on-disk one).
            var disk = CredentialsStore.Load();
            if (_creds is null || !ReferenceEquals(disk.ClaudeAiOauth, _oauth) ||
                disk.ClaudeAiOauth!.AccessToken != _cachedAccessToken)
            {
                _creds = disk;
                _oauth = disk.ClaudeAiOauth!;
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now < _oauth.ExpiresAtMs - RefreshSkewMs)
            {
                _cachedAccessToken = _oauth.AccessToken;
                return _cachedAccessToken;
            }

            await RefreshTokenAsync(ct);
            return _cachedAccessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Executes a GET against api.anthropic.com with OAuth retry semantics:
    /// on 401 it refreshes the token once and replays the request.
    /// </summary>
    public async Task<string> GetWithAuthAsync(string relativeUrl, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await GetValidAccessTokenAsync(ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("anthropic-beta", "oauth-2025-04-20");

            using var resp = await _http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                return await resp.Content.ReadAsStringAsync(ct);
            }

            if ((int)resp.StatusCode == 401 && attempt == 0)
            {
                await ForceRefreshAsync(ct);
                continue;
            }

            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(
                $"GET {relativeUrl} failed: {(int)resp.StatusCode} {resp.ReasonPhrase}\n{Truncate(body, 500)}");
        }
        throw new HttpRequestException($"GET {relativeUrl} failed after token refresh: 401");
    }

    public async Task ForceRefreshAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await RefreshTokenAsync(ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RefreshTokenAsync(CancellationToken ct)
    {
        // Read fresh from disk right before refreshing, to minimize racing
        // Claude Code's own refresh (last writer wins on a valid rotation).
        var disk = CredentialsStore.Load();
        var latest = disk.ClaudeAiOauth!;
        var refreshToken = latest.RefreshToken;

        var payload = JsonSerializer.Serialize(new
        {
            grant_type = "refresh_token",
            refresh_token = refreshToken,
            client_id = ClientId
        });

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync("v1/oauth/token", content, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var message = $"Token refresh failed: {(int)resp.StatusCode} {Truncate(body, 300)}";
            AuthFailed?.Invoke(message);
            throw new InvalidOperationException(message);
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        string GetStr(string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

        long expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt64() : 0;
        long refreshExpiresIn = root.TryGetProperty("refresh_token_expires_in", out var r) ? r.GetInt64() : 0;

        var updated = new ClaudeAiOauth
        {
            AccessToken = GetStr("access_token"),
            RefreshToken = GetStr("refresh_token"),
            ExpiresAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + expiresIn * 1000,
            RefreshTokenExpiresAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + refreshExpiresIn * 1000,
            OrganizationUuid = latest.OrganizationUuid,
            SubscriptionType = latest.SubscriptionType
        };

        if (string.IsNullOrEmpty(updated.AccessToken) || string.IsNullOrEmpty(updated.RefreshToken))
        {
            throw new InvalidOperationException("Token refresh response missing tokens; not modifying stored credentials.");
        }

        // Persist the rotation BEFORE anything else can fail. If this write fails,
        // we still hold the new tokens in memory and can retry the write on the
        // next refresh attempt - but the on-disk refresh token is now burned, so
        // retry aggressively before giving up.
        PersistRotation(disk, updated, retryCount: 3);

        _creds = disk;
        _oauth = updated;
        _cachedAccessToken = updated.AccessToken;
    }

    private static void PersistRotation(CredentialsFile disk, ClaudeAiOauth updated, int retryCount)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                CredentialsStore.SaveClaudeAiOauth(disk, updated);
                return;
            }
            catch (Exception ex) when (i < retryCount)
            {
                _ = ex;
                Thread.Sleep(300 * (i + 1));
            }
            catch
            {
                // Last attempt failed: surface via a distinct error so the caller
                // knows the on-disk token is burned and re-login may be needed.
                throw new InvalidOperationException(
                    "CRITICAL: refresh token was rotated but could not be persisted to disk. " +
                    "Re-login with 'claude' may be required.");
            }
        }
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    public void Dispose()
    {
        _http.Dispose();
        _lock.Dispose();
    }
}
