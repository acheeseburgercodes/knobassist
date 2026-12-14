namespace KnobAssist;

internal static class Program
{
    static MainForm _window;
    static Engine _engine;

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Contains("--selftest")) return SelfTest.Run();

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
