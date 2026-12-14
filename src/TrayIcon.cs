using System.Drawing.Drawing2D;

namespace KnobMapper;

public sealed class TrayIcon : IDisposable
{
    public static TrayIcon Current;
    readonly NotifyIcon _icon;
    readonly Engine _engine;
    readonly Action _show;
    readonly ToolStripMenuItem _pause, _modes;

    public TrayIcon(Engine engine, Action showSettings)
    {
        Current = this;
        _engine = engine;
        _show = showSettings;
        var menu = new ContextMenuStrip { ShowImageMargin = false, Font = new Font("Segoe UI Variable Text", 9.5f) };
        menu.Items.Add("Settings…", null, (_, _) => _show());
        _modes = new ToolStripMenuItem("Mode");
        menu.Items.Add(_modes);
        _pause = new ToolStripMenuItem("Pause Knob Mapper", null, (_, _) =>
        {
            _engine.Config.Paused = !_engine.Config.Paused;
            _engine.Config.Save();
            _engine.RaiseConfigChanged();
        });
        menu.Items.Add(_pause);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Knob Mapper", null, (_, _) => Application.Exit());
        menu.Opening += (_, _) => BuildModes();

        _icon = new NotifyIcon { Icon = Make(), ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _show(); };
        Sync();
    }

    void BuildModes()
    {
        _modes.DropDownItems.Clear();
        var cfg = _engine.Config;
        for (int i = 0; i < cfg.Modes.Count; i++)
        {
            int idx = i;
            var item = new ToolStripMenuItem(cfg.Modes[i].Name) { Checked = i == cfg.ActiveMode };
            item.Click += (_, _) => { cfg.ActiveMode = idx; cfg.Save(); _engine.RaiseConfigChanged(); };
            _modes.DropDownItems.Add(item);
        }
    }

    public void Sync()
    {
        var cfg = _engine.Config;
        _pause.Checked = cfg.Paused;
        var mode = cfg.Modes[Math.Clamp(cfg.ActiveMode, 0, cfg.Modes.Count - 1)].Name;
        var tip = cfg.Paused ? "Knob Mapper (paused)" : "Knob Mapper · " + mode;
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    /// <summary>A small knob glyph: ring with an indicator notch.</summary>
    public static Icon Make()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var body = new SolidBrush(Color.FromArgb(58, 58, 64));
            using var ring = new Pen(Color.FromArgb(10, 132, 255), 3f);
            using var notch = new Pen(Color.White, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.FillEllipse(body, 3, 3, 26, 26);
            g.DrawEllipse(ring, 3, 3, 26, 26);
            g.DrawLine(notch, 16, 16, 22, 9);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
