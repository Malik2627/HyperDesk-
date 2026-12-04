using System.Net;
using System.Text.Json;
using PhoneBox.Agent;

MirrorService.EnableProcessPerMonitorDpi();

var endpoint = AgentEndpoint.FromArgs(args);
var Port = endpoint.Port;
string[] SameOrigins = [$"http://127.0.0.1:{Port}", $"http://localhost:{Port}"];

// Install scripts ask where the agent belongs (it differs per OS), then copy it there.
if (args.Contains("--print-install-dir")) { Console.WriteLine(AppPaths.InstallDir); return; }

// Single instance: a second launch opens the running instance's settings page and exits.
// After a restart the previous instance may still be shutting down, so wait for it briefly.
var single = new Mutex(false, endpoint.MutexName);
var waitMs = args.Contains("--restart") ? 15_000 : 0;
bool firstInstance;
try { firstInstance = single.WaitOne(waitMs); }
catch (AbandonedMutexException) { firstInstance = true; }
if (!firstInstance)
{
#if WINDOWS
    Tray.OpenAppWindow(endpoint.SettingsUrl);
#else
    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"http://127.0.0.1:{Port}/") { UseShellExecute = true }); } catch { }
#endif
    return;
}

if (!args.Contains("--config")) AppPaths.EnsureConfig();
var configPath = args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault() ?? AppPaths.ConfigPath;
AppPaths.RestrictConfig(configPath);
var configStore = new ConfigStore(configPath);
configStore.PersistGenerated(); // keep the Wi-Fi token stable across restarts
var lanCfg = configStore.Get().Lan;
var lanCert = lanCfg.Enabled ? Lan.Certificate() : null;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Loopback, Port);
    // Wi-Fi / Tailscale: HTTPS with a pinned self-signed certificate, token required (see Lan.cs).
    if (lanCert is not null) k.Listen(IPAddress.Any, lanCfg.Port, l => l.UseHttps(lanCert));
});
builder.Logging.ClearProviders();
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddProvider(new FileLoggerProvider());
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

builder.Services.AddSingleton(configStore);
builder.Services.AddSingleton(endpoint);
builder.Services.AddSingleton<AudioControl>();
builder.Services.AddSingleton<BrightnessControl>();
builder.Services.AddSingleton<SpotifyControl>();
builder.Services.AddSingleton<ControlDeck>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ControlDeck>());
builder.Services.AddSingleton<PushStore>();
builder.Services.AddSingleton<CommandRunner>();
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddSingleton<HomeAssistant>();
builder.Services.AddSingleton<WindowManager>();
builder.Services.AddSingleton<SystemAppsProvider>();
builder.Services.AddSingleton<FileTransferService>();
builder.Services.AddSingleton<RemoteInputService>();
builder.Services.AddSingleton<SignatureService>();
builder.Services.AddSingleton<ScreenCaptureService>();
builder.Services.AddSingleton<MirrorService>();
builder.Services.AddSingleton<PowerService>();
builder.Services.AddSingleton<ClipboardSyncService>();
builder.Services.AddSingleton<PairingSecurityService>();
AddMonitor<SystemMonitor>(builder.Services);
AddMonitor<MediaMonitor>(builder.Services);
AddMonitor<QuotaMonitor>(builder.Services);
AddMonitor<ProcessMonitor>(builder.Services);
AddMonitor<SessionMonitor>(builder.Services);
AddMonitor<GitHubMonitor>(builder.Services);
AddMonitor<PingMonitor>(builder.Services);
AddMonitor<AdbReverse>(builder.Services);
AddMonitor<SessionLockMonitor>(builder.Services);
AddMonitor<UpdateService>(builder.Services);
AddMonitor<PrivacyMonitor>(builder.Services);
AddMonitor<CalendarMonitor>(builder.Services);
AddMonitor<DockerMonitor>(builder.Services);
AddMonitor<ObsMonitor>(builder.Services);
AddMonitor<BatteryMonitor>(builder.Services);
AddMonitor<RuleEngine>(builder.Services);
AddMonitor<ChargeGuard>(builder.Services);
AddMonitor<TextFocusMonitor>(builder.Services);
builder.Services.AddHostedService<Tray>();

var app = builder.Build();

app.MapGet("/api/controls/state", async (ControlDeck deck, CancellationToken ct) => Results.Json(await deck.Snapshot(ct)));
app.MapPost("/api/controls/command/{kind}", async (string kind, string? id, string? op, int? value, bool? muted,
    string? lease, ControlDeck deck, CancellationToken ct) => Results.Json(await deck.Act(kind, id, op, value, muted, lease, ct)));
app.MapGet("/api/controls/listen", async (HttpResponse response, ControlDeck deck, CancellationToken ct) => await deck.Listen(response, ct));
app.MapPost("/api/controls/capture", (ControlDeck deck) => Results.Json(deck.CaptureProfile()));
app.MapGet("/api/controls/task-output/{id}", (string id, ControlDeck deck) => Results.Text(deck.TaskOutput(id), "text/plain"));
app.MapGet("/api/controls/radio-logo", async (string? id, ControlDeck deck, HttpContext ctx, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(id)) return Results.NotFound();
    var logo = await deck.RadioLogoAsync(id, ct);
    if (logo is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = logo.Value.IsFallback ? "no-store" : "public, max-age=3600";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";
    return Results.Bytes(logo.Value.Bytes, logo.Value.Mime);
});
app.MapGet("/api/controls/spotify/state", async (SpotifyControl spotify, CancellationToken ct) => Results.Json(await spotify.Snapshot(ct)));
app.MapPost("/api/controls/spotify/action/{action}", async (string action, string? id, SpotifyControl spotify, ControlDeck deck, CancellationToken ct) =>
{
    var res = action is "play-queued" or "playlist"
        ? await deck.RunWithMediaFocusAsync(async token =>
        {
            var result = await spotify.Act(action, id, token);
            if (result.Ok) deck.StopAllRadios();
            return result;
        }, ct)
        : await spotify.Act(action, id, ct);
    return Results.Json(res);
});
app.MapGet("/api/controls/spotify/connect", (SpotifyControl spotify) =>
{ try { return Results.Json(new { url = spotify.Begin(), redirectUri = spotify.RedirectUri }); } catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); } });
app.MapPost("/api/controls/spotify/disconnect", async (SpotifyControl spotify, CancellationToken ct) => { await spotify.Disconnect(ct); return Results.Ok(); });
app.MapGet("/api/controls/spotify/callback", async (string? state, string? code, SpotifyControl spotify, CancellationToken ct) =>
{
    try { return state is not null && code is not null && await spotify.Complete(state, code, ct)
        ? Results.Text("Spotify connected. Return to HyperDesk settings; this tab can be closed.", "text/plain")
        : Results.BadRequest("Spotify sign-in expired or was refused. Start again from desktop settings."); }
    catch { return Results.BadRequest("Spotify sign-in failed. Start again from desktop settings."); }
});
app.MapGet("/api/controls/obs", async (ObsMonitor obs, CancellationToken ct) => Results.Json(await obs.DeckSnapshot(ct)));
app.MapPost("/api/controls/obs/{action}", async (string action, string? id, int? value, bool? enabled, ObsMonitor obs, CancellationToken ct) =>
    Results.Json(await obs.DeckAct(action, id, value, enabled, ct)));
app.MapGet("/api/controls/radio-directory/countries", async (CancellationToken ct) =>
{
    try { return Results.Json(new { countries = await RadioBrowserDirectory.GetCountriesAsync(ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapGet("/api/controls/radio-directory/stations", async (string? country, int? limit, CancellationToken ct) =>
{
    try { return Results.Json(new { stations = await RadioBrowserDirectory.GetStationsByCountryAsync(country ?? "", limit ?? 40, ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapPost("/api/controls/radio-directory/check", async (HttpRequest req, CancellationToken ct) =>
{
    var body = await req.ReadFromJsonAsync<RadioCheckRequest>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
    var results = await RadioBrowserDirectory.CheckStreamsAsync(body?.Stations ?? [], ct);
    return Results.Json(new { results });
});

// The panel in a desktop browser (the layout editor's live preview, /panel/) calls the API as /agent/api/..., the same
// path the phone uses; on the local port that is simply /api/... Routing runs after this, so it sees the new path.
app.Use((ctx, next) =>
{
    if (ctx.Connection.LocalPort == Port && ctx.Request.Path.StartsWithSegments("/agent/api", out var rest))
        ctx.Request.Path = "/api" + rest;
    return next(ctx);
});

// Security:
//  - Local port 8765 listens on 127.0.0.1 only; the Host check blocks DNS rebinding. The phone's USB proxy sends
//    no Origin header; from browsers only the settings page itself (same origin) is accepted (no CSRF).
//  - The optional Wi-Fi port only serves the phone API, only over TLS, and only with the paired token.
app.UseRouting();
app.Use(async (ctx, next) =>
{
    var origin = ctx.Request.Headers.Origin.ToString();
    var isLanPort = lanCert is not null && ctx.Connection.LocalPort == lanCfg.Port;
    var isPairHandshake = ctx.Request.Method == "POST" && ctx.Request.Path == "/api/devices/pair";

    if (isLanPort)
    {
        // The phone's key opens the panel API; /api/devices/pair authenticates via the rotating QR token over pinned TLS.
        var lan = configStore.Get().Lan;
        var authorized = isPairHandshake
            || Lan.Matches(ctx.Request.Headers.Authorization, lan.Token!)
            || (Lan.IsWebhook(ctx.Request.Path) && (Lan.Matches(ctx.Request.Headers.Authorization, lan.WebhookToken!)
                || Lan.MatchesQuery(ctx.Request.Query["token"], lan.WebhookToken!)));
        if (origin != "" || !Lan.AllowedOverLan(ctx.Request.Path) || !authorized)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    else
    {
        var host = ctx.Request.Host.Host;
        var spotifyCallback = ctx.Request.Method == "GET" && ctx.Request.Path == "/api/controls/spotify/callback"
            && app.Services.GetRequiredService<SpotifyControl>().HasPendingState(ctx.Request.Query["state"]);
        if ((host != "127.0.0.1" && host != "localhost") || (origin != "" && !SameOrigins.Contains(origin))
            || (!spotifyCallback && BrowserGuard.IsForeign(ctx.Request.Headers["Sec-Fetch-Site"], ctx.Request.Headers["Sec-Fetch-Mode"], ctx.Request.Method, ctx.Request.Path)))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }

    var deviceId = ctx.Request.Headers["X-PhoneBox-Device"].ToString();
    var isPhoneClient = ctx.Request.Headers.ContainsKey("X-PhoneBox-Device") || ctx.Request.Headers.ContainsKey("X-PhoneBox-App");
    var isLoopback = ctx.Connection.RemoteIpAddress is null
        || System.Net.IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress)
        || ctx.Request.Host.Host is "127.0.0.1" or "localhost";
    var isWebhookAuth = isLanPort && Lan.IsWebhook(ctx.Request.Path);
    var isLocalUiWhitelist = !isPhoneClient && isLoopback && (
        ctx.Request.Path.StartsWithSegments("/api/pair/qr")
        || ctx.Request.Path.StartsWithSegments("/api/devices")
        || ctx.Request.Path == "/favicon.ico");

    if (ctx.Request.Path.StartsWithSegments("/api") && !isPairHandshake && !isWebhookAuth && !isLocalUiWhitelist)
    {
        if (isPhoneClient || !isLoopback)
        {
            if (!PairingSecurityService.IsAuthorized(deviceId))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("{\"ok\":false,\"unauthorized\":true,\"error\":\"Device not authorized. Please pair via QR code.\"}");
                return;
            }
        }
    }

    if (isPhoneClient && !string.IsNullOrEmpty(deviceId) && PairingSecurityService.IsAuthorized(deviceId))
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var routeStr = ctx.Connection.LocalPort == Port ? "USB" : "Wi-Fi";
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, nowMs);
        if (ctx.Connection.LocalPort == Port) Interlocked.Exchange(ref ApprovalStore.UsbPhoneLastSeen, nowMs);
        else Interlocked.Exchange(ref ApprovalStore.WifiPhoneLastSeen, nowMs);

        var modelStr = ctx.Request.Headers["X-PhoneBox-Model"].ToString();
        var problem = PhoneRegistry.Touch(deviceId, modelStr, routeStr, ctx.Request.Headers["X-PhoneBox-WebView"].ToString());
        if (problem is not null) app.Logger.LogWarning("WebView: {Problem}", problem);
        PairingSecurityService.UpdateHeartbeat(deviceId, routeStr, ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1");
        if (ctx.Request.Headers.TryGetValue("X-PhoneBox-App", out var appVersion) && appVersion.ToString().Length is > 0 and < 32)
            UpdateService.AppVersion = appVersion.ToString();
    }

    ctx.Response.Headers.CacheControl = "no-store";
    // only the panel may be framed, and only by the settings page itself (the live preview)
    ctx.Response.Headers["X-Frame-Options"] = ctx.Request.Path.StartsWithSegments("/panel") ? "SAMEORIGIN" : "DENY";
    await next();
});

// ---------------------------------------------------------------- Wi-Fi pairing (authorized paired phone over USB only)
app.MapGet("/api/pair", (HttpRequest req, ConfigStore cfg) =>
{
    var deviceId = req.Headers["X-PhoneBox-Device"].ToString();
    if (!PairingSecurityService.IsAuthorized(deviceId))
        return Results.Json(new { ok = false, unauthorized = true, error = "Pair via QR code first." }, statusCode: StatusCodes.Status401Unauthorized);
    var lan = cfg.Get().Lan;
    if (!lan.Enabled || lanCert is null) return Results.Json(new { enabled = false, pc = Environment.MachineName });
    return Results.Json(new
    {
        enabled = true,
        pc = Environment.MachineName,
        port = lanCfg.Port,
        token = lan.Token,
        fingerprint = Lan.Fingerprint(lanCert),
        hosts = Lan.Addresses(),
    });
});

app.MapGet("/api/lan", (ConfigStore cfg) => Results.Json(new
{
    configured = cfg.Get().Lan.Enabled,
    active = lanCert is not null,
    port = lanCfg.Port,
    restartNeeded = cfg.Get().Lan.Enabled != (lanCert is not null) || (lanCert is not null && cfg.Get().Lan.Port != lanCfg.Port),
    hosts = Lan.Addresses(),
    fingerprint = lanCert is null ? null : Lan.Fingerprint(lanCert),
}));

app.MapGet("/api/update", (UpdateService upd, ConfigStore cfg) => Results.Json(new { status = upd.Status(), auto = cfg.Get().Updates.Auto, installed = UpdateService.RunningInstalled }));
// Settings › General: install the phone app on a phone that does not have it yet (local only).
app.MapPost("/api/phone/install", async (UpdateService upd) =>
    await upd.InstallAppAsync() is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
app.MapPost("/api/update/check", async (UpdateService upd) => { await upd.CheckAsync(); return Results.Json(upd.Status()); });
app.MapPost("/api/update/apply", (UpdateService upd) => { _ = Task.Run(() => upd.ApplyAsync()); return Results.Accepted(); });

app.MapPost("/api/restart", (IHostApplicationLifetime life) =>
{
    AppRestart.Requested = true;
    life.StopApplication();
    return Results.Ok();
});

// ---------------------------------------------------------------- settings UI (browser)
app.MapGet("/", () =>
{
    using var s = AppPaths.Resource("settings.html")!;
    using var r = new StreamReader(s);
    return Results.Content(r.ReadToEnd(), "text/html; charset=utf-8");
});
// The phone's panel (embedded at build time) for the live preview in the layout editor; local port only.
app.MapGet("/panel/{*file}", (string? file, HttpRequest req, HttpResponse res) =>
{
    if (string.IsNullOrEmpty(file) && !req.Path.Value!.EndsWith('/')) return Results.Redirect("/panel/" + req.QueryString);
    file = string.IsNullOrEmpty(file) ? "index.html" : file;
    // index.html, main.js, style.css… and the widget modules in widgets/
    if (!System.Text.RegularExpressions.Regex.IsMatch(file, @"^(widgets/)?[A-Za-z0-9_.-]+$") || file.Contains("..")) return Results.NotFound();
    var type = Path.GetExtension(file) switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".png" => "image/png",
        ".svg" => "image/svg+xml",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };
    if (file.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
    {
        res.Headers["Access-Control-Allow-Origin"] = "*";
        res.Headers["Cache-Control"] = "public, max-age=31536000";
    }
    return AppPaths.Resource("www/" + file) is { } s ? Results.Stream(s, type) : Results.NotFound();
});
app.MapGet("/favicon.ico", () => AppPaths.Resource("phonebox.ico") is { } s ? Results.Stream(s, "image/x-icon") : Results.NotFound());

// The version lets the settings page save only over what it loaded (X-Config-Version, see ConfigStore.Save).
app.MapGet("/api/settings", (ConfigStore cfg, HttpResponse res) =>
{
    var json = JsonSerializer.Serialize(cfg.Get(), ConfigStore.WriteOpts);
    res.Headers["X-Config-Version"] = cfg.Version.ToString();
    return Results.Text(json, "application/json; charset=utf-8");
});

app.MapPut("/api/settings", async (HttpRequest req, ConfigStore cfg, ControlDeck deck, ILogger<Program> log) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    using var r = new StreamReader(req.Body);
    long? expected = long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null; // scripts may leave it out
    var err = cfg.Save(await r.ReadToEndAsync(), expected);
    if (err == ConfigStore.Conflict) return Results.Json(new { error = err }, statusCode: StatusCodes.Status409Conflict);
    if (err is not null) return Results.BadRequest(new { error = err });
    deck.StopDisabledControls();
    deck.ReconcileRadios(waitForGate: true);
    log.LogInformation("settings saved");
    return Results.Ok(new { version = cfg.Version });
});

app.MapPost("/api/shortcuts/test", async (HttpRequest req, ConfigStore cfg, ILogger<Program> log) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    var sc = await req.ReadFromJsonAsync<PhoneBox.Agent.Shortcut>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    if (sc is null || string.IsNullOrWhiteSpace(sc.Cmd)) return Results.BadRequest(new { error = "command is empty" });
    var err = Shortcuts.Execute(sc, log, cfg.Get());
    return err is null ? Results.Ok() : Results.BadRequest(new { error = err });
});

app.MapGet("/api/system/apps", (SystemAppsProvider apps) => Results.Json(apps.GetApps()));

app.MapPost("/api/shortcuts/add", async (HttpRequest req, ConfigStore cfg, PushStore push) =>
{
    PhoneBox.Agent.Shortcut? sc = null;
    if (req.ContentLength is > 0)
    {
        try { sc = await req.ReadFromJsonAsync<PhoneBox.Agent.Shortcut>(new JsonSerializerOptions(JsonSerializerDefaults.Web)); } catch { }
    }
    if (sc is null)
    {
        var id = req.Query["id"].ToString();
        var label = req.Query["label"].ToString();
        var cmd = req.Query["cmd"].ToString();
        var icon = req.Query["icon"].ToString();
        var color = req.Query["color"].ToString();
        var stepsStr = req.Query["steps"].ToString();
        var steps = string.IsNullOrEmpty(stepsStr) ? null : stepsStr.Split(',').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(cmd))
        {
            sc = new PhoneBox.Agent.Shortcut
            {
                Id = id,
                Label = label,
                Cmd = cmd,
                Icon = icon,
                Color = color,
                Steps = steps
            };
        }
    }
    if (sc is null || string.IsNullOrWhiteSpace(sc.Label)) return Results.BadRequest(new { error = "Label is required" });
    if (string.IsNullOrWhiteSpace(sc.Cmd)) return Results.BadRequest(new { error = "Command is required" });
    if (string.IsNullOrWhiteSpace(sc.Id))
    {
        var baseId = System.Text.RegularExpressions.Regex.Replace(sc.Label.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        sc.Id = string.IsNullOrEmpty(baseId) ? "sc-" + Guid.NewGuid().ToString("N")[..6] : baseId + "-" + Guid.NewGuid().ToString("N")[..4];
    }
    sc.Color ??= "#0ea5e9";
    sc.Icon ??= "📱";
    if (cfg.AddShortcut(sc))
    {
        push.Emit("refresh");
        return Results.Ok(new { ok = true, shortcut = sc });
    }
    return Results.Problem("Could not save shortcut");
});

app.MapPost("/api/shortcuts/delete", async (HttpRequest req, ConfigStore cfg, PushStore push) =>
{
    string? id = null;
    if (req.ContentLength is > 0)
    {
        try
        {
            var doc = await req.ReadFromJsonAsync<JsonElement>();
            id = doc.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        }
        catch { }
    }
    if (string.IsNullOrWhiteSpace(id))
    {
        id = req.Query["id"].ToString();
    }
    if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest(new { error = "id is required" });
    if (cfg.DeleteShortcut(id))
    {
        push.Emit("refresh");
        return Results.Ok(new { ok = true });
    }
    return Results.NotFound(new { error = "Shortcut not found" });
});

app.MapPost("/api/pages/reorder", async (HttpRequest req, ConfigStore cfg, PushStore push) =>
{
    List<string>? pageIds = null;
    if (req.ContentLength is > 0)
    {
        try
        {
            var doc = await req.ReadFromJsonAsync<JsonElement>();
            if (doc.TryGetProperty("pageIds", out var idsProp) && idsProp.ValueKind == JsonValueKind.Array)
            {
                pageIds = idsProp.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
            }
        }
        catch { }
    }
    if (pageIds is null || pageIds.Count == 0)
    {
        var idsStr = req.Query["pageIds"].ToString();
        if (!string.IsNullOrEmpty(idsStr))
        {
            pageIds = idsStr.Split(',').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
        }
    }
    if (pageIds is null || pageIds.Count == 0) return Results.BadRequest(new { error = "Invalid pageIds" });
    if (cfg.ReorderPages(pageIds))
    {
        push.Emit("refresh");
        return Results.Ok(new { ok = true });
    }
    return Results.BadRequest(new { error = "Invalid pageIds" });
});

app.MapGet("/api/info", (AdbReverse adb, ConfigStore cfg) =>
{
    var paired = PairingSecurityService.GetPairedDevice();
    var usbConnected = paired != null && ApprovalStore.UsbPhoneConnected;
    var wifiConnected = paired != null && ApprovalStore.WifiPhoneConnected;
    var connected = usbConnected || wifiConnected;
    return Results.Json(new
    {
        version = AppPaths.Version,
        os = AppPaths.Os,
        pcName = PairingSecurityService.PcDisplayName,
        machineName = Environment.MachineName,
        pcModel = PairingSecurityService.PcModel,
        configPath = cfg.Path,
        logPath = AppPaths.LogPath,
        adb = AdbReverse.FindAdb(cfg.Get().AdbPath),
        connected,
        via = usbConnected ? "USB" : wifiConnected ? "Wi-Fi" : null,
        hasPairedDevice = paired != null,
        pairedDeviceName = paired?.DeviceName,
        devices = adb.AllDevices,
        appMissing = adb.MissingApp,
        usbProblem = paired != null ? adb.UsbProblem : null,
        webviewProblem = WebViewDoctor.DiagnoseRecent(PhoneRegistry.All(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
    });
});

app.MapPost("/api/phone/open", async (AdbReverse adb) => { await adb.OpenPanelAsync(); return Results.Ok(); });

// Widget types and page templates for the settings page's layout editor.
app.MapGet("/api/catalog", () => Results.Text($"{{\"cols\":{Catalog.Cols},\"rows\":{Catalog.Rows},\"widgets\":{Catalog.WidgetsJson},\"templates\":{Catalog.TemplatesJson}}}",
    "application/json; charset=utf-8"));

// ---------------------------------------------------------------- webhook API: push data and events into the panel
// POST /api/push/{key}       body: JSON or plain text (or ?value=); optional ?ttl=seconds. Shown by "push" widgets.
// DELETE /api/push/{key}     removes a value; GET /api/push lists them.
// POST /api/notify           {"title","text","level":"info|ok|warn|error","vibrate":true,"page":"<page id>","seconds":5} or plain text
// POST /api/goto/{page}      switches the phone to a page (id, or 1-based number)
// POST /api/refresh          refreshes quotas/GitHub now and makes the phone reload its settings and data; ?reload=1 reloads the whole panel
app.MapGet("/api/push", (PushStore push) => Results.Json(new { version = push.Version, items = push.Snapshot() }));
app.MapGet("/api/push/{key}", (string key, PushStore push) => push.Get(key) is { } item ? Results.Json(item) : Results.NotFound());
app.MapMethods("/api/push/{key}", ["POST", "PUT"], async (string key, int? ttl, HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    error = push.Set(key, data!.Value, ttl);
    return error is null ? Results.Json(new { ok = true, key, version = push.Version }) : Results.BadRequest(new { error });
});
app.MapDelete("/api/push/{key}", (string key, PushStore push) => push.Remove(key) ? Results.Ok() : Results.NotFound());
app.MapDelete("/api/push", (PushStore push) => { push.Clear(); return Results.Ok(); });

app.MapPost("/api/notify", async (HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    var d = data!.Value;
    var payload = d.ValueKind == JsonValueKind.Object ? d : JsonSerializer.SerializeToElement(new { text = d.ToString() });
    if (!payload.TryGetProperty("text", out _) && !payload.TryGetProperty("title", out _)) return Results.BadRequest(new { error = "give a text or a title" });
    return Results.Json(push.Emit("notify", payload));
});

// ?countdown=0 switches at once; otherwise the phone counts down like for a rule.
app.MapPost("/api/goto/{page}", (string page, int? countdown, PushStore push) =>
    Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { page, countdown = countdown is { } c ? Math.Clamp(c, 0, 30) : (int?)null }))));

app.MapPost("/api/refresh", (bool? reload, PushStore push) =>
{
    Wake.Now();
    return Results.Json(push.Emit(reload == true ? "reload" : "refresh"));
});

// ---------------------------------------------------------------- phone panel API
object State(IServiceProvider sp, long? ev)
{
    var upd = sp.GetRequiredService<UpdateService>();
    var push = sp.GetRequiredService<PushStore>();
    var sys = sp.GetRequiredService<SystemMonitor>();
    var hostStatus = sys.HostStatus();
    return new
    {
        version = "2.0",
        update = (object?)null,
        ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        host = Environment.MachineName,
        pcModel = PairingSecurityService.PcModel,
        pcName = PairingSecurityService.PcDisplayName,
        cfgVersion = sp.GetRequiredService<ConfigStore>().Version,
        pushVersion = push.Version,
        evSeq = push.Seq,
        events = ev is { } since ? push.Since(since) : [],
        pc = sys.Snapshot(),
        pcBattery = new { level = hostStatus.Battery.Level, charging = hostStatus.Battery.Charging, hasBattery = hostStatus.Battery.HasBattery },
        connectivity = new { type = hostStatus.Connectivity.Type, name = hostStatus.Connectivity.Name, online = hostStatus.Connectivity.Online },
        bluetooth = new { connected = hostStatus.Bluetooth.Connected, name = hostStatus.Bluetooth.Name },
        media = sp.GetRequiredService<ControlDeck>().EffectiveMedia(sp.GetRequiredService<MediaMonitor>().Snapshot()),
        audio = sp.GetRequiredService<AudioControl>().Snapshot(),
        ping = sp.GetRequiredService<PingMonitor>().Snapshot(),
        rules = sp.GetRequiredService<RuleEngine>().Active(),
        rulesPaused = sp.GetRequiredService<RuleEngine>().PausedUntil(),
        privacy = sp.GetRequiredService<PrivacyMonitor>().Snapshot(),
        obs = sp.GetRequiredService<ObsMonitor>().Snapshot() is { Connected: true } o ? new { o.Streaming, o.Recording, o.RecordPaused } : null,
        toggles = Shortcuts.States(sp.GetRequiredService<ConfigStore>().Get(), push, sp.GetRequiredService<AudioControl>()),
    };
}

// Upcoming calendar events (Agenda widget); the feed URLs stay here.
app.MapGet("/api/calendar", (CalendarMonitor cal) => Results.Json(cal.Snapshot()));

// Docker / Podman containers (Docker widget); start / stop / restart only if a widget allows it.
app.MapGet("/api/docker", async (DockerMonitor docker, CancellationToken ct) =>
    Results.Json(new { snapshot = await docker.SnapshotAsync(ct), control = docker.ControlAllowed() }));
app.MapPost("/api/docker/{id}/{action}", async (string id, string action, DockerMonitor docker) =>
    await docker.ActAsync(id, action) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// Home Assistant (widget): states of the entities the widgets list, and switching those a widget allows.
app.MapGet("/api/ha/states", async (string? ids, HomeAssistant ha) =>
    Results.Json(await ha.StatesAsync((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))));
app.MapPost("/api/ha/toggle/{id}", async (string id, HomeAssistant ha) =>
    await ha.ToggleAsync(id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › General › Home Assistant › Test (local only)
app.MapPost("/api/ha/test", async (HomeAssistantConfig body) =>
    Results.Json(new { result = await HomeAssistant.TestAsync(body.Url ?? "", body.Token ?? "") }));

// OBS Studio (widget): state, scenes and the widget's buttons (only if a widget allows control).
app.MapGet("/api/obs", (ObsMonitor obs, ConfigStore cfg) => Results.Json(new
{
    enabled = cfg.Get().Obs.Enabled,
    snapshot = obs.Snapshot(),
    control = cfg.Get().Widgets().Any(w => w.Type == "obs" && w.Bool("control") == true),
}));
app.MapPost("/api/obs/{action}", async (string action, string? scene, ObsMonitor obs) =>
    await obs.ActAsync(action, scene) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › General › OBS › Test (local only: deliberately not under /api/obs, which the phone may reach over Wi-Fi)
app.MapPost("/api/obs-test", async (ObsConfig body) => Results.Json(new { result = await ObsMonitor.TestAsync(body.Url, body.Password) }));

// Battery levels of wireless devices (headphones, mice, keyboards…), for the Device batteries widget.
app.MapGet("/api/batteries", (BatteryMonitor b) => Results.Json(new { devices = b.Snapshot() }));

// Settings › Rules › Test: runs a rule's action once (the rule may be unsaved).
app.MapPost("/api/rules/test", (RuleConfig rule, RuleEngine rules) =>
{
    if (!RuleConfig.Actions.Contains(rule.Then)) return Results.BadRequest(new { error = "unknown action" });
    if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "test";
    rules.Test(rule);
    return Results.Ok(new { ok = true });
});

// The phone reports its battery (charge guard); the settings show the guard's state and can switch the power to test it.
app.MapPost("/api/phone/battery", (int level, bool plugged, double? temp, string? source, string? usb) => { ChargeGuard.Report(level, plugged, temp, source, usb); return Results.Ok(); });
app.MapGet("/api/charge", (ChargeGuard guard) => Results.Json(guard.Status()));
app.MapPost("/api/charge/test", async (string action, ChargeGuard guard, ConfigStore cfg) =>
    action is "on" or "off" && await guard.Switch(cfg.Get().Charge, action) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// Pause all rules for a while (the phone's overview, the settings); minutes=0 resumes.
app.MapPost("/api/rules/pause", (int? minutes, RuleEngine rules) =>
{
    rules.Pause(minutes ?? 60);
    return Results.Ok(new { pausedUntil = rules.PausedUntil() });
});

app.MapGet("/api/state", (long? ev, HttpContext ctx) => Results.Json(State(ctx.RequestServices, ev)));

// Live stream (server-sent events) for the phone: "state" every second, "event" as soon as one happens, "work" when it
// changes. The Android shell keeps one connection open instead of polling; the panel falls back to polling without it.
app.MapGet("/api/stream", async (HttpContext ctx, PushStore push, SessionMonitor sessions, GitHubMonitor gh, WindowManager wm, ILogger<Program> log) =>
{
    var ct = ctx.RequestAborted;
    var isPhone = ctx.Request.Headers.ContainsKey("X-PhoneBox-App");
    var via = ctx.Connection.LocalPort == Port ? "USB/local" : "Wi-Fi";
    log.LogInformation("live stream opened ({Who}, {Via})", isPhone ? "phone" : "other client", via);
    ctx.Response.ContentType = "text/event-stream";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";
    var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    async Task Send(string name, object data)
    {
        await ctx.Response.WriteAsync($"event: {name}\ndata: {JsonSerializer.Serialize(data, opts)}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
    }
    using var wake = new SemaphoreSlim(0);
    void OnEmit() { try { wake.Release(); } catch (ObjectDisposedException) { } }
    push.Emitted += OnEmit;
    try
    {
        var seq = push.Seq;
        var lastWork = "";
        var lastWindows = "";
        var next = 0L;
        var tick = 0;
        while (!ct.IsCancellationRequested)
        {
            foreach (var e in push.Since(seq)) { await Send("event", e); seq = e.Seq; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now >= next)
            {
                if (isPhone)
                {
                    Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, now);
                    if (ctx.Connection.LocalPort == Port) Interlocked.Exchange(ref ApprovalStore.UsbPhoneLastSeen, now);
                    else Interlocked.Exchange(ref ApprovalStore.WifiPhoneLastSeen, now);
                    var devId = ctx.Request.Headers["X-PhoneBox-Device"].ToString();
                    if (!string.IsNullOrEmpty(devId))
                        PairingSecurityService.UpdateHeartbeat(devId, ctx.Connection.LocalPort == Port ? "USB" : "Wi-Fi", ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1");
                }
                await Send("state", State(ctx.RequestServices, null));
                if (tick++ % 2 == 0)
                {
                    var work = new { sessions = sessions.Snapshot(), github = gh.Snapshot() };
                    var json = JsonSerializer.Serialize(work, opts);
                    if (json != lastWork) { lastWork = json; await Send("work", work); }
                }
                var openApps = wm.GetOpenApps();
                var winJson = JsonSerializer.Serialize(openApps, opts);
                if (winJson != lastWindows) { lastWindows = winJson; await Send("windows", openApps); }
                next = now + 1000;
            }
            await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(5, next - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())), ct);
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
    finally
    {
        push.Emitted -= OnEmit;
        log.LogInformation("live stream closed ({Via})", via);
    }
});

// Claude Code PermissionRequest hook (local only): waits for Allow / Deny from the phone, prints nothing otherwise.
app.MapPost(ClaudeHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { input = (await JsonDocument.ParseAsync(req.Body)).RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
app.MapGet("/api/claude/hook", () => Results.Json(new { installed = ClaudeHook.Installed(), path = ClaudeHook.SettingsPath }));
app.MapPost("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.Configure(true, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.Configure(false, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// Permission prompts waiting for the phone (posted by the Claude Code hook, see ClaudeHook.cs).
app.MapGet("/api/approvals", (ApprovalStore a) => Results.Json(new { items = a.Snapshot() }));
app.MapPost("/api/approvals/{id}", (string id, string decision, ApprovalStore a) => a.Decide(id, decision) ? Results.Ok() : Results.NotFound());

// Output of a command widget (the command itself stays here).
app.MapGet("/api/widget/{page}/{widget}", (string page, string widget, bool? force, CommandRunner runner) =>
    runner.Get(page, widget, force == true) is { } r ? Results.Json(r) : Results.NotFound());

app.MapGet("/api/config", (ConfigStore cfg, HttpRequest req) =>
    Results.Json(new { version = cfg.Version, config = cfg.Get().ToPublic(req.Headers["X-PhoneBox-Device"].ToString()) }));

// Phones that have talked to this agent, with their settings (Settings › Phones).
app.MapGet("/api/phones", (ConfigStore cfg) =>
{
    var c = cfg.Get();
    var pairedDevice = PairingSecurityService.GetPairedDevice();
    var seen = PhoneRegistry.All().ToDictionary(p => p.Id);
    var ids = seen.Keys.Union(c.Phones.Select(p => p.Id));
    return Results.Json(ids.Select(id => new
    {
        id,
        model = seen.TryGetValue(id, out var s) ? s.Model : null,
        deviceName = string.Equals(pairedDevice?.DeviceId, id, StringComparison.OrdinalIgnoreCase) ? pairedDevice?.DeviceName : null,
        lastSeen = s?.LastSeen,
        via = s?.Via,
        webView = s?.WebView,
        webviewProblem = s is null ? null : WebViewDoctor.Diagnose(s.WebView, s.Model),
        name = c.Phones.FirstOrDefault(p => p.Id == id)?.Name,
        pages = c.Phones.FirstOrDefault(p => p.Id == id)?.Pages,
    }).OrderByDescending(p => p.lastSeen ?? 0));
});

app.MapGet("/api/art", (MediaMonitor media) =>
    media.Art is { } art ? Results.File(art.Bytes, art.Mime) : Results.NotFound());

app.MapPost("/api/media/{action}", async (string action, long? ms, MediaMonitor media, ControlDeck deck, CancellationToken ct) =>
{
    var outcome = await deck.RunWithMediaFocusAsync(async token =>
    {
        var sysSnapshot = media.Snapshot();
        if (await deck.TryControlRadioMediaCoreAsync(action, sysSnapshot, token) is { } radioHandled)
            return (Ok: radioHandled, Media: deck.EffectiveMedia(media.Snapshot()));
        var starting = action is "next" or "prev" || (action == "playpause" && sysSnapshot?.Playing != true);
        var ok = await media.Control(action, ms);
        if (ok && starting) deck.StopAllRadios();
        return (Ok: ok, Media: deck.EffectiveMedia(media.Snapshot()));
    }, ct);
    return outcome.Ok ? Results.Json(new { ok = true, media = outcome.Media }) : Results.BadRequest();
});

app.MapGet("/api/windows", (WindowManager wm) => Results.Json(wm.GetOpenApps()));

app.MapPost("/api/windows/activate", async (HttpRequest req, WindowManager wm) =>
{
    long? handle = null;
    string? name = req.Query["name"];
    if (long.TryParse(req.Query["handle"], out var qh)) handle = qh;
    else if (req.HasJsonContentType())
    {
        try
        {
            var body = await req.ReadFromJsonAsync<WindowActivateRequest>();
            handle = body?.Handle;
        }
        catch { }
    }
    bool ok;
    if (handle is not null) ok = wm.Activate(handle.Value);
    else if (!string.IsNullOrWhiteSpace(name)) ok = wm.ActivateApp(name);
    else ok = false;
    return Results.Json(new { ok });
});

app.MapPost("/api/windows/close", (HttpRequest req, WindowManager wm) =>
{
    long.TryParse(req.Query["handle"], out var handle);
    string? name = req.Query["name"];
    var ok = wm.Close(handle, name);
    return Results.Json(new { ok });
});

app.MapGet("/api/volume", (AudioControl audio) => Results.Json(audio.Current()));

app.MapPost("/api/volume", (int? level, string? op, AudioControl audio) =>
{
    var ok = op switch
    {
        "mute" => audio.ToggleMute(),
        "up" => audio.Step(+5),
        "down" => audio.Step(-5),
        _ when level is { } l => audio.SetVolume(l),
        _ => false,
    };
    return ok ? Results.Json(audio.Current()) : Results.BadRequest();
});

app.MapGet("/api/brightness", (BrightnessControl brightness) => Results.Json(brightness.Current()));

app.MapPost("/api/brightness", async (HttpRequest req, BrightnessControl brightness) =>
{
    int? level = null;
    string? op = req.Query["op"].FirstOrDefault();
    if (int.TryParse(req.Query["level"].FirstOrDefault(), out var lq)) level = lq;
    int? step = int.TryParse(req.Query["step"].FirstOrDefault(), out var sq) ? sq : null;

    if (req.HasJsonContentType())
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(req.Body);
            if (doc.RootElement.TryGetProperty("level", out var lp) && lp.TryGetInt32(out var li)) level = li;
            if (doc.RootElement.TryGetProperty("op", out var opp)) op = opp.GetString();
            if (doc.RootElement.TryGetProperty("step", out var sp) && sp.TryGetInt32(out var si)) step = si;
        }
        catch { }
    }

    var delta = step ?? 5;
    var ok = op switch
    {
        "up" => brightness.Step(+delta),
        "down" => brightness.Step(-delta),
        _ when level is { } l => brightness.SetBrightness(l),
        _ => false,
    };
    return ok ? Results.Json(brightness.Current()) : Results.BadRequest();
});

app.MapGet("/api/quotas", (QuotaMonitor q) => Results.Json(new { providers = q.Snapshot(), overview = q.Overview() }));

app.MapGet("/api/work", (SessionMonitor s, GitHubMonitor gh) => Results.Json(new
{
    sessions = s.Snapshot(),
    github = gh.Snapshot(),
}));

app.MapGet("/api/proxy", (string? url, CancellationToken ct) => WidgetFeedProxy.FetchAsync(url, ct));

app.MapGet("/api/procs", (ProcessMonitor procs, int? top) =>
{
    var all = procs.Snapshot();
    return Results.Json(new { total = all.Sum(g => g.Count), groupCount = all.Count, groups = all.Take(Math.Clamp(top ?? 40, 1, 200)) });
});

app.MapGet("/api/procs/icon", (string name, ProcessMonitor procs) =>
    procs.Icon(name) is { } png ? Results.File(png, "image/png") : Results.NotFound());

app.MapGet("/api/procs/detail", (string name, ProcessMonitor procs) => Results.Json(procs.Detail(name)));

// ?name=X ends every instance of X; ?pid=N ends one process together with its children.
app.MapPost("/api/procs/kill", (string? name, int? pid, ProcessMonitor procs, ConfigStore cfg) =>
{
    if (!cfg.Get().AllowKill())
        return Results.Json(new KillResult(0, 0, "Terminating processes is disabled in the settings"), statusCode: 403);
    var r = pid is { } id ? procs.KillPid(id) : procs.Kill(name ?? "");
    return r.Killed > 0 ? Results.Json(r) : Results.Json(r, statusCode: 409);
});

app.MapPost("/api/run/{id}", (string id, ConfigStore cfg, PushStore push, AudioControl audio, ILogger<Program> log) =>
{
    var result = Shortcuts.Run(cfg.Get(), id, log, push, audio);
    return result is null ? Results.Ok() : Results.Problem(result);
});

// --- Files & Media Transfer ---
app.MapPost("/api/files/upload", async (HttpRequest req, FileTransferService files) =>
{
    if (!req.HasFormContentType) return Results.BadRequest(new { error = "Form data expected" });
    var form = await req.ReadFormAsync();
    var dev = req.Headers["X-PhoneBox-Device"].ToString();
    var saved = await files.SaveFilesAsync(form.Files, dev);
    return Results.Json(new { ok = true, count = saved.Count, files = saved, folder = files.DestinationFolder });
});

// Android WebView's native bridge sends JSON bodies, so this bounded route complements multipart uploads.
app.MapPost("/api/files/upload-base64", async (HttpRequest req, FileTransferService files, CancellationToken ct) =>
{
    if (req.ContentLength is > 29_000_000) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    FileUploadRequest? body;
    try { body = await req.ReadFromJsonAsync<FileUploadRequest>(ct); }
    catch (JsonException) { return Results.BadRequest(new { error = "Invalid upload payload" }); }
    if (body is null || string.IsNullOrWhiteSpace(body.Data)) return Results.BadRequest(new { error = "File data is required" });
    try
    {
        var path = await files.SaveBase64Async(body.Name ?? "", body.Data, body.Device);
        return Results.Json(new { ok = true, file = Path.GetFileName(path), folder = files.DestinationFolder });
    }
    catch (InvalidDataException ex) { return Results.BadRequest(new { error = ex.Message }); }
});

app.MapPost("/api/files/open", (string? path, FileTransferService files) =>
{
    FileTransferService.OpenFolderAndSelect(path ?? files.DestinationFolder);
    return Results.Ok();
});

app.MapGet("/api/files/open", (string? path, FileTransferService files) =>
{
    FileTransferService.OpenFolderAndSelect(path ?? files.DestinationFolder);
    return Results.Content("<html><body><script>window.close();</script><p>Opening folder on PC...</p></body></html>", "text/html");
});

// --- Remote Input (Mouse, Keys, Text) ---
app.MapPost("/api/input/mouse", async (HttpRequest req, RemoteInputService input) =>
{
    var payload = await req.ReadFromJsonAsync<MouseInputPayload>() ?? new();
    input.HandleMouse(payload);
    return Results.Ok();
});

app.MapPost("/api/input/key", async (HttpRequest req, RemoteInputService input) =>
{
    var payload = await req.ReadFromJsonAsync<KeyInputPayload>() ?? new();
    input.HandleKey(payload);
    return Results.Ok();
});

app.MapPost("/api/input/text", async (HttpRequest req, RemoteInputService input) =>
{
    var payload = await req.ReadFromJsonAsync<TextInputPayload>() ?? new();
    input.HandleText(payload.Text);
    return Results.Ok();
});

// --- Signature ---
app.MapPost("/api/signature/save", async (HttpRequest req, SignatureService sig) =>
{
    var doc = await req.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
    var b64 = doc?["image"]?.ToString() ?? "";
    var path = sig.SaveSignature(b64, out var name);
    return Results.Json(new { ok = true, file = name, path });
});

app.MapPost("/api/signature/paste", async (HttpRequest req, SignatureService sig) =>
{
    var doc = await req.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
    var b64 = doc?["image"]?.ToString() ?? "";
    var ok = sig.PasteSignature(b64);
    return Results.Json(new { ok });
});

// --- Screen Capture & Record ---
app.MapPost("/api/capture/screenshot", (ScreenCaptureService cap) =>
{
    var path = cap.TakeScreenshot(out var name);
    return Results.Json(new { ok = true, file = name, path });
});

app.MapGet("/api/capture/record/status", (ScreenCaptureService cap) => Results.Json(cap.GetRecordStatus()));
app.MapPost("/api/capture/record/start", (ScreenCaptureService cap) => Results.Json(new { ok = cap.StartRecording() }));
app.MapPost("/api/capture/record/pause", (ScreenCaptureService cap) => Results.Json(new { ok = cap.PauseRecording() }));
app.MapPost("/api/capture/record/resume", (ScreenCaptureService cap) => Results.Json(new { ok = cap.ResumeRecording() }));
app.MapPost("/api/capture/record/stop", (ScreenCaptureService cap) => Results.Json(new { ok = true, path = cap.StopRecording() }));

// --- Real-Time Mirror (Full Screen + PC Camera) ---
app.MapGet("/api/mirror/status", async (MirrorService mirror, CancellationToken ct) =>
    Results.Json(await mirror.GetStatusAsync(ct)));

app.MapPost("/api/mirror/screen/start", (MirrorService mirror) =>
{
    mirror.StartScreen();
    return Results.Json(new { ok = true });
});

app.MapPost("/api/mirror/screen/stop", (MirrorService mirror) =>
{
    mirror.StopScreen();
    return Results.Json(new { ok = true });
});

app.MapGet("/api/mirror/screen", async (int? maxW, int? q, MirrorService mirror, HttpContext ctx, CancellationToken ct) =>
{
    var frame = await mirror.CaptureScreenFrameAsync(maxW ?? 1280, q ?? 65, ct);
    if (!frame.Ok || frame.Bytes is null)
        return Results.Json(new { ok = false, error = frame.Error ?? "Screen unavailable" }, statusCode: frame.StatusCode);
    ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    return Results.Bytes(frame.Bytes, "image/jpeg");
});

app.MapPost("/api/mirror/camera/start", async (MirrorService mirror, CancellationToken ct) =>
{
    var res = await mirror.StartCameraAsync(ct);
    return res.Ok
        ? Results.Json(new { ok = true, cameraName = res.CameraName })
        : Results.Json(new { ok = false, cameraName = res.CameraName, error = res.Error ?? "Could not open PC camera." }, statusCode: 503);
});

app.MapPost("/api/mirror/camera/stop", async (MirrorService mirror) =>
{
    await mirror.StopCameraAsync();
    return Results.Json(new { ok = true });
});

app.MapGet("/api/mirror/camera", async (MirrorService mirror, HttpContext ctx, CancellationToken ct) =>
{
    var frame = await mirror.GetCameraFrameAsync(ct);
    if (!frame.Ok || frame.Bytes is null)
        return Results.Json(new { ok = false, error = frame.Error ?? "Camera unavailable" }, statusCode: frame.StatusCode);
    ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    return Results.Bytes(frame.Bytes, "image/jpeg");
});

// --- Power & Unlock ---
app.MapPost("/api/power/sleep", (PowerService pwr) => { pwr.Sleep(); return Results.Ok(); });
app.MapPost("/api/power/wakeup", (PowerService pwr) => { pwr.Wakeup(); return Results.Ok(); });
app.MapPost("/api/power/unlock", async (HttpRequest req, PowerService pwr) =>
{
    var body = await req.ReadFromJsonAsync<UnlockPayload>();
    pwr.Unlock(body?.Pin);
    return Results.Ok();
});
app.MapPost("/api/power/lock", (PowerService pwr) => { pwr.Lock(); return Results.Ok(); });
app.MapPost("/api/power/restart", (PowerService pwr) => { pwr.Restart(); return Results.Ok(); });
app.MapPost("/api/power/shutdown", (PowerService pwr) => { pwr.Shutdown(); return Results.Ok(); });
app.MapPost("/api/power/hibernate", (PowerService pwr) => { pwr.Hibernate(); return Results.Ok(); });

// --- Universal Clipboard ---
app.MapGet("/api/clipboard", (ClipboardSyncService clip) => Results.Json(clip.GetHistory()));
app.MapPost("/api/clipboard", async (HttpRequest req, ClipboardSyncService clip) =>
{
    var doc = await req.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
    var type = doc?["type"]?.ToString() ?? "text";
    var content = doc?["content"]?.ToString() ?? "";
    clip.SetFromPhone(type, content);
    return Results.Ok();
});

// --- Pairing & Devices Activity ---
app.MapGet("/api/pair/qr", (bool? refresh, PairingSecurityService pair, ConfigStore cfg) =>
    Results.Json(pair.GetRotatingQrPayload(cfg, lanCfg.Port, refresh == true, lanActive: lanCert is not null)));
app.MapGet("/api/devices/activity", () => Results.Json(PairingSecurityService.GetRecentActivities()));
app.MapGet("/api/devices/current", () => Results.Json(new { paired = PairingSecurityService.GetPairedDevice() }));
app.MapPost("/api/devices/unlink", () =>
{
    PairingSecurityService.UnlinkDevice();
    return Results.Ok(new { ok = true });
});
app.MapPost("/api/devices/pair", async (HttpRequest req, PairingSecurityService pair, ConfigStore cfg) =>
{
    using var reader = new StreamReader(req.Body);
    var body = await reader.ReadToEndAsync();
    var doc = JsonDocument.Parse(body).RootElement;
    var token = doc.TryGetProperty("token", out var tp) ? tp.GetString() ?? "" : "";
    var id = doc.TryGetProperty("deviceId", out var ip) ? ip.GetString() ?? "" : "";
    var name = doc.TryGetProperty("deviceName", out var np) ? np.GetString() ?? "Phone" : "Phone";
    var model = doc.TryGetProperty("model", out var mp) ? mp.GetString() ?? "" : "";

    if (string.IsNullOrWhiteSpace(id))
        return Results.BadRequest(new { ok = false, error = "Missing device identifier" });

    if (!pair.VerifyRotatingToken(token))
        return Results.BadRequest(new { ok = false, error = "Invalid or expired QR pairing token" });

    var ipStr = req.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    var route = req.HttpContext.Connection.LocalPort == Port ? "USB" : "Wi-Fi";
    if (!PairingSecurityService.PairDevice(id, name, model, route, ipStr))
    {
        return Results.Json(new
        {
            ok = false,
            error = "Another phone is already connected to this PC. Unlink it on the PC first."
        }, statusCode: StatusCodes.Status409Conflict);
    }

    var lan = cfg.Get().Lan;
    var pin = lanCert is not null ? Lan.Fingerprint(lanCert) : "";
    return Results.Ok(new
    {
        ok = true,
        pcName = PairingSecurityService.PcDisplayName,
        port = lanCert is not null ? lanCfg.Port : Port,
        lanToken = lan.Token ?? "",
        pin,
        hosts = Lan.Addresses(),
        device = PairingSecurityService.GetPairedDevice()
    });
});

// --- Folder Selection on PC ---
app.MapPost("/api/folders/choose", () =>
{
#if WINDOWS
    string? selected = null;
    var thread = new Thread(() =>
    {
        try
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select a folder to pin to your HyperDesk dock",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false
            };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                selected = dlg.SelectedPath;
            }
        }
        catch { }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join(30000);

    if (!string.IsNullOrEmpty(selected))
    {
        var name = Path.GetFileName(selected);
        if (string.IsNullOrEmpty(name)) name = selected;
        PairingSecurityService.LogActivity("Folders", $"Selected folder '{name}' on PC ({selected})");
        return Results.Ok(new { ok = true, path = selected, name });
    }
#endif
    return Results.Ok(new { ok = false, error = "Folder selection cancelled or not available" });
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    app.Logger.LogInformation("HyperDesk agent {Version} ready on http://127.0.0.1:{Port} (config: {Path})", AppPaths.Version, Port, configPath);
    if (lanCert is not null)
        app.Logger.LogInformation("Wi-Fi / LAN listener active on https://0.0.0.0:{LanPort} ({Hosts})", lanCfg.Port, string.Join(", ", Lan.Addresses()));
    else
        app.Logger.LogWarning("Wi-Fi / LAN listener is disabled (lan.enabled = false); phone Wi-Fi pairing requires enabling LAN and restarting.");
    if (!args.Contains("--tray") && !args.Contains("--no-browser") && !args.Contains("--restart"))
    {
#if WINDOWS
        Tray.OpenAppWindow(endpoint.SettingsUrl);
#else
        if (!PairingSecurityService.HasPairedDevice())
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(endpoint.SettingsUrl) { UseShellExecute = true }); } catch { }
        }
#endif
    }
    Task.Run(() =>
    {
        try { app.Services.GetRequiredService<SystemAppsProvider>().GetApps(); } catch { }
    });
});

app.Run();

// Restart requested from the settings page (e.g. Wi-Fi turned on): hand over to a fresh instance.
single.ReleaseMutex();
single.Dispose();
if (AppRestart.Requested && Environment.ProcessPath is { } exe)
    System.Diagnostics.Process.Start(AppRestart.StartInfo(exe, args));

static void AddMonitor<T>(IServiceCollection s) where T : class, IHostedService
{
    s.AddSingleton<T>();
    s.AddHostedService(sp => sp.GetRequiredService<T>());
}

sealed record FileUploadRequest(string? Name, string? Data, string? Device);
