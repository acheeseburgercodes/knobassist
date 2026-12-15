using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace KnobAssist;

/// <summary>Settings window: a WebView2 page (ui/*) talking to the engine over JSON messages.</summary>
public sealed class MainForm : Form
{
    const string Origin = "https://knobassist.ui/";
    readonly Engine _engine;
    readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    readonly string _shotPath;
    bool _ready;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public MainForm(Engine engine, string shotPath = null)
    {
        _engine = engine;
        _shotPath = shotPath;
        AppTheme.Mode = engine.Config.Appearance ?? "System";
        Text = "KnobAssist";
        Icon = TrayIcon.Make();
        ClientSize = ShotSize ?? new Size(1000, 680);
        MinimumSize = new Size(720, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Dark ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247);
        _web.DefaultBackgroundColor = BackColor;
        Controls.Add(_web);

        _engine.KnobEvent += OnKnob;
        _engine.ConfigChanged += PushConfig;
        _engine.LevelChanged += OnLevel;
        _engine.MacroState += OnMacroState;
        if (Program.Lights != null) Program.Lights.Levels += OnLevels;
        SystemEvents.UserPreferenceChanged += OnTheme;
        _ = InitAsync();
    }

    public static string ThemeOverride, StartPage;
    public static Size? ShotSize;
    public event Action ShotDone;

    static bool Dark => ThemeOverride != null ? ThemeOverride == "dark" : AppTheme.Dark;

    /// <summary>Apply the appearance choice to the page (prefers-color-scheme), title bar and window.</summary>
    void ApplyTheme()
    {
        BackColor = Dark ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247);
        ApplyChrome();
        var core = _web.CoreWebView2;
        if (core == null) return;
        core.Profile.PreferredColorScheme = ThemeOverride != null || AppTheme.Mode != "System"
            ? (Dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light)
            : CoreWebView2PreferredColorScheme.Auto;
    }

    // Title bar blends into the window, like a unified toolbar.
    void ApplyChrome()
    {
        if (!IsHandleCreated) return;
        int dark = Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        var c = Dark ? Color.FromArgb(22, 22, 24) : Color.FromArgb(236, 236, 240);
        int bgr = c.R | (c.G << 8) | (c.B << 16);
        Native.DwmSetWindowAttribute(Handle, 35, ref bgr, 4);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }

    void OnTheme(object s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && IsHandleCreated) BeginInvoke(ApplyTheme);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyChrome();
    }

    async Task InitAsync()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KnobAssist", "WebView2");
        var env = await CoreWebView2Environment.CreateAsync(null, data,
            new CoreWebView2EnvironmentOptions("--disable-features=msSmartScreenProtection"));
        await _web.EnsureCoreWebView2Async(env);
        var core = _web.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = false;
        s.AreDefaultContextMenusEnabled = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;

        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += ServeResource;
        core.NewWindowRequested += (_, a) => a.Handled = true;
        core.NavigationStarting += (_, a) => { if (!a.Uri.StartsWith(Origin)) a.Cancel = true; };
        core.WebMessageReceived += OnMessage;
        ApplyTheme();
        core.Navigate(Origin + "index.html" + (StartPage != null ? "#" + Uri.EscapeDataString(StartPage) : ""));
    }

    void ServeResource(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var name = "ui/" + new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        var env = _web.CoreWebView2.Environment;
        if (stream == null) { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
        var type = Path.GetExtension(name) switch
        {
            ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8", ".svg" => "image/svg+xml", _ => "application/octet-stream"
        };
        const string csp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:";
        e.Response = env.CreateWebResourceResponse(stream, 200, "OK",
            $"Content-Type: {type}\r\nContent-Security-Policy: {csp}\r\nCache-Control: no-store");
    }

    // ---------------- host -> page ----------------
    void Post(object msg)
    {
        if (!_ready || IsDisposed) return;
        _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, Json));
    }

    void PushInit()
    {
        var actions = Enum.GetValues<ActionType>().Select(t => new
        {
            id = t.ToString(), label = ActionInfo.Label(t), unit = ActionInfo.Unit(t),
            hint = ActionInfo.TextHint(t), amount = ActionInfo.DefaultAmount(t), group = ActionInfo.Group(t),
            repeats = ActionInfo.Repeats(t)
        });
        var layout = new
        {
            width = LedLayout.Width, height = LedLayout.Height,
            keys = LedLayout.Keys.Select(k => new { label = k.Label, led = k.Led, x = k.X, y = k.Y, w = k.W })
        };
        Post(new { type = "init", config = _engine.Config, actions, autostart = AutoStart, device = DeviceInfo(), triggers = TriggerNames(), settingsPath = AppConfig.FilePath, layout });
    }

    object DeviceInfo()
    {
        _ = _engine.Config.In; // make sure the page always gets an inputs object
        return new
        {
            key = _engine.KnobDevice, name = _engine.KnobDeviceName,
            connected = RawHid.ConnectedLinks().Select(l => l.ToString()).ToArray(),
            last = _engine.LastLink?.ToString()
        };
    }

    object TriggerNames() => new[]
    {
        KeyNames.Name(_engine.Config.TriggerRight), KeyNames.Name(_engine.Config.TriggerLeft), KeyNames.Name(_engine.Config.TriggerPress)
    };

    void PushConfig() => Post(new { type = "config", config = _engine.Config, device = DeviceInfo(), triggers = TriggerNames() });

    void OnKnob(Slot slot, int vk, string device, bool ignored, Mode mode)
    {
        Post(new
        {
            type = "knob", slot = (int)slot, key = KeyNames.Name(vk), device, ignored,
            mode = mode?.Name, modeIndex = mode == null ? -1 : _engine.Config.Modes.IndexOf(mode),
            action = mode == null ? null : ActionInfo.Describe(mode.Get(slot), _engine.Config), deviceInfo = DeviceInfo()
        });
    }

    void OnLevel(string kind, int value) => Post(new { type = "level", kind, value });

    // ---------------- page -> host ----------------
    void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode m;
        try { m = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        switch ((string)m?["type"])
        {
            case "ready":
                _ready = true;
                PushInit();
                if (_shotPath != null) _ = Shot();
                break;
            case "save":
                var cfg = m["config"].Deserialize<AppConfig>(Json);
                if (cfg?.Modes is { Count: > 0 })
                {
                    // The page already shows this state; don't echo it back mid-typing.
                    _engine.ConfigChanged -= PushConfig;
                    try { _engine.ReplaceConfig(cfg); }
                    finally { _engine.ConfigChanged += PushConfig; }
                    if ((cfg.Appearance ?? "System") != AppTheme.Mode) { AppTheme.Mode = cfg.Appearance ?? "System"; ApplyTheme(); }
                }
                break;
            case "learn": StartLearn(0); break;
            case "cancelLearn": _engine.Learn = null; Post(new { type = "learn", step = -1, cancelled = true }); break;
            case "resetTriggers":
                _engine.Config.TriggerRight = 0xAF; _engine.Config.TriggerLeft = 0xAE; _engine.Config.TriggerPress = 0xAD;
                _engine.Config.Save(); PushConfig();
                break;
            case "refreshDevice":
                Post(new { type = "device", device = DeviceInfo() });
                break;
            case "autostart":
                try { AutoStart = (bool)m["on"]; } catch { }
                Post(new { type = "autostart", on = AutoStart });
                break;
            case "perform":
                // The preview dial: run the shown mode's action for real.
                // Only system-level actions run; the page shows the rest in its preview window.
                _engine.Perform((int)m["mode"], (Slot)(int)m["slot"]);
                break;
            case "appearance":
                _engine.Config.Appearance = (string)m["value"] ?? "System";
                _engine.Config.Save();
                AppTheme.Mode = _engine.Config.Appearance;
                ApplyTheme();
                break;
            case "recordStart":
                bool single = (string)m["kind"] == "combo";
                _engine.StartRecording(r =>
                {
                    if (single)
                    {
                        _engine.StopRecording();
                        if (r.Combo == "esc") { Post(new { type = "recordEnd", cancelled = true }); return; }
                    }
                    Post(new { type = "recorded", combo = r.Combo, ch = r.Char, gap = r.GapMs });
                    if (single) Post(new { type = "recordEnd" });
                });
                break;
            case "recordStop":
                _engine.StopRecording();
                Post(new { type = "recordEnd" });
                break;
            case "lightsStatus":
                PostLightsStatus();
                break;
            case "soundMeter":
                _meter = (bool)m["on"];
                break;
            case "runMacro":
                var mac = _engine.Config.Macros.FirstOrDefault(x => x.Id == (string)m["id"]);
                if (mac != null) _engine.RunMacro(mac, 1, (int?)m["delay"] ?? 0);
                break;
        }
    }

    void OnMacroState(string id, bool running) => Post(new { type = "macro", id, running });

    // ---------------- lighting ----------------
    bool _meter;
    long _lastMeter;

    void PostLightsStatus()
    {
        var l = Program.Lights;
        Post(new
        {
            type = "lightsStatus",
            connected = l?.Connected ?? false,
            status = l?.Status ?? "Lighting is off in this run.",
            soundError = l?.SoundError,
            soundDevice = l?.SoundDevice
        });
    }

    void OnLevels(float level, float[] bands)
    {
        if (!_meter) return;
        long now = Environment.TickCount64;
        if (now - _lastMeter < 60) return; // ~16 updates/s is plenty for the page
        _lastMeter = now;
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => Post(new { type = "sound", level, bands }));
    }

    void StartLearn(int step)
    {
        Post(new { type = "learn", step });
        if (step > 2) { _engine.Config.Save(); PushConfig(); return; }
        _engine.Learn = (vk, device) =>
        {
            if (vk == 0x1B) { Post(new { type = "learn", step = -1, cancelled = true }); return; }
            if (step == 0) _engine.Config.TriggerRight = vk;
            else if (step == 1) _engine.Config.TriggerLeft = vk;
            else _engine.Config.TriggerPress = vk;
            _engine.NoteKnobDevice(device);
            Post(new { type = "learned", step, key = KeyNames.Name(vk) });
            StartLearn(step + 1);
        };
    }

    async Task Shot()
    {
        await Task.Delay(700);
        // Simulate a knob turn so the live figure shows a lit state.
        OnKnob(Slot.TurnRight, _engine.Config.TriggerRight, _engine.KnobDevice, false, _engine.CurrentMode());
        await Task.Delay(250);
        OnKnob(Slot.TurnRight, _engine.Config.TriggerRight, _engine.KnobDevice, false, _engine.CurrentMode());
        if (_engine.Config.Lighting.Mode == "Sound")
        {
            // Sample music-like bands so the screenshot shows the live view.
            var bands = Enumerable.Range(0, 16).Select(i => (float)Math.Clamp(0.95 - i * 0.045 + Math.Sin(i * 1.3) * 0.12, 0, 1)).ToArray();
            Post(new { type = "sound", level = 0.62f, bands });
            Post(new { type = "lightsStatus", connected = true, status = "Connected over the USB cable.", soundDevice = "Speakers (Realtek Audio)" });
        }
        await Task.Delay(600);
        try
        {
            var state = await Eval("(() => { const o = document.getElementById('pane-overlay'); return JSON.stringify({ op: o.style.opacity, html: o.innerHTML.slice(0, 120), err: window.__err || null }); })()");
            File.WriteAllText(_shotPath + ".txt", state);
        }
        catch { }
        using (var f = File.Create(_shotPath))
            await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
        ShotDone?.Invoke();
    }

    /// <summary>Test hook: run a script in the page (used by --shot).</summary>
    public Task<string> Eval(string js) => _web.CoreWebView2.ExecuteScriptAsync(js);

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _engine.Learn = null;
        _engine.StopRecording();
        _engine.MacroState -= OnMacroState;
        if (Program.Lights != null) Program.Lights.Levels -= OnLevels;
        _engine.KnobEvent -= OnKnob;
        _engine.ConfigChanged -= PushConfig;
        _engine.LevelChanged -= OnLevel;
        SystemEvents.UserPreferenceChanged -= OnTheme;
        base.OnFormClosed(e);
    }

    // ---------------- Start with Windows ----------------
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// Carry "Open at sign-in" over from the old name: the old Run entry pointed at
    /// KnobMapper.exe, which no longer exists after the rename.
    /// </summary>
    public static void MigrateAutoStart()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue("KnobMapper") is not string) return;
            k.DeleteValue("KnobMapper", false);
            k.SetValue("KnobAssist", $"\"{Environment.ProcessPath}\" --tray");
        }
        catch { }
    }

    static bool AutoStart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("KnobAssist") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("KnobAssist", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("KnobAssist", false);
        }
    }
}
