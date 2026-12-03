namespace WorldOfSkins.Core;

/// <summary>Colours that tell the meshes of a model apart in the preview.</summary>
public static class MeshColors
{
    /// <summary>
    /// First and last hue, in degrees, of the range that no mesh colour uses. The tint of the selected mesh is a
    /// blue in the middle of it.
    /// </summary>
    public const double ReservedHueStart = 180, ReservedHueEnd = 250;

    private const double HueSpan = 360 - (ReservedHueEnd - ReservedHueStart);
    private const double GoldenStep = 0.6180339887498949;
    // Places the first mesh at an orange of 20 degrees.
    private const double FirstTurn = (20 + 360 - ReservedHueEnd) / HueSpan;

    private static readonly (double Saturation, double Value)[] Levels = [(0.85, 0.95), (0.65, 0.85), (0.90, 0.60)];

    /// <summary>
    /// The colour of the mesh with the given index in the model. The same index gives the same colour each time,
    /// and meshes next to each other in the list get hues far apart.
    /// </summary>
    public static Rgb ForIndex(int index)
    {
        uint i = unchecked((uint)index);
        var (saturation, value) = Levels[i % (uint)Levels.Length];
        return FromHsv(Hue(i), saturation, value);
    }

    /// <summary>The hue of the colour of a mesh, in degrees from 0 to 360.</summary>
    public static double HueOf(int index) => Hue(unchecked((uint)index));

    private static double Hue(uint index)
    {
        double turn = (FirstTurn + index * GoldenStep) % 1.0;
        return (ReservedHueEnd + turn * HueSpan) % 360;
    }

    private static Rgb FromHsv(double hue, double saturation, double value)
    {
        double sector = hue / 60 % 6;
        double chroma = value * saturation, second = chroma * (1 - Math.Abs(sector % 2 - 1)), floor = value - chroma;
        var (r, g, b) = (int)sector switch
        {
            0 => (chroma, second, 0.0),
            1 => (second, chroma, 0.0),
            2 => (0.0, chroma, second),
            3 => (0.0, second, chroma),
            4 => (second, 0.0, chroma),
            _ => (chroma, 0.0, second),
        };
        static byte Channel(double c) => (byte)Math.Clamp(Math.Round(c * 255), 0, 255);
        return new Rgb(Channel(r + floor), Channel(g + floor), Channel(b + floor));
    }
}
