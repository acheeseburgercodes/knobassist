namespace KnobAssist;

/// <summary>
/// KnobAssist's own drawing of the keyboard's built-in effects. The keyboard can't recolour one key
/// on top of an effect it runs itself, so to keep a key lit (the mode number key, indicator keys)
/// KnobAssist draws the effect frame by frame and puts the key on top. These follow the same
/// effects, colours, speed, brightness and direction; they're close to the keyboard's own versions,
/// not pixel-identical.
/// </summary>
public sealed class EffectRenderer
{
    static readonly (byte, byte, byte)[] Palette =
        { (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (255, 0, 255), (0, 255, 255), (255, 255, 255) };

    readonly Random _rng = new();
    readonly float[] _star = new float[KeyboardLights.LedSlots];
    readonly bool[] _rising = new bool[KeyboardLights.LedSlots];
    readonly float[] _starHue = new float[KeyboardLights.LedSlots];
    readonly double[] _phase = new double[KeyboardLights.LedSlots];
    readonly List<(double x, double y, double speed, float hue)> _drops = new();

    public EffectRenderer()
    {
        for (int i = 0; i < _phase.Length; i++) _phase[i] = _rng.NextDouble();
    }

    /// <summary>One frame of built-in effect <paramref name="effect"/> (1..19), 108 × RGB.</summary>
    public byte[] Frame(int effect, int color, int brightness, int speed, int direction, double t, float dt)
    {
        var buf = new byte[KeyboardLights.LedSlots * 3];
        double rate = 0.12 + 0.16 * Math.Clamp(speed, 1, 5);          // cycles per second
        double bright = Math.Clamp(brightness, 1, 5) / 5.0;
        bool rainbow = color < 0 || color >= Palette.Length;
        double W = LedLayout.Width, H = 6.0;
        double cx = W / 2, cy = 2.9;

        if (effect == 16) StepRain(rate, dt, W);
        if (effect == 2) StepStars(rate, dt);

        foreach (var k in LedLayout.Keys)
        {
            double x = (k.X + k.W / 2) / W, y = (k.Y + 0.5) / H;         // 0..1
            if (direction == 1) x = 1 - x;
            double v;                                                     // brightness 0..1
            double hue;                                                   // used when rainbow
            switch (effect)
            {
                case 1: // left and right ripples
                    v = Wave(x * 1.6 - t * rate); hue = (x * 300 + t * 40) % 360; break;
                case 2: // starry dots
                    v = _star[k.Led]; hue = _starHue[k.Led]; break;
                case 3: // up and down ripples
                    v = Wave(y * 1.4 - t * rate); hue = (y * 300 + t * 40) % 360; break;
                case 4: // bidirectional burst: out from the middle
                    v = Wave(Math.Abs(x - 0.5) * 2.4 - t * rate); hue = (Math.Abs(x - 0.5) * 500 + t * 40) % 360; break;
                case 5: // spectrum cycle: whole keyboard through the colours
                    v = 1; hue = (t * rate * 120) % 360; rainbow = true; break;
                case 6: // kaleidoscope: rings out from the centre
                {
                    double dx = (k.X + k.W / 2 - cx) / W, dy = (k.Y + 0.5 - cy) / W * 2.2;
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    v = Wave(d * 3 - t * rate); hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 180 + t * 50) % 360; break;
                }
                case 7: // static colour
                    v = 1; hue = x * 330; break;
                case 8: // breathing
                    v = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t * rate * 0.6); hue = (t * 30) % 360; break;
                case 9: // cross: a vertical and a horizontal line sweeping
                {
                    double px = (t * rate) % 1, py = (t * rate * 0.7) % 1;
                    v = Math.Max(Band(x, px, 0.08), Band(y, py, 0.12)); hue = (x * 200 + y * 160 + t * 40) % 360; break;
                }
                case 11: // single-key breathing: every key on its own rhythm
                    v = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (t * rate * 0.7 + _phase[k.Led])); hue = _phase[k.Led] * 360; break;
                case 12: // scrolling picture: colours sliding sideways
                    v = rainbow ? 1 : Wave(x * 2 - t * rate * 0.5); hue = ((x - t * rate * 0.5) * 360 % 360 + 360) % 360; break;
                case 15: // top and bottom: the top half and bottom half take turns
                {
                    double phase = (t * rate) % 1;
                    bool top = y < 0.5;
                    v = top ? Wave(phase) : Wave(phase + 0.5); hue = ((top ? 0 : 180) + t * 30) % 360; break;
                }
                case 16: // rain
                    v = RainAt(k.X + k.W / 2, k.Y + 0.5, out hue); break;
                case 17: // windmill: blades turning around the centre
                {
                    double ang = Math.Atan2((k.Y + 0.5 - cy) * 2.2, k.X + k.W / 2 - cx);
                    v = Wave(ang / (2 * Math.PI) * 4 - t * rate); hue = ((ang / Math.PI * 180) + 180 + t * 60) % 360; break;
                }
                case 18: // sine wave
                {
                    double curve = 0.5 + 0.38 * Math.Sin(2 * Math.PI * (x - t * rate * 0.5));
                    v = Band(y, curve, 0.16); hue = (x * 330) % 360; break;
                }
                case 19: // galloping: a bright band running across
                    v = Band(x, (t * rate * 0.8) % 1.2 - 0.1, 0.12); hue = (x * 330 + t * 40) % 360; break;
                default:
                    v = 1; hue = x * 330; break;
            }
            var (r, g, b) = rainbow ? Hue(hue) : Palette[color];
            double f = Math.Clamp(v, 0, 1) * bright;
            buf[k.Led * 3] = (byte)(r * f);
            buf[k.Led * 3 + 1] = (byte)(g * f);
            buf[k.Led * 3 + 2] = (byte)(b * f);
        }
        return buf;
    }

    // Smooth 0..1 wave, period 1.
    static double Wave(double p) => 0.5 + 0.5 * Math.Cos(2 * Math.PI * p);

    // 1 at the centre of a band, fading to 0 at +/- width.
    static double Band(double p, double centre, double width) => Math.Max(0, 1 - Math.Abs(p - centre) / width);

    void StepStars(double rate, float dt)
    {
        double spawn = 6 + rate * 12;
        int n = (int)(spawn * dt);
        if (_rng.NextDouble() < spawn * dt - n) n++;
        for (int i = 0; i < n; i++)
        {
            int led = LedLayout.Keys[_rng.Next(LedLayout.Keys.Length)].Led;
            if (_star[led] < 0.05f) { _rising[led] = true; _starHue[led] = _rng.Next(360); }
        }
        float s = (float)(0.6 + rate * 1.6);
        foreach (var k in LedLayout.Keys)
        {
            int led = k.Led;
            if (_rising[led]) { _star[led] += dt * s * 6; if (_star[led] >= 1) { _star[led] = 1; _rising[led] = false; } }
            else _star[led] = Math.Max(0, _star[led] - dt * s);
        }
    }

    void StepRain(double rate, float dt, double width)
    {
        double spawn = 4 + rate * 14;
        int n = (int)(spawn * dt);
        if (_rng.NextDouble() < spawn * dt - n) n++;
        for (int i = 0; i < n; i++) _drops.Add((_rng.NextDouble() * width, -0.5, 4 + rate * 10, _rng.Next(360)));
        for (int i = _drops.Count - 1; i >= 0; i--)
        {
            var d = _drops[i];
            d.y += d.speed * dt;
            if (d.y > 7.5) _drops.RemoveAt(i); else _drops[i] = d;
        }
    }

    double RainAt(double kx, double ky, out double hue)
    {
        double best = 0; hue = 200;
        foreach (var d in _drops)
        {
            if (Math.Abs(d.x - kx) > 0.7) continue;
            double behind = d.y - ky;                  // the drop's head and a fading tail above it
            if (behind < -0.5 || behind > 2.5) continue;
            double v = behind < 0 ? 1 + behind * 2 : 1 - behind / 2.5;
            if (v > best) { best = v; hue = d.hue; }
        }
        return best;
    }

    static (byte, byte, byte) Hue(double h)
    {
        h = ((h % 360) + 360) % 360;
        double x = 1 - Math.Abs(h / 60 % 2 - 1);
        (double r, double g, double b) = h switch
        {
            < 60 => (1.0, x, 0.0), < 120 => (x, 1.0, 0.0), < 180 => (0.0, 1.0, x),
            < 240 => (0.0, x, 1.0), < 300 => (x, 0.0, 1.0), _ => (1.0, 0.0, x)
        };
        return ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }
}
