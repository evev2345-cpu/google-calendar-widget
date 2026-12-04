using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopCalendarGlass.Models;

namespace DesktopCalendarGlass.Services;

public sealed class GoogleAuthService
{
    public const string RedirectUri = "http://127.0.0.1:18420/auth/callback";
    public static readonly string[] Scopes =
    {
        "https://www.googleapis.com/auth/calendar.readonly",
        "https://www.googleapis.com/auth/calendar.events"
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _dataDir;
    private readonly string _clientSecretPath;
    private readonly string _tokenPath;
    private readonly object _lock = new();
    private Dictionary<string, OAuthTokenEntry> _accounts = new(StringComparer.OrdinalIgnoreCase);

    public GoogleAuthService(string dataDir)
    {
        _dataDir = dataDir;
        Directory.CreateDirectory(_dataDir);
        _clientSecretPath = Path.Combine(_dataDir, "client_secret.json");
        _tokenPath = Path.Combine(_dataDir, "tokens_v2.dpapi");
        LoadTokens();
    }

    public bool IsClientSecretConfigured => File.Exists(_clientSecretPath);

    public List<string> ListAccountIds()
    {
        lock (_lock) return _accounts.Keys.OrderBy(k => k).ToList();
    }

    public bool IsAuthenticated
    {
        get { lock (_lock) return _accounts.Count > 0; }
    }

    private (string ClientId, string ClientSecret, string AuthUri, string TokenUri) ReadClientSecret()
    {
        if (!File.Exists(_clientSecretPath))
            throw new FileNotFoundException($"Missing {_clientSecretPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(_clientSecretPath));
        var root = doc.RootElement.TryGetProperty("installed", out var inst)
            ? inst
            : doc.RootElement.GetProperty("web");

        return (
            root.GetProperty("client_id").GetString() ?? "",
            root.TryGetProperty("client_secret", out var cs) ? (cs.GetString() ?? "") : "",
            root.TryGetProperty("auth_uri", out var au) ? (au.GetString() ?? "https://accounts.google.com/o/oauth2/auth") : "https://accounts.google.com/o/oauth2/auth",
            root.TryGetProperty("token_uri", out var tu) ? (tu.GetString() ?? "https://oauth2.googleapis.com/token") : "https://oauth2.googleapis.com/token"
        );
    }

    private void LoadTokens()
    {
        lock (_lock)
        {
            _accounts = new Dictionary<string, OAuthTokenEntry>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(_tokenPath)) return;
            try
            {
                var encrypted = File.ReadAllBytes(_tokenPath);
                var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                var list = JsonSerializer.Deserialize<List<OAuthTokenEntry>>(plain);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        if (!string.IsNullOrWhiteSpace(item.AccountId))
                            _accounts[item.AccountId] = item;
                    }
                }
            }
            catch { }
        }
    }

    private void SaveTokens()
    {
        lock (_lock)
        {
            Directory.CreateDirectory(_dataDir);
            var json = JsonSerializer.SerializeToUtf8Bytes(_accounts.Values.ToList());
            var encrypted = ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser);
            var tmp = _tokenPath + ".tmp";
            File.WriteAllBytes(tmp, encrypted);
            File.Move(tmp, _tokenPath, overwrite: true);
        }
    }

    public void DisconnectAccount(string accountId)
    {
        lock (_lock)
        {
            _accounts.Remove(accountId);
            SaveTokens();
        }
    }

    public async Task<string> LoginInteractiveAsync(CancellationToken ct = default)
    {
        var (clientId, clientSecret, authUri, tokenUri) = ReadClientSecret();

        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var url =
            $"{authUri}?response_type=code" +
            $"&client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
            $"&scope={Uri.EscapeDataString(string.Join(" ", Scopes))}" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(challenge)}" +
            $"&code_challenge_method=S256" +
            $"&access_type=offline&include_granted_scopes=true&prompt=select_account%20consent";

        using var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:18420/auth/");
        listener.Start();

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        using var reg = ct.Register(() => { try { listener.Stop(); } catch { } });
        var ctx = await listener.GetContextAsync();
        var query = ctx.Request.QueryString;
        var error = query["error"];
        var returnedState = query["state"];
        var code = query["code"];

        string html;
        if (!string.IsNullOrEmpty(error) || returnedState != state || string.IsNullOrEmpty(code))
        {
            html = "<html><body style='font-family:Segoe UI;background:#0f172a;color:#f8fafc;padding:40px;'><h2>Google Login Cancelled / Failed</h2><p>You can close this tab.</p></body></html>";
            await WriteHtmlAsync(ctx.Response, html);
            throw new InvalidOperationException(error ?? "OAuth state mismatch or missing code");
        }

        html = "<html><body style='font-family:Segoe UI;background:#0f172a;color:#f8fafc;padding:40px;'><h2>Desktop Calendar Glass Connected!</h2><p>You can close this browser tab and return to your desktop calendar.</p></body></html>";
        await WriteHtmlAsync(ctx.Response, html);
        listener.Stop();

        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["redirect_uri"] = RedirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = verifier,
        };
        using var resp = await Http.PostAsync(tokenUri, new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Token exchange failed: {resp.StatusCode} {body}");

        using var tokDoc = JsonDocument.Parse(body);
        var root = tokDoc.RootElement;
        var accessToken = root.GetProperty("access_token").GetString() ?? "";
        var refreshToken = root.TryGetProperty("refresh_token", out var rt) ? (rt.GetString() ?? "") : "";
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600;
        var scopeStr = root.TryGetProperty("scope", out var sc) ? (sc.GetString() ?? "") : string.Join(" ", Scopes);

        var email = await FetchPrimaryEmailAsync(accessToken, ct) ?? $"account-{Guid.NewGuid():N}"[..14];

        lock (_lock)
        {
            if (string.IsNullOrEmpty(refreshToken) && _accounts.TryGetValue(email, out var existing))
                refreshToken = existing.RefreshToken;

            _accounts[email] = new OAuthTokenEntry
            {
                AccountId = email,
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)),
                Scopes = scopeStr.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList(),
            };
            SaveTokens();
        }
        return email;
    }

    public async Task<string> GetValidAccessTokenAsync(string accountId, CancellationToken ct = default)
    {
        OAuthTokenEntry? entry;
        lock (_lock) _accounts.TryGetValue(accountId, out entry);
        if (entry == null)
            throw new UnauthorizedAccessException($"Account not found: {accountId}");

        if (!string.IsNullOrEmpty(entry.AccessToken) && entry.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
            return entry.AccessToken;

        if (string.IsNullOrEmpty(entry.RefreshToken))
            throw new UnauthorizedAccessException($"Refresh token missing for {accountId}");

        var (clientId, clientSecret, _, tokenUri) = ReadClientSecret();
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = entry.RefreshToken,
            ["grant_type"] = "refresh_token",
        };
        using var resp = await Http.PostAsync(tokenUri, new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new UnauthorizedAccessException($"Token refresh failed: {resp.StatusCode}");

        using var tokDoc = JsonDocument.Parse(body);
        var root = tokDoc.RootElement;
        var newToken = root.GetProperty("access_token").GetString() ?? "";
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600;

        lock (_lock)
        {
            entry.AccessToken = newToken;
            entry.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
            _accounts[accountId] = entry;
            SaveTokens();
        }
        return newToken;
    }

    private static async Task<string?> FetchPrimaryEmailAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/calendar/v3/users/me/calendarList/primary");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        }
        catch { return null; }
    }

    private static async Task WriteHtmlAsync(HttpListenerResponse resp, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        resp.ContentType = "text/html; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
