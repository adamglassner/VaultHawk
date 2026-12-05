using VaultHawk.Sync;

namespace VaultHawk.Server;

/// <summary>The API the VaultHawk apps use: /api/v1/… (see server/PROTOCOL.md).</summary>
public static class ClientApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        api.MapGet("/info", (SettingsStore s, ServiceState state) =>
            new ServerInfo(s.ServerName, ServiceState.Version, s.OpenSignup, state.Running, Protocol.Version));

        // ----- Accounts -----

        api.MapPost("/auth/prelogin", (PreloginRequest r, Accounts a) => a.Prelogin(r.Username));

        api.MapPost("/auth/register", (RegisterRequest r, Accounts a, LoginThrottle t, HttpContext http) =>
        {
            string ip = Ip(http);
            if (t.IsLocked("signup:" + ip)) throw TooMany();
            try { return a.Register(r, ip); }
            catch (ApiProblem p) when (p.Error is "bad_invite" or "invite_required") { t.Fail("signup:" + ip); throw; }
        });

        api.MapPost("/auth/login", (LoginRequest r, Accounts a, LoginThrottle t, HttpContext http) =>
        {
            string ip = Ip(http), user = "user:" + (r.Username ?? "").Trim().ToLowerInvariant();
            if (t.IsLocked(user, "ip:" + ip)) throw TooMany();
            try
            {
                var session = a.Login(r, ip);
                t.Succeed(user);
                return session;
            }
            catch (ApiProblem p) when (p.Status == 401) { t.Fail(user, "ip:" + ip); throw; }
        });

        api.MapPost("/auth/recover/start", (RecoveryStartRequest r, Accounts a, LoginThrottle t, HttpContext http) =>
        {
            string ip = Ip(http), user = "recover:" + (r.Username ?? "").Trim().ToLowerInvariant();
            if (t.IsLocked(user, "ip:" + ip)) throw TooMany();
            try { return a.RecoveryStart(r); }
            catch (ApiProblem p) when (p.Status == 401) { t.Fail(user, "ip:" + ip); throw; }
        });

        api.MapPost("/auth/recover/finish", (RecoveryFinishRequest r, Accounts a, LoginThrottle t, HttpContext http) =>
        {
            string ip = Ip(http), user = "recover:" + (r.Username ?? "").Trim().ToLowerInvariant();
            if (t.IsLocked(user, "ip:" + ip)) throw TooMany();
            try { return a.RecoveryFinish(r, ip); }
            catch (ApiProblem p) when (p.Status == 401) { t.Fail(user, "ip:" + ip); throw; }
        });

        api.MapPost("/auth/password", (ChangePasswordRequest r, Accounts a, HttpContext http) =>
        {
            a.ChangePassword(User(http), r);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/auth/logout", (Accounts a, HttpContext http) =>
        {
            a.Logout(User(http));
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/account", (Accounts a, HttpContext http) => a.Account(User(http)));

        api.MapDelete("/account/devices/{id}", (string id, Accounts a, HttpContext http) =>
            a.SignOutDevice(User(http), id) ? Results.Ok(new { ok = true }) : throw new ApiProblem(404, "not_found", "No such device."));

        // ----- Sync -----

        api.MapGet("/sync/changes", (long? since, SyncStore sync, ServiceState state, HttpContext http) =>
        {
            var u = User(http);
            state.CountSync(u.Username);
            return sync.Changes(u.UserId, since ?? 0);
        });

        api.MapPost("/sync/push", (PushRequest r, SyncStore sync, ServiceState state, HttpContext http) =>
        {
            var u = User(http);
            state.CountSync(u.Username);
            return sync.Push(u.UserId, r);
        });

        // ----- Files -----

        api.MapPut("/files/{**name}", async (string name, SyncStore sync, HttpContext http) =>
        {
            var u = User(http);
            await sync.SaveFile(u.UserId, Uri.UnescapeDataString(name), http.Request.Body, http.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        api.MapMethods("/files/{**name}", ["GET", "HEAD"], (string name, SyncStore sync, HttpContext http) =>
        {
            var u = User(http);
            string? path = sync.FileFor(u.UserId, Uri.UnescapeDataString(name));
            if (path == null) throw new ApiProblem(404, "not_found", "No such file.");
            return Results.File(path, "application/octet-stream");
        });

        api.MapDelete("/files/{**name}", (string name, SyncStore sync, HttpContext http) =>
        {
            var u = User(http);
            return sync.DeleteFile(u.UserId, Uri.UnescapeDataString(name)) ? Results.Ok(new { ok = true }) : throw new ApiProblem(404, "not_found", "No such file.");
        });
    }

    /// <summary>Keys, shared collections, Secure Send and emergency access (see PROTOCOL.md).</summary>
    public static void MapSharing(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        IResult Ok() => Results.Ok(new { ok = true });

        // ----- Keys -----
        api.MapGet("/account/keys", (Sharing s, HttpContext http) => s.GetKeys(User(http)));
        api.MapPut("/account/keys", (SetKeysRequest r, Sharing s, HttpContext http) => { s.SetKeys(User(http), r); return Ok(); });
        api.MapGet("/users/{username}/key", (string username, Sharing s, HttpContext http) => { User(http); return s.UserKey(username); });

        // ----- Shared collections -----
        api.MapGet("/shares", (Sharing s, HttpContext http) => s.Shares(User(http)));
        api.MapPost("/shares", (CreateShareRequest r, Sharing s, HttpContext http) => s.CreateShare(User(http), r));
        api.MapPatch("/shares/{id}", (string id, RenameShareRequest r, Sharing s, HttpContext http) => { s.RenameShare(User(http), id, r); return Ok(); });
        api.MapDelete("/shares/{id}", (string id, Sharing s, HttpContext http) => { s.DeleteShare(User(http), id); return Ok(); });
        api.MapPost("/shares/{id}/members", (string id, AddMemberRequest r, Sharing s, HttpContext http) => { s.AddMember(User(http), id, r); return Ok(); });
        api.MapPatch("/shares/{id}/members/{username}", (string id, string username, ChangeRoleRequest r, Sharing s, HttpContext http) => { s.ChangeRole(User(http), id, username, r); return Ok(); });
        api.MapDelete("/shares/{id}/members/{username}", (string id, string username, Sharing s, HttpContext http) => { s.RemoveMember(User(http), id, username); return Ok(); });
        api.MapGet("/shares/{id}/changes", (string id, long? since, Sharing s, HttpContext http) => s.ShareChanges(User(http), id, since ?? 0));
        api.MapPost("/shares/{id}/push", (string id, PushRequest r, Sharing s, HttpContext http) => s.SharePush(User(http), id, r));
        api.MapGet("/shares/{id}/activity", (string id, Sharing s, HttpContext http) => s.ShareLog(User(http), id));

        // ----- Secure Send -----
        api.MapGet("/sends", (Sharing s, HttpContext http) => s.Sends(User(http)));
        api.MapPost("/sends", (CreateSendRequest r, Sharing s, HttpContext http) => { s.CreateSend(User(http), r); return Ok(); });
        api.MapPut("/sends/{id}/file", async (string id, Sharing s, HttpContext http) => { await s.SaveSendFile(User(http), id, http.Request.Body, http.RequestAborted); return Ok(); });
        api.MapDelete("/sends/{id}", (string id, Sharing s, HttpContext http) => { s.DeleteSend(User(http), id); return Ok(); });
        // Public (the person a send is for has no account)
        api.MapPost("/public/sends/{id}", (string id, OpenSendRequest r, Sharing s, LoginThrottle t, HttpContext http) =>
        {
            string key = "send:" + Ip(http);
            if (t.IsLocked(key)) throw TooMany();
            try { return s.OpenSend(id, r.AccessSecret); }
            catch (ApiProblem p) when (p.Error == "bad_password") { t.Fail(key); throw; }
        });
        api.MapPost("/public/sends/{id}/file", (string id, OpenSendRequest r, Sharing s, HttpContext http) =>
            Results.File(s.SendFilePath(id, r.AccessSecret), "application/octet-stream"));

        // ----- Emergency access -----
        api.MapGet("/emergency", (Sharing s, HttpContext http) => s.Emergency(User(http)));
        api.MapPost("/emergency", (CreateEmergencyRequest r, Sharing s, HttpContext http) => s.InviteEmergency(User(http), r));
        api.MapPost("/emergency/{id}/accept", (string id, Sharing s, HttpContext http) => { s.AcceptEmergency(User(http), id); return Ok(); });
        api.MapPost("/emergency/{id}/confirm", (string id, ConfirmEmergencyRequest r, Sharing s, HttpContext http) => { s.ConfirmEmergency(User(http), id, r); return Ok(); });
        api.MapPost("/emergency/{id}/request", (string id, Sharing s, HttpContext http) => { s.RequestEmergency(User(http), id); return Ok(); });
        api.MapPost("/emergency/{id}/approve", (string id, Sharing s, HttpContext http) => { s.DecideEmergency(User(http), id, true); return Ok(); });
        api.MapPost("/emergency/{id}/reject", (string id, Sharing s, HttpContext http) => { s.DecideEmergency(User(http), id, false); return Ok(); });
        api.MapDelete("/emergency/{id}", (string id, Sharing s, HttpContext http) => { s.RemoveEmergency(User(http), id); return Ok(); });
        api.MapGet("/emergency/{id}/vault", (string id, Sharing s, HttpContext http) => s.EmergencyVault(User(http), id));
        api.MapPost("/emergency/{id}/takeover", (string id, TakeoverRequest r, Sharing s, HttpContext http) => { s.Takeover(User(http), id, r); return Ok(); });

        // The page someone opens from a Secure Send link (it decrypts in their browser with the key after #).
        app.MapGet("/send/{id}", (string id, IWebHostEnvironment env) => Results.File(Path.Combine(env.WebRootPath, "send.html"), "text/html"));
    }

    /// <summary>The signed-in user (set by the auth middleware), or a 401.</summary>
    private static SessionUser User(HttpContext http) =>
        http.Items["user"] as SessionUser ?? throw new ApiProblem(401, "unauthorized", "You're signed out. Sign in again to keep syncing.");

    public static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static ApiProblem TooMany() => new(429, "too_many_attempts", "Too many tries. Wait 15 minutes and try again.");
}
