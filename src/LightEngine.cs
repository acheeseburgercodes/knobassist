using System.Text.Json;

namespace KnobAssist;

/// <summary>
/// Applies the Lighting settings to the keyboard. Two kinds of output:
///  * stored: a built-in effect or per-key colours, written once and kept by the keyboard;
///  * live: frames streamed ~20×/s (sound-reactive and one-colour starry), not stored.
/// The knob mode's colour is layered on top (indicator keys or the whole keyboard).
/// All keyboard I/O runs on one worker thread.
/// </summary>
public sealed class LightEngine : IDisposable
{
    readonly Func<AppConfig> _config;
    readonly Func<(Mode mode, int index)> _currentMode;
    readonly SoundListener _sound = new();
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _stop;
    KeyboardLights _kb;
    long _nextOpenTry;

    public string Status { get; private set; } = "Looking for the keyboard…";
    public bool Connected => _kb != null;
    public string SoundError => _sound.Error;
    public string SoundDevice => _sound.DeviceName;

    /// <summary>Live analysis for the settings page: (level, bands). Raised ~20×/s in Sound mode.</summary>
    public event Action<float, float[]> Levels;

    public LightEngine(Func<AppConfig> config, Func<(Mode, int)> currentMode = null)
    {
        _config = config;
        _currentMode = currentMode ?? (() =>
        {
            var c = _config();
            int i = Math.Clamp(c.ActiveMode, 0, Math.Max(0, c.Modes.Count - 1));
            return (c.Modes.Count > 0 ? c.Modes[i] : null, i);
        });
        _thread = new Thread(Run) { IsBackground = true, Name = "Lights" };
        _thread.Start();
    }

    /// <summary>Call after any config change; the worker works out whether the keyboard needs a write.</summary>
    public void Apply() => _wake.Set();

    public static bool IsLive(string mode) => mode is "Sound" or "Starry";

    /// <summary>Colour of the knob mode now in use (follows per-app modes too).</summary>
    public string CurrentModeColor()
    {
        var (m, i) = _currentMode();
        return LightingConfig.ColorOf(m, i);
    }

    // ---------------- worker ----------------

    void Run()
    {
        string appliedSig = null, pendingSig = null, soundSource = null;
        long pendingSince = 0, last = Environment.TickCount64;
        bool liveEntered = false;
        while (!_stop)
        {
            var cfg = _config().Lighting;
            bool live = IsLive(cfg.Mode);
            _wake.WaitOne(live && _kb != null ? 45 : 250);
            if (_stop) break;
            cfg = _config().Lighting;
            live = IsLive(cfg.Mode);

            try
            {
                if (_kb == null && cfg.Mode != "Keep" && Environment.TickCount64 >= _nextOpenTry)
                {
                    _kb = KeyboardLights.Open();
                    if (_kb == null) { Status = "Keyboard lighting not found. Connect it with the USB cable or the 2.4 GHz dongle."; _nextOpenTry = Environment.TickCount64 + 3000; }
                    else { Status = $"Connected over the {_kb.Connection}."; appliedSig = null; liveEntered = false; }
                }
                if (cfg.Mode == "Keep") Status = _kb != null ? $"Connected over the {_kb.Connection}." : "KnobAssist leaves the keyboard's lighting alone.";

                bool soundMode = cfg.Mode == "Sound";
                if (soundMode && (soundSource != cfg.Sound.Source || !_sound.Running)) { _sound.Start(cfg.Sound.Source); soundSource = cfg.Sound.Source; }
                if (!soundMode && _sound.Running) { _sound.Stop(); soundSource = null; }

                string modeColor = CurrentModeColor();
                long now = Environment.TickCount64;
                float dt = Math.Clamp((now - last) / 1000f, 0.005f, 0.2f);
                last = now;

                float level = 0; float[] bands = null;
                if (soundMode) { (level, bands) = _sound.Analyse(cfg.Sound.Sensitivity, dt); Levels?.Invoke(level, bands); }

                if (_kb == null) continue;

                if (live)
                {
                    appliedSig = null; // a stored write is needed when leaving live mode
                    if (!liveEntered) { _kb.EnterLive(); liveEntered = true; }
                    var frame = cfg.Mode == "Sound"
                        ? SoundFrame(cfg.ModeColor == "All" ? WithColor(cfg.Sound, modeColor) : cfg.Sound, level, bands, now / 1000.0)
                        : StarryFrame(cfg.ModeColor == "All" ? WithColor(cfg.Starry, modeColor) : cfg.Starry, dt);
                    Overlay(frame, cfg, modeColor);
                    _kb.SendFrame(frame);
                    continue;
                }

                liveEntered = false;
                var sig = StoredSignature(cfg, modeColor);
                if (sig == appliedSig || sig == null) continue;
                // Debounce: when cycling quickly through modes, write only where the user stops.
                if (sig != pendingSig) { pendingSig = sig; pendingSince = now; if (appliedSig != null) continue; }
                else if (appliedSig != null && now - pendingSince < 300) continue;
                WriteStored(cfg, modeColor);
                appliedSig = sig;
            }
            catch (Exception ex)
            {
                _kb?.Dispose();
                _kb = null;
                appliedSig = null;
                liveEntered = false;
                Status = "Lost the keyboard (" + ex.GetType().Name + "). Retrying…";
                _nextOpenTry = Environment.TickCount64 + 3000;
            }
        }
        _sound.Stop();
        _kb?.Dispose();
    }

    /// <summary>What a stored write would put on the keyboard; null = nothing to write ("Keep").</summary>
    public static string StoredSignature(LightingConfig cfg, string modeColor)
    {
        if (cfg.Mode == "Keep" || IsLive(cfg.Mode)) return null;
        bool usesModeColor = cfg.ModeColor == "All" || (cfg.ModeColor == "Keys" && cfg.Mode == "Custom");
        return JsonSerializer.Serialize(new
        {
            cfg.Mode, cfg.Effect, cfg.Brightness, cfg.Speed, cfg.Direction, cfg.Color, cfg.Keys,
            cfg.ModeColor, keys = cfg.ModeColor == "Keys" ? cfg.IndicatorKeys : null,
            color = usesModeColor ? modeColor : null
        });
    }

    void WriteStored(LightingConfig cfg, string modeColor)
    {
        if (cfg.ModeColor == "All")
        {
            // Whole keyboard in the mode's colour (stored per-key colours, any colour).
            var buf = new byte[KeyboardLights.LedSlots * 3];
            Fill(buf, modeColor);
            _kb.SetCustomColors(buf, cfg.Brightness);
        }
        else if (cfg.Mode == "Effect") _kb.SetLight(Math.Clamp(cfg.Effect, 1, 19), cfg.Brightness, cfg.Speed, cfg.Direction, cfg.Color);
        else if (cfg.Mode == "Custom")
        {
            var buf = CustomBuffer(cfg);
            Overlay(buf, cfg, modeColor);
            _kb.SetCustomColors(buf, cfg.Brightness);
        }
    }

    // ---------------- frames ----------------

    public static byte[] CustomBuffer(LightingConfig cfg)
    {
        var buf = new byte[KeyboardLights.LedSlots * 3];
        foreach (var (led, hex) in cfg.Keys)
            if (led >= 0 && led < KeyboardLights.LedSlots && TryHex(hex, out var c))
                (buf[led * 3], buf[led * 3 + 1], buf[led * 3 + 2]) = c;
        return buf;
    }

    /// <summary>Indicator keys take the knob mode's colour ("Keys" only; "All" is handled by the caller).</summary>
    public static void Overlay(byte[] buf, LightingConfig cfg, string modeColor)
    {
        if (cfg.ModeColor != "Keys" || !TryHex(modeColor, out var c)) return;
        foreach (var led in cfg.IndicatorKeys)
            if (led >= 0 && led < KeyboardLights.LedSlots)
                (buf[led * 3], buf[led * 3 + 1], buf[led * 3 + 2]) = c;
    }

    static void Fill(byte[] buf, string hex)
    {
        if (!TryHex(hex, out var c)) return;
        foreach (var k in LedLayout.Keys) (buf[k.Led * 3], buf[k.Led * 3 + 1], buf[k.Led * 3 + 2]) = c;
    }

    static SoundConfig WithColor(SoundConfig s, string hex) =>
        new() { Source = s.Source, Style = s.Style, Color = hex, Sensitivity = s.Sensitivity, Base = s.Base };

    static StarryConfig WithColor(StarryConfig s, string hex) =>
        new() { Color = hex, Density = s.Density, Speed = s.Speed, Base = s.Base };

    // Starry: each key holds a star brightness that rises quickly, then fades.
    readonly float[] _star = new float[KeyboardLights.LedSlots];
    readonly bool[] _rising = new bool[KeyboardLights.LedSlots];
    readonly Random _rng = new();

    public byte[] StarryFrame(StarryConfig s, float dt)
    {
        var buf = new byte[KeyboardLights.LedSlots * 3];
        if (!TryHex(s.Color, out var c)) c = (100, 210, 255);
        float speed = 0.45f + Math.Clamp(s.Speed, 1, 5) * 0.35f;              // twinkles per second-ish
        float spawnPerSec = Math.Clamp(s.Density, 1, 5) * 3.2f;                // new stars per second
        float baseGlow = Math.Clamp(s.Base, 0, 40) / 100f;
        int keys = LedLayout.Keys.Length;
        int spawns = (int)(spawnPerSec * dt);
        if (_rng.NextDouble() < spawnPerSec * dt - spawns) spawns++;
        for (int i = 0; i < spawns; i++)
        {
            int led = LedLayout.Keys[_rng.Next(keys)].Led;
            if (_star[led] < 0.05f) _rising[led] = true;
        }
        foreach (var k in LedLayout.Keys)
        {
            int led = k.Led;
            if (_rising[led]) { _star[led] += dt * speed * 6; if (_star[led] >= 1) { _star[led] = 1; _rising[led] = false; } }
            else _star[led] = Math.Max(0, _star[led] - dt * speed);
            float v = Math.Max(baseGlow, _star[led]);
            buf[led * 3] = (byte)(c.Item1 * v);
            buf[led * 3 + 1] = (byte)(c.Item2 * v);
            buf[led * 3 + 2] = (byte)(c.Item3 * v);
        }
        return buf;
    }

    readonly List<(double t, float strength)> _ripples = new();
    float _prevLevel;

    public byte[] SoundFrame(SoundConfig s, float level, float[] bands, double t)
    {
        var buf = new byte[KeyboardLights.LedSlots * 3];
        bands ??= new float[SoundListener.BandCount];
        bool rainbow = !TryHex(s.Color, out var fixedColor);
        float baseGlow = Math.Clamp(s.Base, 0, 40) / 100f;

        if (s.Style == "Ripple" && level - _prevLevel > 0.18f && level > 0.35f)
        {
            _ripples.Add((t, level));
            if (_ripples.Count > 6) _ripples.RemoveAt(0);
        }
        _prevLevel = level;
        _ripples.RemoveAll(r => t - r.t > 1.4);

        double cx = LedLayout.Width / 2, cy = 3;
        foreach (var k in LedLayout.Keys)
        {
            double kx = k.X + k.W / 2, ky = k.Y + 0.5;
            float v;
            if (s.Style == "Pulse") v = level;
            else if (s.Style == "Ripple")
            {
                v = level * 0.25f;
                double d = Math.Sqrt((kx - cx) * (kx - cx) + (ky - cy) * (ky - cy) * 2.2);
                foreach (var (rt, strength) in _ripples)
                {
                    double radius = (t - rt) * 14, w = 1.6;
                    double hit = Math.Max(0, 1 - Math.Abs(d - radius) / w) * (1 - (t - rt) / 1.4);
                    v = Math.Max(v, (float)(hit * strength));
                }
            }
            else
            {
                int band = Math.Clamp((int)(kx / LedLayout.Width * SoundListener.BandCount), 0, SoundListener.BandCount - 1);
                double rowFromBottom = 5 - Math.Min(5, Math.Round(k.Y));
                v = (float)Math.Clamp((bands[band] - rowFromBottom / 6.0) * 6, 0, 1);
            }
            v = Math.Max(v, baseGlow);
            var (r, g, b) = rainbow ? Hue((kx / LedLayout.Width * 300 + t * 20) % 360) : fixedColor;
            buf[k.Led * 3] = (byte)(r * v);
            buf[k.Led * 3 + 1] = (byte)(g * v);
            buf[k.Led * 3 + 2] = (byte)(b * v);
        }
        return buf;
    }

    static (byte, byte, byte) Hue(double h)
    {
        double x = 1 - Math.Abs(h / 60 % 2 - 1);
        (double r, double g, double b) = h switch
        {
            < 60 => (1.0, x, 0.0), < 120 => (x, 1.0, 0.0), < 180 => (0.0, 1.0, x),
            < 240 => (0.0, x, 1.0), < 300 => (x, 0.0, 1.0), _ => (1.0, 0.0, x)
        };
        return ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    public static bool TryHex(string s, out (byte, byte, byte) c)
    {
        c = default;
        if (string.IsNullOrEmpty(s) || s.Length != 7 || s[0] != '#') return false;
        try
        {
            c = (Convert.ToByte(s.Substring(1, 2), 16), Convert.ToByte(s.Substring(3, 2), 16), Convert.ToByte(s.Substring(5, 2), 16));
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(1500);
    }
}
