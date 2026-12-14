namespace KnobAssist;

/// <summary>
/// Applies the Lighting settings to the keyboard: a built-in effect, stored per-key colours,
/// or live sound-reactive frames. All keyboard I/O runs on one worker thread.
/// </summary>
public sealed class LightEngine : IDisposable
{
    readonly Func<AppConfig> _config;
    readonly SoundListener _sound = new();
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _stop, _dirty = true;
    KeyboardLights _kb;
    long _nextOpenTry;

    /// <summary>Latest status for the settings page.</summary>
    public string Status { get; private set; } = "Looking for the keyboard…";
    public bool Connected => _kb != null;
    public string SoundError => _sound.Error;
    public string SoundDevice => _sound.DeviceName;

    /// <summary>Live analysis for the settings page: (level, bands). Raised ~20×/s in Sound mode.</summary>
    public event Action<float, float[]> Levels;

    public LightEngine(Func<AppConfig> config)
    {
        _config = config;
        _thread = new Thread(Run) { IsBackground = true, Name = "Lights" };
        _thread.Start();
    }

    string _appliedSignature;

    /// <summary>
    /// Call after any config change. The keyboard is only written when the lighting itself
    /// changed, because custom colours are stored on the keyboard and shouldn't be rewritten
    /// on every unrelated edit.
    /// </summary>
    public void Apply()
    {
        var l = _config().Lighting;
        var sig = System.Text.Json.JsonSerializer.Serialize(new { l.Mode, l.Effect, l.Brightness, l.Speed, l.Direction, l.Color, l.Keys });
        if (sig == _appliedSignature) { _wake.Set(); return; }
        _appliedSignature = sig;
        _dirty = true;
        _wake.Set();
    }

    void Run()
    {
        string appliedMode = null, soundSource = null;
        long last = Environment.TickCount64;
        while (!_stop)
        {
            var cfg = _config().Lighting;
            bool soundMode = cfg.Mode == "Sound";
            _wake.WaitOne(soundMode && _kb != null ? 45 : 1000);
            if (_stop) break;
            cfg = _config().Lighting;
            soundMode = cfg.Mode == "Sound";

            try
            {
                if (_kb == null && cfg.Mode != "Keep" && Environment.TickCount64 >= _nextOpenTry)
                {
                    _kb = KeyboardLights.Open();
                    if (_kb == null) { Status = "Keyboard lighting not found. Connect it with the USB cable or the 2.4 GHz dongle."; _nextOpenTry = Environment.TickCount64 + 3000; }
                    else { Status = $"Connected over the {_kb.Connection}."; _dirty = true; }
                }
                if (cfg.Mode == "Keep") { Status = _kb != null ? $"Connected over the {_kb.Connection}." : "KnobAssist leaves the keyboard's lighting alone."; }

                // Sound capture follows the mode, even before the keyboard is found (for the page meter).
                if (soundMode && (soundSource != cfg.Sound.Source || !_sound.Running)) { _sound.Start(cfg.Sound.Source); soundSource = cfg.Sound.Source; }
                if (!soundMode && _sound.Running) { _sound.Stop(); soundSource = null; }

                if (_dirty)
                {
                    _dirty = false;
                    if (_kb != null)
                    {
                        if (cfg.Mode == "Effect") _kb.SetLight(Math.Clamp(cfg.Effect, 1, 19), cfg.Brightness, cfg.Speed, cfg.Direction, cfg.Color);
                        else if (cfg.Mode == "Custom") _kb.SetCustomColors(CustomBuffer(cfg), cfg.Brightness);
                        else if (cfg.Mode == "Sound" && appliedMode != "Sound") _kb.EnterLive();
                        appliedMode = cfg.Mode;
                    }
                }

                if (soundMode)
                {
                    long now = Environment.TickCount64;
                    float dt = Math.Clamp((now - last) / 1000f, 0.005f, 0.2f);
                    last = now;
                    var (level, bands) = _sound.Analyse(cfg.Sound.Sensitivity, dt);
                    Levels?.Invoke(level, bands);
                    if (_kb != null)
                    {
                        if (appliedMode != "Sound") { _kb.EnterLive(); appliedMode = "Sound"; }
                        _kb.SendFrame(SoundFrame(cfg.Sound, level, bands, now / 1000.0));
                    }
                }
                else last = Environment.TickCount64;
            }
            catch (Exception ex)
            {
                // Unplugged or asleep: drop the handle and retry later.
                _kb?.Dispose();
                _kb = null;
                appliedMode = null;
                _dirty = true;
                Status = "Lost the keyboard (" + ex.GetType().Name + "). Retrying…";
                _nextOpenTry = Environment.TickCount64 + 3000;
            }
        }
        _sound.Stop();
        _kb?.Dispose();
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

    readonly List<(double t, float strength)> _ripples = new();
    float _prevLevel;

    public byte[] SoundFrame(SoundConfig s, float level, float[] bands, double t)
    {
        var buf = new byte[KeyboardLights.LedSlots * 3];
        bool rainbow = !TryHex(s.Color, out var fixedColor);
        float baseGlow = Math.Clamp(s.Base, 0, 40) / 100f;

        // Ripple: a beat is a quick rise in loudness.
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
                // Spectrum: each key's column picks a band; rows light from the bottom up.
                int band = Math.Clamp((int)(kx / LedLayout.Width * SoundListener.BandCount), 0, SoundListener.BandCount - 1);
                double rowFromBottom = 5 - Math.Min(5, Math.Round(k.Y));
                double threshold = rowFromBottom / 6.0;
                double over = (bands[band] - threshold) * 6;
                v = (float)Math.Clamp(over, 0, 1);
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
