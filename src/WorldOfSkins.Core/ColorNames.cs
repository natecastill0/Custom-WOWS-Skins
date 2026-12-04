namespace WorldOfSkins.Core;

/// <summary>Names colours in plain words, for lists that would show a hex value otherwise.</summary>
public static class ColorNames
{
    /// <summary>
    /// Returns a name such as "Dark red", "Gray blue", or "Light gray". The name is built from the hue, the
    /// lightness, and the saturation of the colour, so two colours close to each other can share a name.
    /// </summary>
    public static string Describe(Rgb color)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B));
        int min = Math.Min(color.R, Math.Min(color.G, color.B));
        double light = (max + min) / 510.0;
        double chroma = (max - min) / 255.0;
        double saturation = chroma <= 0 ? 0 : chroma / (1 - Math.Abs(2 * light - 1) + 1e-9);

        // Close to the grey axis, and near black or white, the hue does not show.
        if (chroma < 0.06 || saturation < 0.1 || light < 0.06 || light > 0.95)
        {
            return light switch
            {
                < 0.12 => "Black",
                < 0.36 => "Dark gray",
                < 0.64 => "Gray",
                < 0.86 => "Light gray",
                _ => "White",
            };
        }

        double hue;
        if (max == color.R) hue = 60 * ((color.G - color.B) / (double)(max - min));
        else if (max == color.G) hue = 60 * (2 + (color.B - color.R) / (double)(max - min));
        else hue = 60 * (4 + (color.R - color.G) / (double)(max - min));
        if (hue < 0) hue += 360;

        string name = hue switch
        {
            < 15 or >= 345 => "red",
            < 45 => "orange",
            < 70 => "yellow",
            < 165 => "green",
            < 195 => "teal",
            < 255 => "blue",
            < 290 => "purple",
            _ => "pink",
        };
        // Dark orange and dark yellow are not called that.
        bool earth = false;
        if (name == "orange" && light < 0.42) { name = "brown"; earth = true; }
        else if (name == "yellow" && light < 0.36) { name = "olive"; earth = true; }

        string tone = light < (earth ? 0.2 : 0.34) ? "dark " : light > 0.72 ? "light " : "";
        string muted = saturation < 0.3 ? "gray " : "";
        string text = tone + muted + name;
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}
