using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VaultHawk.Sync;

/// <summary>A problem talking to the sync server, with a message that can be shown to people.</summary>
public sealed class SyncApiException(HttpStatusCode? status, string error, string message) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
    /// <summary>Machine-readable reason, e.g. "unauthorized", "paused", "invite_required", "offline".</summary>
    public string Error { get; } = error;
    public bool IsAuthProblem => Status == HttpStatusCode.Unauthorized;
}

/// <summary>Talks to a VaultHawk sync server. Thread-safe; one per server.</summary>
public sealed class SyncApiClient : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    public string? Token { get; set; }
    public Uri BaseAddress { get; }

    public SyncApiClient(string serverUrl, HttpMessageHandler? handler = null)
    {
        BaseAddress = NormalizeUrl(serverUrl);
        _http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = BaseAddress;
        _http.Timeout = TimeSpan.FromSeconds(60);
    }

    /// <summary>"myserver:8590" → "http://myserver:8590/". Throws <see cref="SyncApiException"/> when it isn't a URL.</summary>
    public static Uri NormalizeUrl(string url)
    {
        string u = (url ?? "").Trim();
        if (!u.Contains("://")) u = "http://" + u;
        if (!u.EndsWith('/')) u += "/";
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new SyncApiException(null, "bad_url", "That doesn't look like a server address. Try something like http://192.168.1.20:8590");
        return uri;
    }

    public Task<ServerInfo> InfoAsync(CancellationToken ct = default) => Get<ServerInfo>("api/v1/info", ct);
    public Task<PreloginResponse> PreloginAsync(string username, CancellationToken ct = default) => Post<PreloginResponse>("api/v1/auth/prelogin", new PreloginRequest(username), ct);
    public Task<SessionResponse> RegisterAsync(RegisterRequest r, CancellationToken ct = default) => Post<SessionResponse>("api/v1/auth/register", r, ct);
    public Task<SessionResponse> LoginAsync(LoginRequest r, CancellationToken ct = default) => Post<SessionResponse>("api/v1/auth/login", r, ct);
    public Task<RecoveryStartResponse> RecoveryStartAsync(RecoveryStartRequest r, CancellationToken ct = default) => Post<RecoveryStartResponse>("api/v1/auth/recover/start", r, ct);
    public Task<SessionResponse> RecoveryFinishAsync(RecoveryFinishRequest r, CancellationToken ct = default) => Post<SessionResponse>("api/v1/auth/recover/finish", r, ct);
    public Task ChangePasswordAsync(ChangePasswordRequest r, CancellationToken ct = default) => Post<JsonElement>("api/v1/auth/password", r, ct);
    public Task LogoutAsync(CancellationToken ct = default) => Post<JsonElement>("api/v1/auth/logout", new { }, ct);
    public Task<AccountResponse> AccountAsync(CancellationToken ct = default) => Get<AccountResponse>("api/v1/account", ct);
    public async Task SignOutDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        using var _ = await Send(new HttpRequestMessage(HttpMethod.Delete, "api/v1/account/devices/" + Uri.EscapeDataString(deviceId)), ct);
    }

    public Task<ChangesResponse> ChangesAsync(long since, CancellationToken ct = default) => Get<ChangesResponse>($"api/v1/sync/changes?since={since}", ct);
    public Task<PushResponse> PushAsync(PushRequest r, CancellationToken ct = default) => Post<PushResponse>("api/v1/sync/push", r, ct);

    public async Task UploadFileAsync(string name, byte[] sealedBytes, CancellationToken ct = default)
    {
        using var content = new ByteArrayContent(sealedBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await Send(new HttpRequestMessage(HttpMethod.Put, "api/v1/files/" + EscapeName(name)) { Content = content }, ct);
    }

    /// <summary>The sealed file, or null when the server doesn't have it.</summary>
    public async Task<byte[]?> DownloadFileAsync(string name, CancellationToken ct = default)
    {
        try
        {
            using var response = await Send(new HttpRequestMessage(HttpMethod.Get, "api/v1/files/" + EscapeName(name)), ct);
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (SyncApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<bool> FileExistsAsync(string name, CancellationToken ct = default)
    {
        try
        {
            using var _ = await Send(new HttpRequestMessage(HttpMethod.Head, "api/v1/files/" + EscapeName(name)), ct);
            return true;
        }
        catch (SyncApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task DeleteFileAsync(string name, CancellationToken ct = default)
    {
        try { using var _ = await Send(new HttpRequestMessage(HttpMethod.Delete, "api/v1/files/" + EscapeName(name)), ct); }
        catch (SyncApiException e) when (e.Status == HttpStatusCode.NotFound) { }
    }

    // ----- Keys, sharing, Secure Send, emergency access -----

    private static string E(string s) => Uri.EscapeDataString(s);

    public Task<KeysResponse> GetKeysAsync(CancellationToken ct = default) => Get<KeysResponse>("api/v1/account/keys", ct);
    public Task SetKeysAsync(SetKeysRequest r, CancellationToken ct = default) => SendJson<JsonElement>(HttpMethod.Put, "api/v1/account/keys", r, ct);
    public Task<UserKeyResponse> UserKeyAsync(string username, CancellationToken ct = default) => Get<UserKeyResponse>($"api/v1/users/{E(username)}/key", ct);

    public Task<List<ShareInfo>> SharesAsync(CancellationToken ct = default) => Get<List<ShareInfo>>("api/v1/shares", ct);
    public Task<ShareInfo> CreateShareAsync(CreateShareRequest r, CancellationToken ct = default) => Post<ShareInfo>("api/v1/shares", r, ct);
    public Task RenameShareAsync(string id, string name, CancellationToken ct = default) => SendJson<JsonElement>(HttpMethod.Patch, $"api/v1/shares/{E(id)}", new RenameShareRequest(name), ct);
    public Task DeleteShareAsync(string id, CancellationToken ct = default) => Delete($"api/v1/shares/{E(id)}", ct);
    public Task AddMemberAsync(string id, AddMemberRequest r, CancellationToken ct = default) => Post<JsonElement>($"api/v1/shares/{E(id)}/members", r, ct);
    public Task ChangeRoleAsync(string id, string username, string role, CancellationToken ct = default) => SendJson<JsonElement>(HttpMethod.Patch, $"api/v1/shares/{E(id)}/members/{E(username)}", new ChangeRoleRequest(role), ct);
    public Task RemoveMemberAsync(string id, string username, CancellationToken ct = default) => Delete($"api/v1/shares/{E(id)}/members/{E(username)}", ct);
    public Task<ChangesResponse> ShareChangesAsync(string id, long since, CancellationToken ct = default) => Get<ChangesResponse>($"api/v1/shares/{E(id)}/changes?since={since}", ct);
    public Task<PushResponse> SharePushAsync(string id, PushRequest r, CancellationToken ct = default) => Post<PushResponse>($"api/v1/shares/{E(id)}/push", r, ct);
    public Task<List<ShareActivity>> ShareActivityAsync(string id, CancellationToken ct = default) => Get<List<ShareActivity>>($"api/v1/shares/{E(id)}/activity", ct);

    public Task<List<SendSummary>> SendsAsync(CancellationToken ct = default) => Get<List<SendSummary>>("api/v1/sends", ct);
    public Task CreateSendAsync(CreateSendRequest r, CancellationToken ct = default) => Post<JsonElement>("api/v1/sends", r, ct);
    public async Task UploadSendFileAsync(string id, byte[] sealedBytes, CancellationToken ct = default)
    {
        using var content = new ByteArrayContent(sealedBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var _ = await Send(new HttpRequestMessage(HttpMethod.Put, $"api/v1/sends/{E(id)}/file") { Content = content }, ct);
    }
    public Task DeleteSendAsync(string id, CancellationToken ct = default) => Delete($"api/v1/sends/{E(id)}", ct);
    public Task<OpenSendResponse> OpenSendAsync(string id, string? accessSecret, CancellationToken ct = default) => Post<OpenSendResponse>($"api/v1/public/sends/{E(id)}", new OpenSendRequest(accessSecret), ct);
    public async Task<byte[]> DownloadSendFileAsync(string id, string? accessSecret, CancellationToken ct = default)
    {
        using var response = await Send(new HttpRequestMessage(HttpMethod.Post, $"api/v1/public/sends/{E(id)}/file") { Content = JsonContent.Create(new OpenSendRequest(accessSecret), options: Json) }, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public Task<EmergencyList> EmergencyAsync(CancellationToken ct = default) => Get<EmergencyList>("api/v1/emergency", ct);
    public Task<EmergencyGrant> InviteEmergencyAsync(CreateEmergencyRequest r, CancellationToken ct = default) => Post<EmergencyGrant>("api/v1/emergency", r, ct);
    public Task EmergencyActionAsync(string id, string action, CancellationToken ct = default) => Post<JsonElement>($"api/v1/emergency/{E(id)}/{action}", new { }, ct);
    public Task ConfirmEmergencyAsync(string id, string wrappedKey, CancellationToken ct = default) => Post<JsonElement>($"api/v1/emergency/{E(id)}/confirm", new ConfirmEmergencyRequest(wrappedKey), ct);
    public Task RemoveEmergencyAsync(string id, CancellationToken ct = default) => Delete($"api/v1/emergency/{E(id)}", ct);
    public Task<EmergencyVaultResponse> EmergencyVaultAsync(string id, CancellationToken ct = default) => Get<EmergencyVaultResponse>($"api/v1/emergency/{E(id)}/vault", ct);
    public Task TakeoverAsync(string id, TakeoverRequest r, CancellationToken ct = default) => Post<JsonElement>($"api/v1/emergency/{E(id)}/takeover", r, ct);

    private async Task<T> SendJson<T>(HttpMethod method, string path, object body, CancellationToken ct)
    {
        using var response = await Send(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, body.GetType(), options: Json) }, ct);
        if (response.Content.Headers.ContentLength == 0) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task Delete(string path, CancellationToken ct)
    {
        using var _ = await Send(new HttpRequestMessage(HttpMethod.Delete, path), ct);
    }

    private static string EscapeName(string name) => string.Join("/", name.Split('/').Select(Uri.EscapeDataString));

    private async Task<T> Get<T>(string path, CancellationToken ct)
    {
        using var response = await Send(new HttpRequestMessage(HttpMethod.Get, path), ct);
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task<T> Post<T>(string path, object body, CancellationToken ct)
    {
        using var response = await Send(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, body.GetType(), options: Json) }, ct);
        if (response.Content.Headers.ContentLength == 0) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken ct)
    {
        if (Token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SyncApiException(null, "offline", "The server didn't answer in time.");
        }
        catch (HttpRequestException e)
        {
            throw new SyncApiException(null, "offline", $"Couldn't reach the server ({e.Message}).");
        }
        if (response.IsSuccessStatusCode) return response;

        string error = "error", message = $"The server said {(int)response.StatusCode} {response.ReasonPhrase}.";
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorResponse>(Json, ct);
            if (body != null) { error = body.Error; message = body.Message; }
        }
        catch { /* not JSON */ }
        response.Dispose();
        throw new SyncApiException(response.StatusCode, error, message);
    }

    public void Dispose() => _http.Dispose();
}
