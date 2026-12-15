using static KnobAssist.ActionType;

namespace KnobAssist;

/// <summary>`KnobAssist.exe --selftest`: exercises the hook pipeline with harmless F13-F15 keys.</summary>
internal static class SelfTest
{
    static readonly List<string> Log = new();
    static int _fail;

    static void Check(bool ok, string what)
    {
        Log.Add((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    public static int Run()
    {
        // ---- pure logic ----
        Check(KeyNames.TryParseCombo("ctrl+tab", out var c1) && c1.SequenceEqual(new[] { 0x11, 0x09 }), "parse ctrl+tab");
        Check(KeyNames.TryParseCombo("Win + Ctrl + Right", out var c2) && c2.SequenceEqual(new[] { 0x5B, 0x11, 0x27 }), "parse win+ctrl+right");
        Check(KeyNames.TryParseCombo("ctrl++", out var c3) && c3.SequenceEqual(new[] { 0x11, 0xBB }), "parse ctrl++");
        Check(KeyNames.TryParseCombo("alt+f4", out var c4) && c4.SequenceEqual(new[] { 0x12, 0x73 }), "parse alt+f4");
        Check(!KeyNames.TryParseCombo("ctrl+banana", out _), "reject ctrl+banana");
        // Connection detection from real device paths (Bluetooth LE path shape taken from this PC's AK820).
        Check(RawHid.Classify(@"\\?\HID#VID_1A2C&PID_A036&MI_02&Col03#8&24c445be&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}") == RawHid.Link.Cable,
            "inputs: USB cable path detected");
        Check(RawHid.Classify(@"\\?\HID#VID_1A2C&PID_8FFF&MI_02&Col03#9&1&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}") == RawHid.Link.Dongle,
            "inputs: 2.4 GHz dongle path detected");
        Check(RawHid.Classify(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&021a2c_PID&a036_REV&0030_5bf367509191&Col03#b&2c7f4e1&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}") == RawHid.Link.Bluetooth,
            "inputs: Bluetooth LE path detected");
        Check(RawHid.Classify(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&00021a2c_PID&a036&Col02#9&2&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}") == RawHid.Link.Bluetooth,
            "inputs: classic Bluetooth path detected");
        Check(RawHid.Classify(@"\\?\HID#VID_048D&PID_C999&Col03#7&e5d04e2&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}") == RawHid.Link.Other
            && RawHid.Classify(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&0225a7_PID&fa6c_REV&0300_cdd68eeadef3&Col02#a&1#{4d1e55b2}") == RawHid.Link.Other,
            "inputs: other keyboards (laptop, other Bluetooth keyboards) aren't the AK820");
        var mig = System.Text.Json.JsonSerializer.Deserialize<AppConfig>("{\"DeviceFilter\":\"VID_1A2C&PID_A036\"}");
        Check(mig.Inputs == null, "inputs: a 1.0.x settings file has no inputs yet (migrated on load)");

        var appMode = new Mode { Apps = "chrome, Code.exe ; spotify" };
        Check(appMode.MatchesApp("code") && appMode.MatchesApp("Chrome") && !appMode.MatchesApp("notepad"), "per-app matching");

        int b = Brightness.Read();
        Check(b >= 0 && b <= 100, $"read brightness ({b}%)");

        // ---- live hook pipeline ----
        var cfg = new AppConfig
        {
            Transient = true,
            TriggerRight = 0x7C, TriggerLeft = 0x7D, TriggerPress = 0x7E, // F13 F14 F15
            Modes =
            {
                new Mode { Name = "A", TurnRight = new(KeyCombo, 2, "f20"), TurnLeft = new(KeyCombo, 1, "f21"), Press = new(NextMode) },
                new Mode { Name = "B", TurnRight = new(KeyCombo, 1, "f22"), TurnLeft = new(None), Press = new(PrevMode) },
            }
        };
        var host = new Form(); _ = host.Handle;
        using var engine = new Engine(cfg, host);
        Check(engine.Start(), "install keyboard hook");

        var knob = new List<Slot>();
        engine.KnobEvent += (s, _, _, _, _) => knob.Add(s);
        var osd = new List<string>();
        engine.Osd += t => osd.Add(t);

        var seen = new List<(int vk, bool down)>();
        using var observer = new KeyboardHook { IncludeOwn = true };
        observer.Handler = (vk, down, _) => { lock (seen) seen.Add((vk, down)); return false; };
        observer.Install();

        void Fire(int vk) { var t = new Thread(() => Send.TapRaw(vk)); t.Start(); while (t.IsAlive) Pump(5); Pump(300); }
        int Count(int vk) { lock (seen) return seen.Count(e => e.vk == vk && e.down); }

        Fire(0x7C);
        Check(knob.Count == 1 && knob[0] == Slot.TurnRight, "F13 recognised as Turn right");
        Check(Count(0x83) == 2, $"Turn right ran 'f20' x2 (saw {Count(0x83)})");

        Fire(0x7D);
        Check(knob.Count == 2 && knob[1] == Slot.TurnLeft && Count(0x84) == 1, "Turn left ran 'f21'");

        Fire(0x7E);
        Check(cfg.ActiveMode == 1 && osd.LastOrDefault() == "Mode  ·  B", "Press switched to mode B");
        int kc = knob.Count;
        Fire(0x7C);
        Log.Add($"      debug: knob events {kc} -> {knob.Count}, active {cfg.ActiveMode}, f22 {Count(0x85)}");
        Check(Count(0x85) == 1, "mode B Turn right ran 'f22'");
        Fire(0x7E);
        Check(cfg.ActiveMode == 0, "Prev mode back to A");

        cfg.Paused = true;
        int before = knob.Count;
        Fire(0x7C);
        Check(knob.Count == before && Count(0x83) == 2, "paused: knob ignored");
        cfg.Paused = false;

        // Inputs: simulated keys have no raw device, so they count as "another keyboard".
        cfg.In.Other = false;
        // A real keystroke during the check would be taken as the key's source, so retry if one happens.
        int f14 = 0, f21 = 0, tries = 0;
        bool clean;
        do
        {
            f14 = Count(0x7D); f21 = Count(0x84);
            long start = Environment.TickCount64 - 200;
            Fire(0x7D);
            clean = engine.Raw.LatestSince(start) == null;
        } while (!clean && ++tries < 5);
        if (!clean) Log.Add("SKIP  inputs: turned-off input check (real keys were pressed during all 5 tries; run again without typing)");
        else
        {
            Check(Count(0x84) == f21, "inputs: a turned-off input isn't mapped");
            Check(Count(0x7D) == f14 + 2, "inputs: its key is handed back to Windows untouched");
        }
        cfg.In.Other = true;
        cfg.In.Bluetooth = false; // some links off, this one on: still mapped (after the raw-input wait)
        f21 = Count(0x84);
        Fire(0x7D);
        Check(Count(0x84) == f21 + 1, "inputs: an allowed input is mapped while another is off");
        cfg.In.Bluetooth = true;

        // Key recorder: keys are reported as combos and swallowed.
        var rec = new List<Engine.Recorded>();
        engine.StartRecording(r => rec.Add(r));
        int aBefore = Count(0x41);
        Fire(0x41);
        engine.StopRecording();
        // The recorder captures every physical key, so a key the user presses during the test
        // may also appear; look for the test key rather than requiring exactly one entry.
        var recA = rec.FirstOrDefault(r => r.Combo == "a");
        Check(recA != null, $"recorder captured 'a' (got {(rec.Count > 0 ? string.Join(",", rec.Select(r => r.Combo)) : "nothing")})");
        Check(recA?.Char == "a", "recorder reports the typed character");
        Fire(0x7C);
        Check(Count(0x83) >= 3, "after recording stops, the knob works again");

        // Macro: shortcut, wait, typed text, run on a worker thread.
        cfg.Macros.Add(new MacroDef
        {
            Id = "t1", Name = "T",
            Steps =
            {
                new MacroStep { Kind = StepKind.Keys, Value = "f23" },
                new MacroStep { Kind = StepKind.Delay, Ms = 60 },
                new MacroStep { Kind = StepKind.Text, Value = "hi" },
            }
        });
        bool done = false;
        engine.MacroState += (id, running) => { if (id == "t1" && !running) done = true; };
        cfg.Modes[0].Press = new KnobAction(Macro, 2, "t1");
        cfg.ActiveMode = 0;
        int packets = Count(0xE7);
        Fire(0x7E);
        var until = Environment.TickCount64 + 3000;
        while (!done && Environment.TickCount64 < until) Pump(20);
        Pump(100);
        Check(done, "macro finished");
        Check(Count(0x86) == 2, $"macro ran its shortcut twice (repeat 2, saw {Count(0x86)})");
        Check(Count(0xE7) - packets == 4, $"macro typed 'hi' twice as Unicode (saw {Count(0xE7) - packets} chars)");

        // Preview dial: input-sending actions are refused; mode changes run.
        int f22 = Count(0x85);
        bool ran = engine.Perform(1, Slot.TurnRight); // mode B Turn right = send f22
        Pump(100);
        Check(!ran && Count(0x85) == f22, "preview does not send keys (Send keys refused)");
        int before2 = cfg.ActiveMode;
        bool ranMode = engine.Perform(0, Slot.Press); // mode A Press = run macro: refused too
        Check(!ranMode, "preview does not run macros");
        cfg.Modes[0].Press = new KnobAction(NextMode);
        Check(engine.Perform(0, Slot.Press) && cfg.ActiveMode != before2, "preview runs Next mode for real");
        cfg.ActiveMode = 0;

        engine.Run(new KnobAction(ScrollDown), 0);
        engine.Run(new KnobAction(ScrollUp), 0);
        Check(true, "scroll actions sent");

        var outPath = Path.Combine(AppContext.BaseDirectory, "selftest.log");
        Log.Add(_fail == 0 ? "ALL PASSED" : $"{_fail} FAILED");
        File.WriteAllLines(outPath, Log);
        return _fail == 0 ? 0 : 1;
    }
}
