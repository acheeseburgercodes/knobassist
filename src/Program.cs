namespace KnobAssist;

internal static class Program
{
    static MainForm _window;
    static Engine _engine;
    /// <summary>Keyboard lighting; null in screenshot and self-test runs.</summary>
    public static LightEngine Lights;

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Contains("--selftest")) return SelfTest.Run();
        if (args.Contains("--lightprobe")) return LightProbe(args);
        if (args.Contains("--lighttest")) return LightTest(args);
        if (args.Contains("--soundprobe"))
        {
            // Listen ~2 s to each source and report what was heard (nothing is saved).
            var lines = new List<string>();
            foreach (var src in new[] { "System", "Microphone" })
            {
                using var sl = new SoundListener();
                if (!sl.Start(src)) { lines.Add($"{src}: failed - {sl.Error}"); continue; }
                float max = 0; int n = 0;
                for (int i = 0; i < 40; i++) { Thread.Sleep(50); var (lv, _) = sl.Analyse(6, 0.05f); max = Math.Max(max, lv); n++; }
                lines.Add($"{src}: listening on '{sl.DeviceName}', peak level {max:0.00}{(sl.Error != null ? " error " + sl.Error : "")}");
            }
            File.WriteAllLines(Arg(args, "--soundprobe") ?? Path.Combine(AppContext.BaseDirectory, "soundprobe.txt"), lines);
            return 0;
        }

        // --shot <png> [--theme light|dark] [--page modes|knob|general] : render the settings page to a PNG and exit.
        string shot = Arg(args, "--shot");
        MainForm.ThemeOverride = Arg(args, "--theme");
        MainForm.StartPage = Arg(args, "--page");
        if (Arg(args, "--size") is { } sz && sz.Split('x') is [var ws, var hs] && int.TryParse(ws, out int sw) && int.TryParse(hs, out int shh))
            MainForm.ShotSize = new Size(sw, shh);

        using var single = new Mutex(true, shot == null ? @"Local\KnobAssist.SingleInstance" : @"Local\KnobAssist.Shot", out bool first);
        if (!first)
        {
            MessageBox.Show("KnobAssist is already running. Look for its icon in the system tray.", "KnobAssist");
            return 0;
        }

        if (Arg(args, "--hudshot") is { } hudPng) return HudShot(hudPng);

        var cfg = AppConfig.Load();
        AppTheme.Mode = cfg.Appearance ?? "System";
        if (shot != null)
        {
            cfg.Transient = true;
            // Sample content so every page has something to show in the screenshot.
            if (cfg.Macros.Count == 0)
                cfg.Macros.Add(new MacroDef
                {
                    Id = "demo0001", Name = "New tab and search",
                    Steps =
                    {
                        new MacroStep { Kind = StepKind.Keys, Value = "ctrl+t" },
                        new MacroStep { Kind = StepKind.Delay, Ms = 300 },
                        new MacroStep { Kind = StepKind.Text, Value = "knobassist" },
                        new MacroStep { Kind = StepKind.Keys, Value = "enter" },
                    }
                });
            if (MainForm.StartPage?.StartsWith("lights-") == true)
            {
                var l = cfg.Lighting;
                var preset = MainForm.StartPage[7..];
                bool bottom = preset.EndsWith("-bottom");
                if (bottom) preset = preset[..^7];
                l.Mode = preset switch { "effect" or "numberfx" => "Effect", "custom" or "modekeys" or "numberkey" => "Custom", "sound" => "Sound", "starry" => "Starry", _ => "Keep" };
                if (preset == "numberfx") { l.NumberKey.Enabled = true; l.NumberKey.Effect = "Solid"; }
                if (preset == "modekeys") l.ModeColor = "Keys";
                if (preset == "numberkey") { l.NumberKey.Enabled = true; l.NumberKey.Effect = "Breathe"; cfg.ActiveMode = Math.Min(1, cfg.Modes.Count - 1); }
                if (l.Mode == "Custom" && l.Keys.Count == 0)
                    foreach (var k in LedLayout.Keys)
                        l.Keys[k.Led] = k.Label is "W" or "A" or "S" or "D" or "Space" ? "#ff3b30" : k.Row == 0 ? "#0a84ff" : "#5e5ce6";
                MainForm.StartPage = bottom ? "lights-bottom" : "lights";
            }
            if (MainForm.StartPage is "combo" or "combo-top")
            {
                var m = cfg.Modes[Math.Clamp(cfg.ActiveMode, 0, cfg.Modes.Count - 1)];
                m.TurnRight = new KnobAction(ActionType.KeyCombo, 1, "ctrl+tab");
                m.TurnLeft = new KnobAction(ActionType.KeyCombo, 1, "ctrl+shift+tab");
                m.Press = new KnobAction(ActionType.Macro, 1, "demo0001");
                MainForm.StartPage = MainForm.StartPage == "combo" ? "mode-bottom" : "mode";
            }
        }
        var host = new Form(); // invisible marshalling control for the hook
        _ = host.Handle;

        using var engine = _engine = new Engine(cfg, host);
        if (shot == null && !engine.Start())
        {
            MessageBox.Show("Could not install the keyboard hook.", "KnobAssist", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        if (shot != null)
        {
            var w = new MainForm(engine, shot);
            w.ShotDone += () => Application.Exit();
            w.Show();
            Application.Run();
            return 0;
        }

        MainForm.MigrateAutoStart();
        using var lights = Lights = new LightEngine(() => engine.Config, () =>
        {
            var m = engine.CurrentMode();
            return (m, engine.Config.Modes.IndexOf(m));
        });
        engine.ConfigChanged += lights.Apply;
        var osd = new Osd();
        engine.Hud += (title, level) =>
        {
            TrayIcon.Current?.Sync();
            if (engine.Config.ShowOsd) osd.Flash(title, level);
        };
        engine.HudMode += (names, index, dir) =>
        {
            if (engine.Config.ShowOsd) osd.FlashMode(names, index, dir);
        };
        engine.ConfigChanged += () => TrayIcon.Current?.Sync();

        using var tray = new TrayIcon(engine, ShowSettings);
        if (!args.Contains("--tray")) ShowSettings();

        Application.Run();
        return 0;
    }

    /// <summary>Capture the mode-switch HUD mid-slide and at rest, side by side, for visual checks.</summary>
    static int HudShot(string png)
    {
        var osd = new Osd();
        var names = new[] { "Volume", "Scroll", "Brightness" };
        osd.FlashMode(names, 0, 1);
        osd.FlashMode(names, 1, 1);
        long start = Environment.TickCount64;
        var frames = new List<Bitmap>();
        foreach (int at in new[] { 40, 110, 200, 450 })
        {
            while (Environment.TickCount64 - start < at) { Application.DoEvents(); Thread.Sleep(5); }
            var b = new Bitmap(osd.Width, osd.Height);
            osd.DrawToBitmap(b, new Rectangle(0, 0, osd.Width, osd.Height));
            frames.Add(b);
        }
        using var sheet = new Bitmap(frames.Sum(f => f.Width) + 10 * (frames.Count + 1), frames[0].Height + 20);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(128, 128, 128));
            int x = 10;
            foreach (var f in frames) { g.DrawImage(f, x, 10); x += f.Width + 10; f.Dispose(); }
        }
        sheet.Save(png);
        return 0;
    }

    /// <summary>
    /// `--lightprobe [out.txt]`: list the keyboard's HID collections and send the read-only
    /// status query to the lighting interface. Changes nothing on the keyboard.
    /// </summary>
    static int LightProbe(string[] args)
    {
        var lines = new List<string>();
        lines.AddRange(KeyboardLights.Describe(KeyboardLights.Vid));
        var ctl = KeyboardLights.FindControlInterfaces();
        lines.Add($"lighting interfaces found: {ctl.Count}");
        int code = 2;
        using (var kb = KeyboardLights.Open())
        {
            if (kb == null) lines.Add("could not open the lighting interface");
            else
            {
                var s = kb.QueryStatus();
                lines.Add(s == null
                    ? $"status query: no reply ({kb.Connection})"
                    : $"status query: reply OK ({kb.Connection}), battery {s.Battery?.ToString() ?? "n/a"}, power state {s.Power}");
                code = s == null ? 1 : 0;
            }
        }
        var outPath = Arg(args, "--lightprobe") is { } p && !p.StartsWith("--") ? p
            : Path.Combine(AppContext.BaseDirectory, "lightprobe.txt");
        File.WriteAllLines(outPath, lines);
        return code;
    }

    /// <summary>
    /// `--lighttest [out.txt]`: about 4 s of live frames (a colour sweep across the keys), then
    /// stops. Live frames are not stored, so the keyboard returns to its own lighting after.
    /// </summary>
    static int LightTest(string[] args)
    {
        var lines = new List<string>();
        int code = 0;
        try
        {
            using var kb = KeyboardLights.Open();
            if (kb == null) { lines.Add("lighting interface not found"); code = 2; }
            else
            {
                lines.Add($"opened over the {kb.Connection}");
                kb.EnterLive();
                int frames = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 4000)
                {
                    double t = sw.ElapsedMilliseconds / 1000.0;
                    var buf = new byte[KeyboardLights.LedSlots * 3];
                    foreach (var k in LedLayout.Keys)
                    {
                        // A white bar sweeping left to right over a dim blue base.
                        double d = Math.Abs((k.X + k.W / 2) - (t % 2) / 2 * LedLayout.Width);
                        double v = Math.Max(0, 1 - d / 2.5);
                        buf[k.Led * 3] = (byte)(255 * v);
                        buf[k.Led * 3 + 1] = (byte)(255 * v);
                        buf[k.Led * 3 + 2] = (byte)Math.Max(60, 255 * v);
                    }
                    kb.SendFrame(buf);
                    frames++;
                    Thread.Sleep(45);
                }
                lines.Add($"sent {frames} frames in {sw.ElapsedMilliseconds} ms ({frames * 1000.0 / sw.ElapsedMilliseconds:0} fps)");
                Thread.Sleep(1500);
                var s = kb.QueryStatus();
                lines.Add(s == null ? "status after test: no reply" : $"status after test: OK, battery {s.Battery}");
                if (s == null) code = 1;
            }
        }
        catch (Exception ex) { lines.Add("error: " + ex.Message); code = 3; }
        var outPath = Arg(args, "--lighttest") is { } p && !p.StartsWith("--") ? p
            : Path.Combine(AppContext.BaseDirectory, "lighttest.txt");
        File.WriteAllLines(outPath, lines);
        return code;
    }

    static string Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>
    /// The settings window is created on demand and fully disposed on close,
    /// so the WebView2 processes only exist while it is open.
    /// </summary>
    public static void ShowSettings()
    {
        if (_window == null || _window.IsDisposed)
        {
            _window = new MainForm(_engine);
            _window.FormClosed += (_, _) => { _window.Dispose(); _window = null; };
        }
        _window.Show();
        if (_window.WindowState == FormWindowState.Minimized) _window.WindowState = FormWindowState.Normal;
        _window.Activate();
    }
}
