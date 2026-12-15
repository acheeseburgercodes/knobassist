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
