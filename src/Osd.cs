using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace KnobAssist;

/// <summary>
/// Click-through HUD near the bottom of the screen.
/// Level mode: title + bar. Mode-switch mode: the old mode name slides out, the new one
/// slides in, and page dots show the position. Follows light/dark; no motion when
/// Windows animations are off.
/// </summary>
public sealed class Osd : Form
{
    string _title = "", _prevTitle;
    int _level = -1;
    float _shown = -1;              // eased bar value
    string[] _modes;                // non-null while showing a mode switch
    int _modeIndex, _dir;
    float _slide = 1;               // 0 -> 1 progress of the slide
    float _dot;                     // eased dot position
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    long _shownAt, _lastFrame, _slideStart;
    bool _dark;
    const float SlideSecs = 0.32f;

    public Osd()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Font = new Font("Segoe UI Variable Text Semibold", 10.5f);
        _timer.Tick += (_, _) => Frame();
    }

    static bool Animate => SystemInformation.UIEffectsEnabled;
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020 | 0x00000008; // NOACTIVATE|TOOLWINDOW|TRANSPARENT|TOPMOST
            return cp;
        }
    }

    void Theme()
    {
        _dark = AppTheme.Dark;
        BackColor = _dark ? Color.FromArgb(44, 44, 48) : Color.FromArgb(250, 250, 252);
    }

    public void Flash(string title, int level = -1)
    {
        Theme();
        bool wasLevel = Visible && _modes == null && _level >= 0;
        _modes = null;
        if (!wasLevel || level < 0 || !Animate) _shown = level;
        _title = title;
        _level = level;
        int w = level >= 0 ? 260 : 0;
        using (var g = CreateGraphics()) w = Math.Max(w, (int)g.MeasureString(title, Font).Width + 64);
        Place(w, level >= 0 ? 74 : 48);
    }

    public void FlashMode(string[] names, int index, int dir)
    {
        Theme();
        bool continuing = Visible && _modes != null;
        _prevTitle = continuing || (_modes == null && Visible) ? _title : names[((index - dir) % names.Length + names.Length) % names.Length];
        if (!continuing) _dot = ((index - dir) % names.Length + names.Length) % names.Length;
        _modes = names;
        _modeIndex = index;
        _dir = dir >= 0 ? 1 : -1;
        _title = names[index];
        _level = -1;
        _slide = Animate ? 0 : 1;
        if (!Animate) _dot = index;
        _slideStart = Environment.TickCount64;
        int w = 220;
        using (var g = CreateGraphics())
            foreach (var n in names) w = Math.Max(w, (int)g.MeasureString(n, Font).Width + 80);
        Place(Math.Min(w, 420), 70);
    }

    void Place(int w, int h)
    {
        Size = new Size(w, h);
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - 72);
        using (var path = Rounded(new Rectangle(0, 0, Width, Height), 16)) Region = new Region(path);
        Opacity = 0.97;
        _shownAt = _lastFrame = Environment.TickCount64;
        if (!Visible) Show();
        Invalidate();
        _timer.Start();
    }

    void Frame()
    {
        long now = Environment.TickCount64;
        float dt = Math.Min((now - _lastFrame) / 1000f, 1 / 30f);
        _lastFrame = now;
        if (_level >= 0 && _shown != _level)
        {
            _shown = _level + (_shown - _level) * MathF.Exp(-dt / 0.12f); // exponential follow
            if (Math.Abs(_shown - _level) < 0.3f) _shown = _level;
            Invalidate();
        }
        if (_modes != null)
        {
            if (_slide < 1)
            {
                _slide = Math.Min(1, (now - _slideStart) / 1000f / SlideSecs);
                Invalidate();
            }
            if (_dot != _modeIndex)
            {
                _dot = _modeIndex + (_dot - _modeIndex) * MathF.Exp(-dt / 0.09f);
                if (Math.Abs(_dot - _modeIndex) < 0.01f) _dot = _modeIndex;
                Invalidate();
            }
        }
        if (now - _shownAt > 1400)
        {
            Opacity = Animate ? Math.Max(0, Opacity - dt / 0.25) : 0;
            if (Opacity <= 0) { _timer.Stop(); Hide(); }
        }
    }

    // Ease-out with a flat finish (smoothstep's second half feel without overshoot).
    static float EaseOut(float t) => 1 - MathF.Pow(1 - t, 3);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fg = _dark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);
        var dim = _dark ? Color.FromArgb(90, 90, 96) : Color.FromArgb(200, 200, 206);
        using (var border = new Pen(_dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(214, 214, 220)))
        using (var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), 16))
            g.DrawPath(border, path);

        if (_modes != null) { PaintMode(g, fg, dim); return; }

        var titleRect = new Rectangle(0, _level >= 0 ? 12 : 0, Width, _level >= 0 ? 24 : Height);
        TextRenderer.DrawText(g, _title, Font, titleRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (_level < 0) return;
        var track = new RectangleF(24, 46, Width - 48, 6);
        using (var t = new SolidBrush(dim))
        using (var p = Rounded(Rectangle.Round(track), 3)) g.FillPath(t, p);
        var fill = new RectangleF(track.X, track.Y, Math.Max(6, track.Width * Math.Clamp(_shown, 0, 100) / 100f), track.Height);
        using (var f = new SolidBrush(fg))
        using (var p = Rounded(Rectangle.Round(fill), 3)) g.FillPath(f, p);
    }

    void PaintMode(Graphics g, Color fg, Color dim)
    {
        float t = EaseOut(_slide);
        float travel = Width * 0.45f;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        g.SetClip(new Rectangle(12, 0, Width - 24, Height));
        if (t < 1 && _prevTitle != null)
        {
            int x = (int)(-_dir * travel * t);
            TextRenderer.DrawText(g, _prevTitle, Font, new Rectangle(x, 10, Width, 30), Mix(fg, BackColor, t), flags);
        }
        int nx = (int)(_dir * travel * (1 - t));
        TextRenderer.DrawText(g, _title, Font, new Rectangle(nx, 10, Width, 30), Mix(fg, BackColor, 1 - t), flags);
        g.ResetClip();

        // Page dots; the current one is a wider pill that glides between positions.
        int n = _modes.Length;
        const float gap = 12, r = 3;
        float total = (n - 1) * gap, x0 = (Width - total) / 2f, y = 50;
        using (var d = new SolidBrush(dim))
            for (int i = 0; i < n; i++) g.FillEllipse(d, x0 + i * gap - r, y - r, r * 2, r * 2);
        float cx = x0 + _dot * gap;
        using (var a = new SolidBrush(fg))
        using (var p = Rounded(Rectangle.Round(new RectangleF(cx - 7, y - r, 14, r * 2)), 3)) g.FillPath(a, p);
    }

    static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    static GraphicsPath Rounded(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
