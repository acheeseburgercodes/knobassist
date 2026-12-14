using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace KnobAssist;

/// <summary>
/// Talks to the AK820 MAX lighting controller over its vendor HID collection
/// (usage page 0xFF02, usage 0x02). Every command is a 64-byte output report
/// "AA 55 CC 33 cmd args...". Protocol recovered by the openajazz project
/// (https://github.com/shrey715/openajazz, MIT) from the vendor's Windows driver.
/// Only lighting and status packets are sent; nothing here touches firmware.
/// </summary>
public sealed class KeyboardLights : IDisposable
{
    public const int Vid = 0x1A2C;
    public static readonly int[] Pids = { 0xA036 /* wired */, 0x8FFF /* 2.4 GHz dongle */ };

    static readonly byte[] Magic = { 0xAA, 0x55, 0xCC, 0x33 };
    const int ReportLen = 64, Chunk = 54;
    public const int LedSlots = 108;

    const byte CmdLight = 0x07, CmdStreamBegin = 0x09, CmdCustomBegin = 0x0B, CmdStatus = 0x0E;
    const byte CmdFrameBase = 0xF0, CmdCustomBase = 0xF6;
    public const int CustomMode = 24, LiveMode = 22;

    readonly SafeFileHandle _handle;
    readonly FileStream _stream;
    readonly object _io = new();
    public string Path { get; }
    public int ProductId { get; }

    KeyboardLights(string path, int pid, SafeFileHandle h)
    {
        Path = path;
        ProductId = pid;
        _handle = h;
        _stream = new FileStream(h, FileAccess.ReadWrite, 0, true);
    }

    /// <summary>Open the lighting interface, preferring the cable over the dongle. Null if none.</summary>
    public static KeyboardLights Open()
    {
        foreach (var (path, pid) in FindControlInterfaces().OrderBy(c => c.pid != 0xA036))
        {
            var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000 /* overlapped */, IntPtr.Zero);
            if (!h.IsInvalid) return new KeyboardLights(path, pid, h);
        }
        return null;
    }

    public string Connection => ProductId == 0xA036 ? "USB cable" : "2.4 GHz dongle";

    // ---------------- commands ----------------

    public record Status(int? Battery, int Power);

    /// <summary>Read-only status query (cmd 0E). Null if the keyboard does not answer.</summary>
    public Status QueryStatus()
    {
        var r = Send(CmdStatus, Array.Empty<byte>(), reply: true);
        if (r == null) return null;
        return new Status(r[5] <= 100 ? r[5] : null, r[6]);
    }

    /// <summary>Select a lighting mode (1-based), brightness/speed 1..5.</summary>
    public void SetLight(int mode, int brightness = 5, int speed = 4, int direction = 0, int color = 7)
    {
        Send(CmdLight, new[] { (byte)(mode - 1), (byte)(Math.Clamp(brightness, 1, 5) - 1),
            (byte)(Math.Clamp(speed, 1, 5) - 1), (byte)direction, (byte)color });
        Thread.Sleep(10);
    }

    /// <summary>Store per-LED colours on the keyboard (custom mode; survives replugging).</summary>
    public void SetCustomColors(byte[] rgb, int brightness = 5)
    {
        SetLight(CustomMode, brightness);
        Send(CmdCustomBegin, Array.Empty<byte>());
        Thread.Sleep(10);
        SendChunks(CmdCustomBase, rgb, 3);
    }

    /// <summary>Enter the host-driven live mode. Frames are not stored; the keyboard
    /// returns to its stored effect by itself shortly after frames stop.</summary>
    public void EnterLive()
    {
        SetLight(LiveMode, 5, 3);
        Send(CmdStreamBegin, Array.Empty<byte>());
        Thread.Sleep(50);
    }

    /// <summary>One live frame: 108 x RGB.</summary>
    public void SendFrame(byte[] rgb) => SendChunks(CmdFrameBase, rgb, 0);

    // ---------------- transport ----------------

    void SendChunks(byte baseCmd, byte[] rgb, int gapMs)
    {
        var data = new byte[6 * Chunk];
        Array.Copy(rgb, data, Math.Min(rgb.Length, data.Length));
        for (int i = 0; i < 6; i++)
        {
            Send((byte)(baseCmd + i), data.AsSpan(i * Chunk, Chunk).ToArray());
            if (gapMs > 0) Thread.Sleep(gapMs);
        }
    }

    byte[] Send(byte cmd, byte[] args, bool reply = false)
    {
        lock (_io)
        {
            var report = new byte[ReportLen + 1]; // [0] = report ID 0
            Magic.CopyTo(report, 1);
            report[5] = cmd;
            Array.Copy(args, 0, report, 6, Math.Min(args.Length, ReportLen - 5));
            _stream.Write(report, 0, report.Length);
            if (!reply) return null;

            var deadline = Environment.TickCount64 + 600;
            var buf = new byte[ReportLen + 1];
            while (Environment.TickCount64 < deadline)
            {
                using var cts = new CancellationTokenSource((int)Math.Max(1, deadline - Environment.TickCount64));
                int n;
                try { n = _stream.ReadAsync(buf, 0, buf.Length, cts.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { break; }
                if (n < 6) continue;
                // Windows prefixes the report ID; strip it.
                var r = buf.AsSpan(1, ReportLen).ToArray();
                if (r[0] == 0xAA && r[1] == 0x55 && r[2] == 0xCC && r[3] == 0x33 && r[4] == cmd) return r;
            }
            return null;
        }
    }

    public void Dispose()
    {
        try { _stream.Dispose(); } catch { }
        _handle.Dispose();
    }

    // ---------------- discovery ----------------

    public static List<(string path, int pid)> FindControlInterfaces()
    {
        var found = new List<(string, int)>();
        foreach (var path in HidPaths())
        {
            var m = System.Text.RegularExpressions.Regex.Match(path, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success || Convert.ToInt32(m.Groups[1].Value, 16) != Vid) continue;
            int pid = Convert.ToInt32(m.Groups[2].Value, 16);
            if (!Pids.Contains(pid)) continue;
            using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid || !HidD_GetPreparsedData(h, out var pp)) continue;
            try
            {
                if (HidP_GetCaps(pp, out var caps) == 0x00110000 && caps.UsagePage == 0xFF02 && caps.Usage == 0x02)
                    found.Add((path, pid));
            }
            finally { HidD_FreePreparsedData(pp); }
        }
        return found;
    }

    /// <summary>Every HID collection on the machine: path, usage page, usage, report lengths.</summary>
    public static IEnumerable<string> Describe(int vid)
    {
        foreach (var path in HidPaths())
        {
            if (!path.Contains($"vid_{vid:x4}", StringComparison.OrdinalIgnoreCase)) continue;
            using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid || !HidD_GetPreparsedData(h, out var pp)) { yield return $"{path}  (cannot open)"; continue; }
            HidP_GetCaps(pp, out var c);
            HidD_FreePreparsedData(pp);
            yield return $"page 0x{c.UsagePage:X4} usage 0x{c.Usage:X2} in {c.InputReportByteLength} out {c.OutputReportByteLength} feat {c.FeatureReportByteLength}  {path}";
        }
    }

    static IEnumerable<string> HidPaths()
    {
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        if (set == new IntPtr(-1)) yield break;
        try
        {
            var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out uint size, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref data, buf, size, out _, IntPtr.Zero))
                        yield return Marshal.PtrToStringUni(buf + 4);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pp);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, out HIDP_CAPS caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, uint index, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint required, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
}
