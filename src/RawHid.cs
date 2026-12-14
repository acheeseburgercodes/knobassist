using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using static KnobAssist.Native;

namespace KnobAssist;

/// <summary>
/// Hidden window that receives WM_INPUT for keyboards and consumer-control devices,
/// so we know WHICH physical device produced a volume key.
/// </summary>
public sealed class RawHid : NativeWindow, IDisposable
{
    public record Hit(string DeviceKey, long Tick);

    readonly Dictionary<IntPtr, string> _names = new();
    readonly List<Hit> _recent = new();
    public event Action<Hit> Report;

    public RawHid()
    {
        CreateHandle(new CreateParams { Caption = "KnobAssistRawInput" });
        var devs = new[]
        {
            new RAWINPUTDEVICE { usUsagePage = 0x0C, usUsage = 0x01, dwFlags = 0x100, hwndTarget = Handle }, // consumer control
            new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x06, dwFlags = 0x100, hwndTarget = Handle }, // keyboard
        };
        RegisterRawInputDevices(devs, (uint)devs.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF) // WM_INPUT
        {
            try { Handle_(m.LParam); } catch { }
        }
        base.WndProc(ref m);
    }

    void Handle_(IntPtr hRaw)
    {
        uint hdr = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(hRaw, 0x10000003, IntPtr.Zero, ref size, hdr);
        if (size == 0) return;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRaw, 0x10000003, buf, ref size, hdr) != size) return;
            var h = Marshal.PtrToStructure<RAWINPUTHEADER>(buf);
            if (h.hDevice == IntPtr.Zero) return; // injected input has no device
            var hit = new Hit(DeviceKey(h.hDevice), Environment.TickCount64);
            lock (_recent)
            {
                _recent.Add(hit);
                if (_recent.Count > 64) _recent.RemoveRange(0, 32);
            }
            Report?.Invoke(hit);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Most recent raw report within the window, or null.</summary>
    public Hit LatestSince(long tick)
    {
        lock (_recent)
        {
            for (int i = _recent.Count - 1; i >= 0; i--)
                if (_recent[i].Tick >= tick) return _recent[i];
        }
        return null;
    }

    public string DeviceKey(IntPtr hDevice)
    {
        if (_names.TryGetValue(hDevice, out var n)) return n;
        n = VidPid(DevicePath(hDevice)) ?? "unknown";
        _names[hDevice] = n;
        return n;
    }

    static string DevicePath(IntPtr hDevice)
    {
        uint chars = 0;
        GetRawInputDeviceInfo(hDevice, 0x20000007, IntPtr.Zero, ref chars);
        if (chars == 0) return "";
        IntPtr buf = Marshal.AllocHGlobal((int)chars * 2 + 2);
        try
        {
            GetRawInputDeviceInfo(hDevice, 0x20000007, buf, ref chars);
            return Marshal.PtrToStringUni(buf) ?? "";
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static string VidPid(string path)
    {
        var m = Regex.Match(path ?? "", @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        return m.Success ? $"VID_{m.Groups[1].Value.ToUpper()}&PID_{m.Groups[2].Value.ToUpper()}" : null;
    }

    /// <summary>Human-readable name for a "VID_xxxx&PID_yyyy" key, from the HID product string.</summary>
    public static string Describe(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        uint count = 0;
        uint sz = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        GetRawInputDeviceList(null, ref count, sz);
        var list = new RAWINPUTDEVICELIST[count];
        if (GetRawInputDeviceList(list, ref count, sz) == uint.MaxValue) return key;
        foreach (var d in list)
        {
            var path = DevicePath(d.hDevice);
            if (VidPid(path) != key) continue;
            using var f = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (f.IsInvalid) continue;
            var b = new byte[256];
            string prod = HidD_GetProductString(f, b, (uint)b.Length) ? Clean(b) : "";
            Array.Clear(b);
            string man = HidD_GetManufacturerString(f, b, (uint)b.Length) ? Clean(b) : "";
            var s = $"{man} {prod}".Trim();
            if (s.Length > 0) return s;
        }
        return key;
    }

    /// <summary>VID/PID key of the first HID device whose product string contains <paramref name="needle"/>.</summary>
    public static string FindByProduct(string needle)
    {
        try
        {
            uint count = 0;
            uint sz = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
            GetRawInputDeviceList(null, ref count, sz);
            var list = new RAWINPUTDEVICELIST[count];
            if (GetRawInputDeviceList(list, ref count, sz) == uint.MaxValue) return null;
            foreach (var d in list)
            {
                var path = DevicePath(d.hDevice);
                using var f = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (f.IsInvalid) continue;
                var b = new byte[256];
                if (HidD_GetProductString(f, b, (uint)b.Length) &&
                    Clean(b).Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return VidPid(path);
            }
        }
        catch { }
        return null;
    }

    static string Clean(byte[] b) => Encoding.Unicode.GetString(b).Split('\0')[0].Trim();

    public void Dispose() => DestroyHandle();
}
