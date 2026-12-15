using System.Diagnostics;
using static KnobAssist.ActionType;

namespace KnobAssist;

/// <summary>Turns knob key events into the configured actions. Lives on the UI thread.</summary>
public sealed class Engine : IDisposable
{
    public AppConfig Config;
    public readonly RawHid Raw;
    readonly KeyboardHook _hook = new();
    readonly Control _ui;
    readonly HashSet<int> _swallowUp = new();
    long _lastBrightness;
    string _fgExe = "";
    long _fgTick;

    /// <summary>Raised for every trigger key the hook sees: (slot, vk, deviceKey or null, ignored, mode that handled it).</summary>
    public event Action<Slot, int, string, bool, Mode> KnobEvent;
    public event Action<string> Osd;
    /// <summary>Config changed outside the settings page (mode cycle, tray menu).</summary>
    public event Action ConfigChanged;
    /// <summary>A level the HUD can show: ("brightness", 0-100).</summary>
    public event Action<string, int> LevelChanged;

    /// <summary>VID/PID key of the keyboard that owns the knob, once known.</summary>
    public string KnobDevice { get; private set; }
    public string KnobDeviceName { get; private set; }

    public void NoteKnobDevice(string device)
    {
        if (string.IsNullOrEmpty(device) || device == "unknown" || device == KnobDevice) return;
        KnobDevice = device;
        KnobDeviceName = RawHid.Describe(device);
    }

    public void ReplaceConfig(AppConfig cfg)
    {
        cfg.Transient = Config.Transient;
        Config = cfg;
        Config.Save();
        ConfigChanged?.Invoke();
    }

    public void RaiseConfigChanged() => ConfigChanged?.Invoke();

    /// <summary>When set, the next key press is captured for "learn trigger" and NOT acted on.</summary>
    public Action<int, string> Learn;

    public Engine(AppConfig cfg, Control ui)
    {
        Config = cfg;
        _ui = ui;
        Raw = new RawHid();
        _hook.Handler = OnKey;
        Brightness.Changed += v => _ui.BeginInvoke(() =>
        {
            Hud?.Invoke("Brightness", v);
            LevelChanged?.Invoke("brightness", v);
        });
        // Known keyboard? Look for an AK820 by its HID product name.
        NoteKnobDevice(RawHid.FindByProduct("AK820"));
    }

    /// <summary>HUD request: (title, level 0-100 or -1 for none).</summary>
    public event Action<string, int> Hud;
    /// <summary>Mode switch for the HUD: (all mode names, new index, direction +1/-1).</summary>
    public event Action<string[], int, int> HudMode;

    public bool Start() => _hook.Install();

    Slot? SlotOf(int vk)
    {
        if (vk == Config.TriggerRight) return Slot.TurnRight;
        if (vk == Config.TriggerLeft) return Slot.TurnLeft;
        if (vk == Config.TriggerPress) return Slot.Press;
        return null;
    }

    // ---------------- key recorder ----------------
    /// <summary>A recorded key: combo token string, printable char (or null), ms since the previous key.</summary>
    public record Recorded(string Combo, string Char, int GapMs);

    /// <summary>While set, every physical key is swallowed and reported as a combo.</summary>
    public Action<Recorded> Recorder;
    readonly HashSet<int> _recMods = new();
    int _recLoneMod;
    long _recLast;

    public void StartRecording(Action<Recorded> onKey)
    {
        _recMods.Clear(); _recLoneMod = 0; _recLast = 0;
        Recorder = onKey;
    }

    public void StopRecording() { Recorder = null; _recMods.Clear(); }

    bool OnRecordKey(int vk, bool down)
    {
        int mod = KeyNames.Modifier(vk);
        if (mod != 0)
        {
            if (down) { if (_recMods.Add(mod)) _recLoneMod = _recMods.Count == 1 ? mod : 0; }
            else
            {
                _recMods.Remove(mod);
                // A modifier pressed and released alone (e.g. just Win) is a combo of its own.
                if (_recLoneMod == mod) { _recLoneMod = 0; Emit(new List<int> { mod }, null); }
            }
            return true;
        }
        if (!down) return true;
        _recLoneMod = 0;
        var keys = new List<int>();
        foreach (int m in new[] { 0x11, 0x12, 0x10, 0x5B }) if (_recMods.Contains(m)) keys.Add(m);
        keys.Add(vk);
        bool plain = _recMods.Count == 0 || (_recMods.Count == 1 && _recMods.Contains(0x10));
        string ch = plain ? KeyNames.Char(vk, _hook.LastScan, _recMods.Contains(0x10)) : null;
        Emit(keys, ch);
        return true;
    }

    void Emit(List<int> keys, string ch)
    {
        var tokens = keys.Select(KeyNames.Token).ToList();
        if (tokens.Any(t => t == null)) return;
        long now = Environment.TickCount64;
        int gap = _recLast == 0 ? 0 : (int)Math.Min(60000, now - _recLast);
        _recLast = now;
        var r = new Recorded(string.Join("+", tokens), ch, gap);
        _ui.BeginInvoke(() => Recorder?.Invoke(r));
    }

    // Runs inside the low-level hook: must stay fast. Real work is posted to the UI loop.
    bool OnKey(int vk, bool down, bool injected)
    {
        if (Recorder != null)
        {
            // Safety: a recorder left on for 2 idle minutes turns itself off, so the keyboard never stays captured.
            if (_recLast != 0 && Environment.TickCount64 - _recLast > 120_000) StopRecording();
            else return OnRecordKey(vk, down);
        }
        if (Learn != null)
        {
            if (!down) return _swallowUp.Remove(vk);
            if (vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5) return false;
            long t0 = Environment.TickCount64;
            _swallowUp.Add(vk);
            _ui.BeginInvoke(async () =>
            {
                await Task.Delay(60); // let WM_INPUT arrive so we know the device
                var hit = Raw.LatestSince(t0 - 80);
                var cb = Learn; Learn = null;
                cb?.Invoke(vk, hit?.DeviceKey);
            });
            return true;
        }

        var slot = SlotOf(vk);
        if (slot == null || Config.Paused) return false;
        if (!down) return _swallowUp.Remove(vk);

        _swallowUp.Add(vk);
        long tick = Environment.TickCount64;
        _ui.BeginInvoke(() => Dispatch(slot.Value, vk, tick, injected));
        return true;
    }

    /// <summary>Link of the last knob event, for the settings page (null until the knob is used).</summary>
    public RawHid.Link? LastLink { get; private set; }

    async void Dispatch(Slot slot, int vk, long tick, bool injected)
    {
        var inputs = Config.In;
        RawHid.Hit hit = null;
        if (!inputs.AllowsAll)
        {
            // Raw input for the same key can arrive just after the hook fires; wait briefly.
            hit = Raw.LatestSince(tick - 80);
            if (hit == null) { await Task.Delay(35); hit = Raw.LatestSince(tick - 80); }
            // No raw report (e.g. a key another program injected) counts as "another keyboard".
            var link = hit?.Link ?? RawHid.Link.Other;
            LastLink = link;
            if (!inputs.Allows(link))
            {
                Send.Tap(vk); // an input that's turned off: give the key back to Windows untouched
                KnobEvent?.Invoke(slot, vk, hit?.DeviceKey, true, null);
                return;
            }
        }
        var mode = CurrentMode();
        Run(mode.Get(slot), vk);
        if (hit == null && KnobEvent != null)
        {
            // Every input on: act at once, then look up the source for the settings window.
            await Task.Delay(40);
            hit = Raw.LatestSince(tick - 80);
            LastLink = hit?.Link ?? RawHid.Link.Other;
        }
        if (KnobDevice == null && hit?.Link is not null and not RawHid.Link.Other) NoteKnobDevice(hit.DeviceKey);
        KnobEvent?.Invoke(slot, vk, hit?.DeviceKey, false, mode);
    }

    public Mode CurrentMode()
    {
        var exe = ForegroundExe();
        foreach (var m in Config.Modes)
            if (m.MatchesApp(exe)) return m;
        Config.ActiveMode = Math.Clamp(Config.ActiveMode, 0, Config.Modes.Count - 1);
        return Config.Modes[Config.ActiveMode];
    }

    string ForegroundExe()
    {
        long now = Environment.TickCount64;
        if (now - _fgTick < 250) return _fgExe;
        _fgTick = now;
        try
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
            using var p = Process.GetProcessById((int)pid);
            _fgExe = p.ProcessName;
        }
        catch { _fgExe = ""; }
        return _fgExe;
    }

    public void Run(KnobAction a, int originalVk)
    {
        int n = Math.Max(1, a.Amount);
        switch (a.Type)
        {
            case None: break;
            case PassThrough: Send.Tap(originalVk); break;
            case VolumeUp: Send.Tap(0xAF, n); break;
            case VolumeDown: Send.Tap(0xAE, n); break;
            case Mute: Send.Tap(0xAD); break;
            case ScrollUp: Send.Wheel(120 * n, false); break;
            case ScrollDown: Send.Wheel(-120 * n, false); break;
            case ScrollRight: Send.Wheel(120 * n, true); break;
            case ScrollLeft: Send.Wheel(-120 * n, true); break;
            case ZoomIn: for (int i = 0; i < n; i++) Send.CtrlWheel(120); break;
            case ZoomOut: for (int i = 0; i < n; i++) Send.CtrlWheel(-120); break;
            case BrightnessUp: StepBrightness(n); break;
            case BrightnessDown: StepBrightness(-n); break;
            case MediaPlayPause: Send.Tap(0xB3); break;
            case MediaNext: Send.Tap(0xB0); break;
            case MediaPrev: Send.Tap(0xB1); break;
            case KeyCombo:
                if (KeyNames.TryParseCombo(a.Text, out var vks))
                    for (int i = 0; i < n; i++) Send.Combo(vks);
                break;
            case RunCommand: RunShell(a.Text); break;
            case NextMode: SwitchMode(+1); break;
            case PrevMode: SwitchMode(-1); break;
            case Macro:
                var m = Config.Macros.FirstOrDefault(x => x.Id == a.Text);
                if (m != null) RunMacro(m, n);
                break;
        }
    }

    /// <summary>
    /// Actions the settings preview dial may run for real: system levels and mode changes.
    /// Anything that sends input or launches programs (scroll, zoom, keys, macros, commands,
    /// media keys) is only shown in the preview, so it never lands in the settings window.
    /// </summary>
    public static bool RunsInPreview(ActionType t) =>
        t is VolumeUp or VolumeDown or Mute or BrightnessUp or BrightnessDown or NextMode or PrevMode;

    /// <summary>Run a mode's action from the preview dial, if it is one that may run there.</summary>
    public bool Perform(int modeIndex, Slot slot)
    {
        if (modeIndex < 0 || modeIndex >= Config.Modes.Count) return false;
        var a = Config.Modes[modeIndex].Get(slot);
        if (!RunsInPreview(a.Type)) return false;
        Run(a, 0);
        return true;
    }

    // ---------------- macros ----------------
    readonly HashSet<string> _running = new();
    public event Action<string, bool> MacroState; // (id, running)

    public void RunMacro(MacroDef macro, int times = 1, int startDelayMs = 0)
    {
        lock (_running) if (!_running.Add(macro.Id)) return; // already running: ignore re-triggers
        var steps = macro.Steps.Select(s => new MacroStep { Kind = s.Kind, Value = s.Value, Ms = s.Ms }).ToList();
        string id = macro.Id;
        _ui.BeginInvoke(() => MacroState?.Invoke(id, true));
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (startDelayMs > 0) Thread.Sleep(startDelayMs);
                for (int r = 0; r < Math.Max(1, times); r++)
                    foreach (var s in steps) RunStep(s);
            }
            catch { }
            finally
            {
                lock (_running) _running.Remove(id);
                _ui.BeginInvoke(() => MacroState?.Invoke(id, false));
            }
        });
    }

    static void RunStep(MacroStep s)
    {
        switch (s.Kind)
        {
            case StepKind.Keys:
                if (KeyNames.TryParseCombo(s.Value, out var vks)) Send.Combo(vks);
                Thread.Sleep(15); // let the target app see separate key events
                break;
            case StepKind.Text: Send.Text(s.Value); Thread.Sleep(15); break;
            case StepKind.Delay: Thread.Sleep(Math.Clamp(s.Ms, 0, 60_000)); break;
            case StepKind.Command: RunShell(s.Value); break;
        }
    }

    void StepBrightness(int delta)
    {
        long now = Environment.TickCount64;
        if (now - _lastBrightness > 3000) Brightness.Invalidate(); // user may have changed it elsewhere
        _lastBrightness = now;
        Brightness.Step(delta);
    }

    public void SwitchMode(int dir)
    {
        int c = Config.Modes.Count;
        Config.ActiveMode = ((Config.ActiveMode + dir) % c + c) % c;
        Config.Save();
        Osd?.Invoke($"Mode  ·  {Config.Modes[Config.ActiveMode].Name}");
        HudMode?.Invoke(Config.Modes.Select(m => m.Name).ToArray(), Config.ActiveMode, dir);
        ConfigChanged?.Invoke();
    }

    static void RunShell(string cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return;
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmd)
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { }
    }

    public void Dispose()
    {
        _hook.Dispose();
        Raw.Dispose();
    }
}
