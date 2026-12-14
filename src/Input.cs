using System.Runtime.InteropServices;
using static KnobMapper.Native;

namespace KnobMapper;

/// <summary>Synthesises key and wheel input. Everything we send is tagged so our own hook ignores it.</summary>
public static class Send
{
    public static readonly IntPtr Magic = new(0x4B4E4F42); // "KNOB"

    static readonly HashSet<int> Extended = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E,
        0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5
    };

    static bool IsExtended(int vk) => Extended.Contains(vk) || (vk >= 0xA6 && vk <= 0xB7);

    static INPUT Key(int vk, bool down, IntPtr extra)
    {
        var i = new INPUT { type = 1 };
        i.U.ki = new KEYBDINPUT
        {
            wVk = (ushort)vk,
            wScan = (ushort)MapVirtualKey((uint)vk, 0),
            dwFlags = (down ? 0u : 2u) | (IsExtended(vk) ? 1u : 0u),
            dwExtraInfo = extra
        };
        return i;
    }

    static INPUT WheelInput(int delta, bool horizontal)
    {
        var i = new INPUT { type = 0 };
        i.U.mi = new MOUSEINPUT
        {
            mouseData = unchecked((uint)delta),
            dwFlags = horizontal ? 0x1000u : 0x0800u,
            dwExtraInfo = Magic
        };
        return i;
    }

    static void Go(List<INPUT> list)
    {
        if (list.Count > 0) SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
    }

    public static void Tap(int vk, int times = 1)
    {
        var l = new List<INPUT>();
        for (int n = 0; n < Math.Max(1, times); n++)
        {
            l.Add(Key(vk, true, Magic));
            l.Add(Key(vk, false, Magic));
        }
        Go(l);
    }

    /// <summary>Untagged key tap, used only by the self-test to simulate a real key.</summary>
    public static void TapRaw(int vk) =>
        Go(new() { Key(vk, true, IntPtr.Zero), Key(vk, false, IntPtr.Zero) });

    public static void Combo(IReadOnlyList<int> vks)
    {
        var l = new List<INPUT>();
        foreach (var v in vks) l.Add(Key(v, true, Magic));
        for (int n = vks.Count - 1; n >= 0; n--) l.Add(Key(vks[n], false, Magic));
        Go(l);
    }

    public static void Wheel(int delta, bool horizontal) => Go(new() { WheelInput(delta, horizontal) });

    /// <summary>Types text as Unicode characters, independent of keyboard layout.</summary>
    public static void Text(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        var l = new List<INPUT>();
        foreach (char c in s.Replace("\r\n", "\n"))
        {
            if (c == '\n') { l.Add(Key(0x0D, true, Magic)); l.Add(Key(0x0D, false, Magic)); continue; }
            foreach (bool down in new[] { true, false })
            {
                var i = new INPUT { type = 1 };
                i.U.ki = new KEYBDINPUT { wScan = c, dwFlags = 4u | (down ? 0u : 2u), dwExtraInfo = Magic };
                l.Add(i);
            }
        }
        Go(l);
    }

    public static void CtrlWheel(int delta) =>
        Go(new() { Key(0x11, true, Magic), WheelInput(delta, false), Key(0x11, false, Magic) });
}

public static class KeyNames
{
    static readonly Dictionary<string, int> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12,
        ["win"] = 0x5B, ["windows"] = 0x5B, ["super"] = 0x5B,
        ["esc"] = 0x1B, ["escape"] = 0x1B, ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09,
        ["space"] = 0x20, ["backspace"] = 0x08, ["del"] = 0x2E, ["delete"] = 0x2E,
        ["ins"] = 0x2D, ["insert"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23,
        ["pgup"] = 0x21, ["pageup"] = 0x21, ["pgdn"] = 0x22, ["pagedown"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        ["plus"] = 0xBB, ["equals"] = 0xBB, ["="] = 0xBB, ["minus"] = 0xBD, ["-"] = 0xBD,
        [","] = 0xBC, ["comma"] = 0xBC, ["."] = 0xBE, ["period"] = 0xBE, ["/"] = 0xBF,
        [";"] = 0xBA, ["'"] = 0xDE, ["["] = 0xDB, ["]"] = 0xDD, ["\\"] = 0xDC, ["`"] = 0xC0,
        ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["capslock"] = 0x14, ["menu"] = 0x5D,
        ["volumeup"] = 0xAF, ["volup"] = 0xAF, ["volumedown"] = 0xAE, ["voldown"] = 0xAE,
        ["mute"] = 0xAD, ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1, ["stop"] = 0xB2,
    };

    static readonly Dictionary<int, string> Pretty = new()
    {
        [0xAF] = "Volume Up", [0xAE] = "Volume Down", [0xAD] = "Mute",
        [0xB3] = "Play/Pause", [0xB0] = "Next Track", [0xB1] = "Prev Track", [0xB2] = "Stop",
        [0x11] = "Ctrl", [0x10] = "Shift", [0x12] = "Alt", [0x5B] = "Win",
    };

    public static bool TryParseCombo(string s, out List<int> vks)
    {
        vks = new List<int>();
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Replace(" ", "");
        if (s.EndsWith("++")) s = s[..^2] + "+plus";
        foreach (var tok in s.Split('+'))
        {
            if (!TryKey(tok, out int vk)) { vks.Clear(); return false; }
            vks.Add(vk);
        }
        return vks.Count > 0;
    }

    public static bool TryKey(string t, out int vk)
    {
        vk = 0;
        if (string.IsNullOrEmpty(t)) return false;
        if (Alias.TryGetValue(t, out vk)) return true;
        if (t.Length == 1)
        {
            char c = char.ToUpperInvariant(t[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) { vk = c; return true; }
        }
        if ((t[0] == 'f' || t[0] == 'F') && int.TryParse(t[1..], out int n) && n >= 1 && n <= 24)
        {
            vk = 0x70 + n - 1; return true;
        }
        if (!char.IsDigit(t[0]) && Enum.TryParse<Keys>(t, true, out var k) && (int)k > 0 && (int)k < 256)
        {
            vk = (int)k; return true;
        }
        return false;
    }

    public static string Name(int vk) => Pretty.TryGetValue(vk, out var p) ? p : ((Keys)vk).ToString();

    static readonly Dictionary<int, string> Canon = new()
    {
        [0x11] = "ctrl", [0x10] = "shift", [0x12] = "alt", [0x5B] = "win",
        [0x1B] = "esc", [0x0D] = "enter", [0x09] = "tab", [0x20] = "space", [0x08] = "backspace",
        [0x2E] = "delete", [0x2D] = "insert", [0x24] = "home", [0x23] = "end", [0x21] = "pageup", [0x22] = "pagedown",
        [0x25] = "left", [0x26] = "up", [0x27] = "right", [0x28] = "down",
        [0xBB] = "plus", [0xBD] = "minus", [0xBC] = "comma", [0xBE] = "period", [0xBF] = "/", [0xBA] = ";",
        [0xDE] = "'", [0xDB] = "[", [0xDD] = "]", [0xDC] = "\\", [0xC0] = "`",
        [0x2C] = "printscreen", [0x14] = "capslock", [0x5D] = "menu",
        [0xAF] = "volumeup", [0xAE] = "volumedown", [0xAD] = "mute",
        [0xB3] = "playpause", [0xB0] = "nexttrack", [0xB1] = "prevtrack", [0xB2] = "stop",
    };

    /// <summary>Combo token for a virtual key, parseable by <see cref="TryParseCombo"/>; null if unsupported.</summary>
    public static string Token(int vk)
    {
        if (Canon.TryGetValue(vk, out var t)) return t;
        if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9')) return ((char)vk).ToString().ToLowerInvariant();
        if (vk >= 0x70 && vk <= 0x87) return "f" + (vk - 0x6F);
        if (vk >= 0x60 && vk <= 0x69) return "NumPad" + (vk - 0x60);
        var k = ((Keys)vk).ToString();
        return Enum.TryParse<Keys>(k, true, out _) && !char.IsDigit(k[0]) ? k : null;
    }

    /// <summary>Normalises left/right modifier keys to the generic one; returns 0 for non-modifiers.</summary>
    public static int Modifier(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => 0x10,
        0x11 or 0xA2 or 0xA3 => 0x11,
        0x12 or 0xA4 or 0xA5 => 0x12,
        0x5B or 0x5C => 0x5B,
        _ => 0
    };

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int ToUnicode(uint vk, uint scan, byte[] state, [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder buf, int size, uint flags);

    /// <summary>The printable character a key makes with Shift on or off, or null.</summary>
    public static string Char(int vk, uint scan, bool shift)
    {
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        var sb = new System.Text.StringBuilder(4);
        int n = ToUnicode((uint)vk, scan, state, sb, sb.Capacity, 4 /* don't change keyboard state */);
        if (n != 1) return null;
        char c = sb[0];
        return char.IsControl(c) ? null : c.ToString();
    }
}

public sealed class KeyboardHook : IDisposable
{
    /// <summary>(vk, isDown, isInjectedByOtherApp) -> true to swallow the key.</summary>
    public Func<int, bool, bool, bool> Handler;
    /// <summary>Also report keys Knob Mapper itself sent (self-test only).</summary>
    public bool IncludeOwn;
    /// <summary>Scan code of the key currently being handled.</summary>
    public uint LastScan;
    LowLevelKeyboardProc _proc;
    IntPtr _hook;

    Thread _thread;
    uint _threadId;

    /// <summary>
    /// Installs the hook on a dedicated thread with its own message loop, so a busy UI
    /// thread can never make the callback late (Windows silently removes slow LL hooks).
    /// </summary>
    public bool Install()
    {
        _proc = Callback;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _proc, GetModuleHandle(null), 0);
            ready.Set();
            if (_hook == IntPtr.Zero) return;
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "KeyboardHook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait(3000);
        return _hook != IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (IncludeOwn || k.dwExtraInfo != Send.Magic)
            {
                int msg = (int)wParam;
                bool down = msg == 0x100 || msg == 0x104;
                bool injected = (k.flags & 0x10) != 0;
                LastScan = k.scanCode;
                try
                {
                    if (Handler?.Invoke((int)k.vkCode, down, injected) == true) return (IntPtr)1;
                }
                catch { /* never let an exception kill the hook */ }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_thread != null && _threadId != 0)
        {
            PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(1000);
            _thread = null;
        }
    }
}
