namespace KnobAssist;

/// <summary>
/// The AK820 MAX key -> LED table and a 75% drawing grid. LED indices come from the
/// vendor layout file as recovered by openajazz (https://github.com/shrey715/openajazz, MIT).
/// </summary>
public static class LedLayout
{
    public record Key(string Label, int Led, int Row, int Col)
    {
        // Drawing rect in key units (1u = one standard key).
        public double X, Y, W, H = 1;
    }

    public static readonly Key[] Keys =
    {
        new("Esc", 15, 0, 0), new("F1", 14, 0, 1), new("F2", 13, 0, 2), new("F3", 12, 0, 3), new("F4", 11, 0, 4),
        new("F5", 10, 0, 5), new("F6", 9, 0, 6), new("F7", 8, 0, 7), new("F8", 7, 0, 8), new("F9", 6, 0, 9),
        new("F10", 5, 0, 10), new("F11", 4, 0, 11), new("F12", 3, 0, 12), new("Del", 43, 0, 13),
        new("`", 16, 1, 0), new("1", 17, 1, 1), new("2", 18, 1, 2), new("3", 19, 1, 3), new("4", 20, 1, 4),
        new("5", 21, 1, 5), new("6", 22, 1, 6), new("7", 23, 1, 7), new("8", 24, 1, 8), new("9", 25, 1, 9),
        new("0", 26, 1, 10), new("-", 27, 1, 11), new("=", 28, 1, 12), new("Bksp", 29, 1, 13), new("Home", 31, 1, 14),
        new("Tab", 57, 2, 0), new("Q", 56, 2, 1), new("W", 55, 2, 2), new("E", 54, 2, 3), new("R", 53, 2, 4),
        new("T", 52, 2, 5), new("Y", 51, 2, 6), new("U", 50, 2, 7), new("I", 49, 2, 8), new("O", 48, 2, 9),
        new("P", 47, 2, 10), new("[", 46, 2, 11), new("]", 45, 2, 12), new("\\", 44, 2, 13), new("PgUp", 32, 2, 14),
        new("Caps", 58, 3, 0), new("A", 59, 3, 1), new("S", 60, 3, 2), new("D", 61, 3, 3), new("F", 62, 3, 4),
        new("G", 63, 3, 5), new("H", 64, 3, 6), new("J", 65, 3, 7), new("K", 66, 3, 8), new("L", 67, 3, 9),
        new(";", 68, 3, 10), new("'", 69, 3, 11), new("Enter", 70, 3, 12), new("PgDn", 41, 3, 13),
        new("Shift", 90, 4, 0), new("Z", 89, 4, 1), new("X", 88, 4, 2), new("C", 87, 4, 3), new("V", 86, 4, 4),
        new("B", 85, 4, 5), new("N", 84, 4, 6), new("M", 83, 4, 7), new(",", 82, 4, 8), new(".", 81, 4, 9),
        new("/", 80, 4, 10), new("Shift", 79, 4, 11), new("↑", 78, 4, 12), new("End", 42, 4, 13),
        new("Ctrl", 91, 5, 0), new("Win", 92, 5, 1), new("Alt", 93, 5, 2), new("Space", 94, 5, 3),
        new("Alt", 95, 5, 4), new("Fn", 97, 5, 5), new("Ctrl", 98, 5, 6), new("←", 99, 5, 7),
        new("↓", 100, 5, 8), new("→", 101, 5, 9),
    };

    static readonly double[] RowY = { 0, 1.25, 2.25, 3.25, 4.25, 5.25 };

    // Per row, in column order: (gap before, width, extra y).
    static readonly Dictionary<int, (double gap, double w, double dy)[]> RowSpecs = new()
    {
        [0] = new[] { (0.0, 1.0, 0.0) }
            .Concat(Enumerable.Range(0, 12).Select(i => (i is 0 or 4 or 8 ? 0.25 : 0.0, 1.0, 0.0)))
            .Append((1.5, 1.0, 0.0)).ToArray(),
        [1] = Enumerable.Repeat((0.0, 1.0, 0.0), 13).Append((0.0, 2.0, 0.0)).Append((0.25, 1.0, 0.0)).ToArray(),
        [2] = new[] { (0.0, 1.5, 0.0) }.Concat(Enumerable.Repeat((0.0, 1.0, 0.0), 12))
            .Append((0.0, 1.5, 0.0)).Append((0.25, 1.0, 0.0)).ToArray(),
        [3] = new[] { (0.0, 1.75, 0.0) }.Concat(Enumerable.Repeat((0.0, 1.0, 0.0), 11))
            .Append((0.0, 2.25, 0.0)).Append((0.25, 1.0, 0.0)).ToArray(),
        [4] = new[] { (0.0, 2.25, 0.0) }.Concat(Enumerable.Repeat((0.0, 1.0, 0.0), 10))
            .Append((0.0, 1.75, 0.0)).Append((0.25, 1.0, 0.25)).Append((0.0, 1.0, 0.0)).ToArray(),
        [5] = Enumerable.Repeat((0.0, 1.25, 0.0), 3).Append((0.0, 6.25, 0.0))
            .Concat(Enumerable.Repeat((0.0, 1.0, 0.0), 3)).Append((0.25, 1.0, 0.25))
            .Concat(Enumerable.Repeat((0.0, 1.0, 0.25), 2)).ToArray(),
    };

    public static readonly double Width;

    static LedLayout()
    {
        foreach (var (row, spec) in RowSpecs)
        {
            var keys = Keys.Where(k => k.Row == row).OrderBy(k => k.Col).ToArray();
            double x = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                var (gap, w, dy) = spec[i];
                x += gap;
                keys[i].X = x;
                keys[i].Y = RowY[row] + dy;
                keys[i].W = w;
                x += w;
            }
            Width = Math.Max(Width, x);
        }
    }

    public const double Height = 6.5;
}
