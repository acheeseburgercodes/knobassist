using System.Text.Json;
using System.Text.Json.Serialization;
using static KnobAssist.ActionType;

namespace KnobAssist;

public enum ActionType
{
    None, PassThrough,
    VolumeUp, VolumeDown, Mute,
    ScrollUp, ScrollDown, ScrollLeft, ScrollRight,
    ZoomIn, ZoomOut,
    BrightnessUp, BrightnessDown,
    MediaPlayPause, MediaNext, MediaPrev,
    KeyCombo, RunCommand,
    NextMode, PrevMode,
    Macro
}

public enum StepKind { Keys, Text, Delay, Command }

public class MacroStep
{
    public StepKind Kind { get; set; }
    /// <summary>Keys: a combo like "ctrl+shift+t". Text: text to type. Command: a cmd.exe line.</summary>
    public string Value { get; set; } = "";
    /// <summary>Delay length in milliseconds.</summary>
    public int Ms { get; set; } = 100;
}

public class MacroDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Macro";
    public List<MacroStep> Steps { get; set; } = new();
}

public enum Slot { TurnRight, TurnLeft, Press }

public class LightingConfig
{
    /// <summary>"Keep" (don't touch the keyboard), "Effect", "Starry", "Custom" or "Sound".</summary>
    public string Mode { get; set; } = "Keep";
    /// <summary>Built-in effect number (1..19).</summary>
    public int Effect { get; set; } = 5;
    public int Brightness { get; set; } = 5;
    public int Speed { get; set; } = 3;
    public int Direction { get; set; }
    /// <summary>Palette index 0..7 (7 = rainbow).</summary>
    public int Color { get; set; } = 7;
    /// <summary>Per-key colours for Custom mode: LED index -> "#rrggbb".</summary>
    public Dictionary<int, string> Keys { get; set; } = new();
    public SoundConfig Sound { get; set; } = new();
    public StarryConfig Starry { get; set; } = new();

    /// <summary>Show the knob mode's colour: "Off", "Keys" (the indicator keys) or "All" (whole keyboard).</summary>
    public string ModeColor { get; set; } = "Off";
    /// <summary>LED indices of the indicator keys. Default: Del (43) and Home (31), next to the knob.</summary>
    public List<int> IndicatorKeys { get; set; } = new() { 43, 31 };

    /// <summary>Light the number key of the knob mode in use (1 for the first mode, 2 for the second, …).</summary>
    public NumberKeyConfig NumberKey { get; set; } = new();

    /// <summary>Default mode colours, used when a mode has no colour of its own.</summary>
    public static readonly string[] DefaultModeColors =
        { "#0a84ff", "#34c759", "#ff9f0a", "#bf5af2", "#ff375f", "#64d2ff", "#ffd60a", "#ac8e68" };

    public static string ColorOf(Mode m, int index) =>
        !string.IsNullOrEmpty(m?.Color) ? m.Color : DefaultModeColors[Math.Max(0, index) % DefaultModeColors.Length];
}

/// <summary>
/// The knob mode's number key (1-9, then 0 for the tenth mode), always lit in that mode's colour.
/// Over a built-in effect KnobAssist draws the effect itself so the key can stay lit on top.
/// </summary>
public class NumberKeyConfig
{
    public bool Enabled { get; set; }
    /// <summary>"Solid", "Breathe" or "Blink".</summary>
    public string Effect { get; set; } = "Solid";
    /// <summary>1..5.</summary>
    public int Brightness { get; set; } = 5;
    /// <summary>Legacy (1.2.0): flash over built-in effects. Replaced by drawing the effect with the key always lit.</summary>
    public bool FlashOverBuiltIn { get; set; }

    static readonly string[] Labels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };

    /// <summary>LED of the number key for mode <paramref name="index"/> (0-based), or -1 past ten modes.</summary>
    public static int LedFor(int index) =>
        index < 0 || index >= Labels.Length ? -1
        : LedLayout.Keys.First(k => k.Row == 1 && k.Label == Labels[index]).Led;
}

/// <summary>Starry dots in one colour, drawn by KnobAssist (the built-in starry effect has no colour setting).</summary>
public class StarryConfig
{
    public string Color { get; set; } = "#64d2ff";
    /// <summary>How many stars, 1..5.</summary>
    public int Density { get; set; } = 3;
    /// <summary>How fast stars twinkle, 1..5.</summary>
    public int Speed { get; set; } = 3;
    /// <summary>Dim background on every key, 0..40 %.</summary>
    public int Base { get; set; } = 0;
}

public class SoundConfig
{
    /// <summary>"System" (what's playing) or "Microphone".</summary>
    public string Source { get; set; } = "System";
    /// <summary>"Spectrum", "Pulse" or "Ripple".</summary>
    public string Style { get; set; } = "Spectrum";
    /// <summary>"#rrggbb" colour, or "rainbow".</summary>
    public string Color { get; set; } = "rainbow";
    /// <summary>1..10.</summary>
    public int Sensitivity { get; set; } = 6;
    /// <summary>Dim glow (0..40 %) on every key when it's quiet.</summary>
    public int Base { get; set; } = 8;
}

/// <summary>
/// Which inputs the knob mappings respond to. A key from a turned-off input is handed back
/// to Windows untouched, so it does what it normally does (e.g. changes the volume).
/// </summary>
public class InputConfig
{
    /// <summary>AK820 over the USB cable.</summary>
    public bool Cable { get; set; } = true;
    /// <summary>AK820 over the 2.4 GHz dongle.</summary>
    public bool Dongle { get; set; } = true;
    /// <summary>AK820 over Bluetooth.</summary>
    public bool Bluetooth { get; set; } = true;
    /// <summary>Volume keys from any other keyboard, such as a laptop's own keys.</summary>
    public bool Other { get; set; } = true;

    public bool Allows(RawHid.Link link) => link switch
    {
        RawHid.Link.Cable => Cable,
        RawHid.Link.Dongle => Dongle,
        RawHid.Link.Bluetooth => Bluetooth,
        _ => Other
    };

    public bool AllowsAll => Cable && Dongle && Bluetooth && Other;
}

public class KnobAction
{
    public ActionType Type { get; set; }
    public int Amount { get; set; } = 1;
    public string Text { get; set; } = "";

    public KnobAction() { }
    public KnobAction(ActionType type, int amount = 1, string text = "")
    {
        Type = type; Amount = amount; Text = text;
    }
}

public class Mode
{
    public string Name { get; set; } = "Mode";
    /// <summary>Comma-separated process names (e.g. "chrome, code"). Empty = manual mode only.</summary>
    public string Apps { get; set; } = "";
    public KnobAction TurnRight { get; set; } = new();
    public KnobAction TurnLeft { get; set; } = new();
    public KnobAction Press { get; set; } = new();
    /// <summary>Key colour for this mode ("#rrggbb"); empty = a default from the mode's position.</summary>
    public string Color { get; set; } = "";

    public KnobAction Get(Slot s) => s switch
    {
        Slot.TurnRight => TurnRight,
        Slot.TurnLeft => TurnLeft,
        _ => Press
    };

    public bool MatchesApp(string exe)
    {
        if (string.IsNullOrWhiteSpace(Apps) || string.IsNullOrEmpty(exe)) return false;
        foreach (var raw in Apps.Split(',', ';'))
        {
            var p = raw.Trim();
            if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p[..^4];
            if (p.Length > 0 && string.Equals(p, exe, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

public class AppConfig
{
    // Virtual-key codes the knob sends. AK820 MAX default: Volume Up / Volume Down / Mute.
    public int TriggerRight { get; set; } = 0xAF;
    public int TriggerLeft { get; set; } = 0xAE;
    public int TriggerPress { get; set; } = 0xAD;

    /// <summary>Legacy (1.0.x): non-empty meant "respond only to the knob's keyboard". Migrated into <see cref="Inputs"/>.</summary>
    public string DeviceFilter { get; set; } = "";

    /// <summary>Which connections the knob mappings respond to (null only in a 1.0.x file, before migration).</summary>
    public InputConfig Inputs { get; set; }

    /// <summary>Never-null view of <see cref="Inputs"/>.</summary>
    [JsonIgnore] public InputConfig In => Inputs ??= new InputConfig();
    public bool ShowOsd { get; set; } = true;
    /// <summary>"System", "Light" or "Dark".</summary>
    public string Appearance { get; set; } = "System";
    public bool Paused { get; set; }
    public int ActiveMode { get; set; }
    public List<Mode> Modes { get; set; } = new();
    public List<MacroDef> Macros { get; set; } = new();
    public LightingConfig Lighting { get; set; } = new();

    [JsonIgnore] public bool Transient;

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KnobAssist");
    public static string FilePath => Path.Combine(Dir, "config.json");

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppConfig Default() => new()
    {
        Inputs = new InputConfig(),
        Modes =
        {
            new Mode { Name = "Volume",
                TurnRight = new(VolumeUp), TurnLeft = new(VolumeDown), Press = new(NextMode) },
            new Mode { Name = "Scroll",
                TurnRight = new(ScrollDown), TurnLeft = new(ScrollUp), Press = new(NextMode) },
            new Mode { Name = "Brightness",
                TurnRight = new(BrightnessUp, 5), TurnLeft = new(BrightnessDown, 5), Press = new(NextMode) },
        }
    };

    /// <summary>Settings folder used before the rename to KnobAssist.</summary>
    static string OldDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KnobMapper");

    /// <summary>One-time copy of settings saved by the app when it was called Knob Mapper.</summary>
    static void MigrateOldSettings()
    {
        try
        {
            var old = Path.Combine(OldDir, "config.json");
            if (File.Exists(FilePath) || !File.Exists(old)) return;
            Directory.CreateDirectory(Dir);
            File.Copy(old, FilePath);
        }
        catch { }
    }

    public static AppConfig Load()
    {
        MigrateOldSettings();
        try
        {
            if (File.Exists(FilePath))
            {
                var c = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Opts);
                if (c != null)
                {
                    if (c.Modes == null || c.Modes.Count == 0) c.Modes = Default().Modes;
                    c.Macros ??= new();
                    c.Lighting ??= new();
                    c.Lighting.Keys ??= new();
                    c.Lighting.Sound ??= new();
                    c.Lighting.Starry ??= new();
                    c.Lighting.IndicatorKeys ??= new() { 43, 31 };
                    c.Lighting.ModeColor ??= "Off";
                    c.Lighting.NumberKey ??= new();
                    if (c.Lighting.NumberKey.FlashOverBuiltIn)
                    {
                        // 1.2.0 flashed the number key over "Don't change". Keeping it lit needs a known
                        // effect to draw, so use the effect settings already saved.
                        if (c.Lighting.NumberKey.Enabled && c.Lighting.Mode == "Keep") c.Lighting.Mode = "Effect";
                        c.Lighting.NumberKey.FlashOverBuiltIn = false;
                    }
                    if (c.Inputs == null)
                    {
                        // 1.0.x "respond only to this keyboard" becomes: every AK820 link on, other keyboards off.
                        c.Inputs = new InputConfig { Other = string.IsNullOrEmpty(c.DeviceFilter) };
                        c.DeviceFilter = "";
                    }
                    return c;
                }
            }
        }
        catch
        {
            // Keep the unreadable file for the user instead of silently overwriting it.
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
        return Default();
    }

    public void Save()
    {
        if (Transient) return;
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }
}

public static class ActionInfo
{
    public static string Label(ActionType t) => t switch
    {
        None => "Do nothing",
        PassThrough => "Keep original key",
        VolumeUp => "Volume up",
        VolumeDown => "Volume down",
        Mute => "Mute / unmute",
        ScrollUp => "Scroll up",
        ScrollDown => "Scroll down",
        ScrollLeft => "Scroll left",
        ScrollRight => "Scroll right",
        ZoomIn => "Zoom in (Ctrl + wheel)",
        ZoomOut => "Zoom out (Ctrl + wheel)",
        BrightnessUp => "Brightness up",
        BrightnessDown => "Brightness down",
        MediaPlayPause => "Play / pause",
        MediaNext => "Next track",
        MediaPrev => "Previous track",
        KeyCombo => "Send keys…",
        RunCommand => "Run command…",
        NextMode => "Next mode",
        PrevMode => "Previous mode",
        Macro => "Run macro…",
        _ => t.ToString()
    };

    public static string Group(ActionType t) => t switch
    {
        VolumeUp or VolumeDown or Mute => "Sound",
        ScrollUp or ScrollDown or ScrollLeft or ScrollRight or ZoomIn or ZoomOut => "Scroll & Zoom",
        BrightnessUp or BrightnessDown => "Display",
        MediaPlayPause or MediaNext or MediaPrev => "Media",
        KeyCombo or RunCommand or Macro => "Custom",
        NextMode or PrevMode => "Modes",
        _ => "General"
    };

    public static string Describe(KnobAction a, AppConfig cfg = null)
    {
        var s = Label(a.Type).TrimEnd('…');
        if (a.Type == Macro)
        {
            var m = cfg?.Macros?.FirstOrDefault(x => x.Id == a.Text);
            return "Macro " + (m?.Name ?? "(none)") + (a.Amount > 1 ? " ×" + a.Amount : "");
        }
        if (a.Type is KeyCombo or RunCommand) s += string.IsNullOrWhiteSpace(a.Text) ? "" : " " + a.Text;
        else if (Unit(a.Type) != null && a.Amount > 1) s += " ×" + a.Amount;
        return s;
    }

    public static string Unit(ActionType t) => t switch
    {
        VolumeUp or VolumeDown => "× 2%",
        ScrollUp or ScrollDown or ScrollLeft or ScrollRight => "notches",
        ZoomIn or ZoomOut => "steps",
        BrightnessUp or BrightnessDown => "%",
        _ => null
    };

    public static int DefaultAmount(ActionType t) => t is BrightnessUp or BrightnessDown ? 5 : 1;

    /// <summary>Actions whose Amount means "repeat N times".</summary>
    public static bool Repeats(ActionType t) => Unit(t) != null || t is KeyCombo or Macro;

    public static string TextHint(ActionType t) => t switch
    {
        KeyCombo => "e.g. ctrl+tab, alt+left, win+ctrl+right",
        RunCommand => "e.g. start \"\" notepad.exe",
        _ => null
    };
}
