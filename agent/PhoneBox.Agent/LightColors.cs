namespace PhoneBox.Agent;

/// <summary>One colour the Lights widget offers. The phone sends only its <paramref name="Id"/>.</summary>
internal sealed record LightColor(string Id, byte R, byte G, byte B)
{
    /// <summary>As OpenRGB writes it: red in the lowest byte.</summary>
    internal uint Rgb => (uint)(R | G << 8 | B << 16);

    /// <summary>The same colour on the CIE 1931 chart, which is how a Hue lamp takes one (sRGB, D65).</summary>
    internal (double X, double Y) Xy
    {
        get
        {
            double r = Linear(R), g = Linear(G), b = Linear(B);
            double x = 0.4124 * r + 0.3576 * g + 0.1805 * b, y = 0.2126 * r + 0.7152 * g + 0.0722 * b, z = 0.0193 * r + 0.1192 * g + 0.9505 * b;
            return (Math.Round(x / (x + y + z), 4), Math.Round(y / (x + y + z), 4));
        }
    }

    private static double Linear(byte v) => v / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
}

/// <summary>The few colours to choose from, picked for how LEDs show them rather than a screen. The panel has the same ids.</summary>
internal static class LightColors
{
    internal const string White = "white";
    internal static readonly LightColor[] All =
    [
        new("red", 255, 0, 0), new("orange", 255, 80, 0), new("yellow", 255, 190, 0), new("green", 0, 255, 0), new("cyan", 0, 255, 255),
        new("blue", 0, 0, 255), new("purple", 128, 0, 255), new("pink", 255, 40, 140), new(White, 255, 255, 255),
    ];

    internal static LightColor? Find(string? id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>The preset at a point of the chart; null when none is close. A lamp moves a colour it can't show to one it can.</summary>
    internal static LightColor? Near(double x, double y) =>
        All.Select(c => (Color: c, Away: Math.Sqrt(Math.Pow(c.Xy.X - x, 2) + Math.Pow(c.Xy.Y - y, 2)))).Where(c => c.Away < 0.025).OrderBy(c => c.Away).FirstOrDefault().Color;
}
