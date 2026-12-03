namespace WorldOfSkins.Core;

/// <summary>
/// Finds the texture of a model that shows the same picture as a texture file. Used when the names do not tell:
/// a model saved by another tool can lose the image names that a ship export carries.
/// </summary>
public static class TextureMatch
{
    /// <summary>Cells along each side of a print.</summary>
    public const int Side = 16;

    /// <summary>Largest difference per colour channel, of 255, between two cells that show the same picture.</summary>
    public const int Tolerance = 2;

    /// <summary>
    /// Smallest share of equal cells for a match. Ship exports blank out a part of some images, the gun textures
    /// for one, so a little under half of the picture has to be enough.
    /// </summary>
    public const double Enough = 0.4;

    /// <summary>The best share has to lead the next one by this much. Plain paint looks alike on many textures.</summary>
    public const double Lead = 0.15;

    /// <summary>
    /// Reduces an image to the mean colour of each cell of a 16 by 16 grid, three bytes per cell. Images of the
    /// same picture at different sizes give nearly the same print.
    /// </summary>
    public static byte[] Print(PixelBuffer image)
    {
        var sums = new long[Side * Side * 3];
        var counts = new int[Side * Side];
        // Large images are read every few pixels: a cell still averages a thousand samples or more.
        int step = Math.Max(1, Math.Max(image.Width, image.Height) / 512);
        var data = image.Data;
        for (int y = 0; y < image.Height; y += step)
        {
            int row = Math.Min(Side - 1, y * Side / image.Height) * Side;
            for (int x = 0; x < image.Width; x += step)
            {
                int cell = row + Math.Min(Side - 1, x * Side / image.Width);
                int i = (y * image.Width + x) * 4;
                sums[cell * 3] += data[i];
                sums[cell * 3 + 1] += data[i + 1];
                sums[cell * 3 + 2] += data[i + 2];
                counts[cell]++;
            }
        }
        var print = new byte[sums.Length];
        for (int cell = 0; cell < counts.Length; cell++)
        {
            if (counts[cell] == 0) continue;
            for (int c = 0; c < 3; c++) print[cell * 3 + c] = (byte)(sums[cell * 3 + c] / counts[cell]);
        }
        return print;
    }

    /// <summary>Prints of the base colour images of a model, by texture key. See-through materials are left out.</summary>
    public static Dictionary<string, byte[]> Prints(ShipModel model)
    {
        var prints = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var material in model.Materials)
        {
            if (material.Blend || material.BaseColor is not { } image || prints.ContainsKey(material.TextureKey)) continue;
            prints[material.TextureKey] = Print(image);
        }
        return prints;
    }

    /// <summary>Share of the cells, from 0 to 1, that show the same colour in two prints.</summary>
    public static double Share(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0;
        int same = 0;
        for (int i = 0; i < a.Length; i += 3)
        {
            if (Math.Abs(a[i] - b[i]) <= Tolerance && Math.Abs(a[i + 1] - b[i + 1]) <= Tolerance && Math.Abs(a[i + 2] - b[i + 2]) <= Tolerance) same++;
        }
        return same * 3.0 / a.Length;
    }

    /// <summary>
    /// Returns the key of the print that shares the most cells with the texture. Null when the share is under
    /// <see cref="Enough"/>, when another print comes within <see cref="Lead"/> of it, or when the texture is one
    /// plain colour, which any plain image of that colour would match.
    /// </summary>
    public static string? Find(byte[] texture, IEnumerable<KeyValuePair<string, byte[]>> prints)
    {
        if (IsPlain(texture)) return null;
        string? best = null;
        double most = 0, next = 0;
        foreach (var (key, print) in prints)
        {
            double share = Share(texture, print);
            if (share > most)
            {
                next = most;
                most = share;
                best = key;
            }
            else if (share > next)
            {
                next = share;
            }
        }
        return most >= Enough && most - next >= Lead ? best : null;
    }

    private static bool IsPlain(byte[] print)
    {
        for (int i = 3; i < print.Length; i++)
        {
            if (Math.Abs(print[i] - print[i % 3]) > 2) return false;
        }
        return true;
    }
}
