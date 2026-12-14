using System.Management;
using static KnobMapper.Native;

namespace KnobMapper;

/// <summary>
/// Brightness for the built-in laptop panel (WMI) and external monitors (DDC/CI).
/// Changes are coalesced on a worker thread because both APIs take tens of milliseconds.
/// </summary>
public static class Brightness
{
    static readonly object Gate = new();
    static int _pending;
    static bool _running;
    static int _last = -1;

    public static event Action<int> Changed;

    /// <summary>Queue a relative change in percent. Returns immediately.</summary>
    public static void Step(int delta)
    {
        lock (Gate)
        {
            _pending += delta;
            if (_running) return;
            _running = true;
        }
        ThreadPool.QueueUserWorkItem(_ => Worker());
    }

    static void Worker()
    {
        while (true)
        {
            int d;
            lock (Gate)
            {
                d = _pending; _pending = 0;
                if (d == 0) { _running = false; return; }
            }
            try
            {
                int cur = _last >= 0 ? _last : Read();
                int target = Math.Clamp(cur + d, 0, 100);
                Write(target);
                _last = target;
                Changed?.Invoke(target);
            }
            catch { _last = -1; }
        }
    }

    public static int Read()
    {
        try
        {
            using var s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        int v = -1;
        ForEachDdc((h, min, cur, max) => { v = max > min ? (int)((cur - min) * 100 / (max - min)) : (int)cur; return false; });
        return v < 0 ? 50 : v;
    }

    static void Write(int pct)
    {
        try
        {
            using var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject o in s.Get())
                o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)pct });
        }
        catch { /* no internal panel */ }

        ForEachDdc((h, min, cur, max) =>
        {
            SetMonitorBrightness(h, (uint)(min + (max - min) * pct / 100));
            return true;
        });
    }

    delegate bool DdcVisitor(IntPtr h, uint min, uint cur, uint max);

    static void ForEachDdc(DdcVisitor visit)
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) => { handles.Add(hMon); return true; }, IntPtr.Zero);
        bool keepGoing = true;
        foreach (var hMon in handles)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint n) || n == 0) continue;
            var arr = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, n, arr)) continue;
            foreach (var pm in arr)
            {
                if (keepGoing && GetMonitorBrightness(pm.hPhysicalMonitor, out var min, out var cur, out var max))
                    keepGoing = visit(pm.hPhysicalMonitor, min, cur, max);
                DestroyPhysicalMonitor(pm.hPhysicalMonitor);
            }
        }
    }

    /// <summary>Forget the cached level (call when the user may have changed it elsewhere).</summary>
    public static void Invalidate() => _last = -1;
}
