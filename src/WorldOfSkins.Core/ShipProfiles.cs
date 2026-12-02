namespace WorldOfSkins.Core;

/// <summary>A placement offered for a stamp. Position and size are fractions of the texture size.</summary>
public sealed record StampPreset(string Name, double X, double Y, double Size, bool Flip = false, double Rotation = 0)
{
    public SkinStamp ToStamp(string imagePath) => new(imagePath, X, Y, Size, Rotation, Flip, Name: Name);
}

/// <summary>What is known about one texture of a ship: its parts by colour, its outlined areas, and where stamps go.</summary>
public sealed record SheetProfile
{
    /// <summary>File name of the texture without its extension.</summary>
    public required string Stem { get; init; }

    public required string Label { get; init; }
    public PaintRegion[] Regions { get; init; } = [];
    public PaintArea[] Areas { get; init; } = [];
    public bool CoverStripes { get; init; }
    public int StripeImage { get; init; }
    public double ImageScale { get; init; } = 1;

    /// <summary>Placements offered when a stamp is added to this texture.</summary>
    public StampPreset[] Presets { get; init; } = [];

    /// <summary>Start of the file name of the image that takes the default placements, such as "character".</summary>
    public string? StampFile { get; init; }

    public StampPreset[] Stamps { get; init; } = [];
}

/// <summary>How a colour is taken from a pattern image for the parts with a given label.</summary>
/// <param name="Images">Pattern image slots to read, the first loaded one is used.</param>
/// <param name="Accent">True for the most saturated colour, false for the darkest.</param>
/// <param name="Luma">Brightness the colour is brought to, 0 to 255.</param>
public sealed record ColorRule(string Label, int[] Images, bool Accent, double Luma);

/// <summary>Settings for the textures of one ship, worked out on its game files.</summary>
public sealed record ShipProfile
{
    public required string Name { get; init; }

    /// <summary>Pattern image slots the fills refer to, with their default sizes. The paths are empty.</summary>
    public PatternImage[] Images { get; init; } = [];

    public double Saturation { get; init; } = 1;
    public double Gamma { get; init; } = 1;
    public double Contrast { get; init; } = 1;
    public SheetProfile[] Sheets { get; init; } = [];
    public ColorRule[] ColorRules { get; init; } = [];

    /// <summary>
    /// Makes sure the recipe has the pattern image slots of the profile and returns, for each slot of the profile,
    /// its index in the recipe.
    /// </summary>
    public int[] EnsureImages(SkinRecipe recipe)
    {
        var images = recipe.Images.ToList();
        var map = new int[Images.Length];
        for (int i = 0; i < Images.Length; i++)
        {
            int at = images.FindIndex(image => string.Equals(image.Name, Images[i].Name, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = images.Count;
                images.Add(Images[i]);
            }
            map[i] = at;
        }
        if (images.Count != recipe.Images.Length) recipe.Images = [.. images];
        return map;
    }

    /// <summary>Builds the sheet for a texture of this ship, with the fills pointing at the recipe's pattern images.</summary>
    public SkinSheet CreateSheet(SkinRecipe recipe, SheetProfile sheet, string texturePath)
    {
        var map = EnsureImages(recipe);
        int Slot(int index) => index >= 0 && index < map.Length ? map[index] : index;
        return new SkinSheet
        {
            BaseTexturePath = texturePath,
            TargetPath = ModInstaller.DeriveRelativePath(texturePath) ?? ModInstaller.GuessRelativePath(texturePath),
            RegionMask = true,
            Regions = sheet.Regions.Select(r => r.Fill == FillKind.Image ? r with { Image = Slot(r.Image) } : r).ToArray(),
            Areas = sheet.Areas.Select(a => a.Fill == FillKind.Image ? a with { Image = Slot(a.Image) } : a).ToArray(),
            CoverStripes = sheet.CoverStripes,
            StripeImage = Slot(sheet.StripeImage),
            ImageScale = sheet.ImageScale,
        };
    }

    /// <summary>
    /// Takes the colours of the labelled parts from the loaded pattern images, by the rules of the profile.
    /// Returns the colour for each label that could be worked out.
    /// </summary>
    public Dictionary<string, Rgb> MatchColors(SkinRecipe recipe, Func<string, PixelBuffer?> image)
    {
        var map = EnsureImages(recipe);
        var found = new Dictionary<string, Rgb>();
        foreach (var rule in ColorRules)
        {
            foreach (int slot in rule.Images)
            {
                string path = recipe.Images[map[slot]].Path;
                if (string.IsNullOrEmpty(path) || image(path) is not { } pixels) continue;
                var palette = PatternColors.Palette(pixels);
                if (palette.Count == 0) continue;
                var pick = rule.Accent ? PatternColors.Accent(palette) : PatternColors.Darkest(palette);
                found[rule.Label] = PatternColors.FitLuma(pick, rule.Luma);
                break;
            }
        }
        return found;
    }
}

/// <summary>Colours read from pattern images.</summary>
public static class PatternColors
{
    /// <summary>Up to six main colours of an image with the share of the image each covers, largest first.</summary>
    public static IReadOnlyList<(Rgb Color, double Share)> Palette(PixelBuffer image, int count = 6)
    {
        var small = image.Resize(48, 48);
        var pixels = new List<Rgb>(48 * 48);
        for (int i = 0; i < small.Data.Length; i += 4)
        {
            if (small.Data[i + 3] > 8) pixels.Add(new Rgb(small.Data[i + 2], small.Data[i + 1], small.Data[i]));
        }
        if (pixels.Count == 0) return [];

        static int Channel(Rgb c, int index) => index switch { 0 => c.R, 1 => c.G, _ => c.B };
        var boxes = new List<List<Rgb>> { pixels };
        while (boxes.Count < count)
        {
            int pick = -1, channel = 0;
            double widest = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2) continue;
                for (int c = 0; c < 3; c++)
                {
                    int lo = boxes[i].Min(p => Channel(p, c)), hi = boxes[i].Max(p => Channel(p, c));
                    double spread = (hi - lo) * Math.Sqrt(boxes[i].Count);
                    if (spread > widest) { widest = spread; pick = i; channel = c; }
                }
            }
            if (pick < 0) break;
            var sorted = boxes[pick].OrderBy(p => Channel(p, channel)).ToList();
            int half = sorted.Count / 2;
            boxes[pick] = sorted.GetRange(0, half);
            boxes.Add(sorted.GetRange(half, sorted.Count - half));
        }
        return boxes.Where(b => b.Count > 0)
            .Select(b => (new Rgb((byte)Math.Round(b.Average(p => p.R)), (byte)Math.Round(b.Average(p => p.G)), (byte)Math.Round(b.Average(p => p.B))),
                b.Count / (double)pixels.Count))
            .OrderByDescending(c => c.Item2).ToList();
    }

    /// <summary>Distinct colours of several images, at most <paramref name="limit"/>, for picking by hand.</summary>
    public static IReadOnlyList<Rgb> Swatches(IEnumerable<PixelBuffer> images, int limit = 12)
    {
        var found = new List<Rgb>();
        foreach (var image in images)
        {
            foreach (var (color, _) in Palette(image))
            {
                if (!found.Any(f => Math.Sqrt(Math.Pow(f.R - color.R, 2) + Math.Pow(f.G - color.G, 2) + Math.Pow(f.B - color.B, 2)) < 24))
                    found.Add(color);
            }
        }
        return found.Take(limit).ToList();
    }

    private static double Luma(Rgb c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    private static double Saturation(Rgb c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        return max == 0 ? 0 : (max - Math.Min(c.R, Math.Min(c.G, c.B))) / (double)max;
    }

    // Colours that cover less than 4% of the image are left out, unless nothing else is there.
    private static List<(Rgb Color, double Share)> Body(IReadOnlyList<(Rgb Color, double Share)> palette)
    {
        var body = palette.Where(c => c.Share >= 0.04).ToList();
        return body.Count > 0 ? body : [.. palette];
    }

    public static Rgb Darkest(IReadOnlyList<(Rgb Color, double Share)> palette) => Body(palette).OrderBy(c => Luma(c.Color)).First().Color;

    /// <summary>The most saturated colour, or the darkest when the image has no strong colour.</summary>
    public static Rgb Accent(IReadOnlyList<(Rgb Color, double Share)> palette)
    {
        var pick = Body(palette).OrderByDescending(c => Saturation(c.Color)).First().Color;
        return Saturation(pick) > 0.18 ? pick : Darkest(palette);
    }

    /// <summary>Scales a colour to a brightness, by at most 0.4 to 1.6 times.</summary>
    public static Rgb FitLuma(Rgb color, double luma)
    {
        double current = Luma(color);
        double k = Math.Clamp(luma / (current <= 0 ? 1 : current), 0.4, 1.6);
        static byte Channel(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        return new Rgb(Channel(color.R * k), Channel(color.G * k), Channel(color.B * k));
    }
}

/// <summary>The built-in ship profiles.</summary>
public static class ShipProfiles
{
    private const double Sheet = 4096;

    private static double[] Outline(params int[] pixels) => pixels.Select(p => p / Sheet).ToArray();

    private static PaintRegion Part(string label, int r, int g, int b, int image) =>
        new(new Rgb((byte)r, (byte)g, (byte)b), true, 0, FillKind.Image, image, default, label);

    private static PaintRegion Part(string label, int r, int g, int b, string colour) =>
        new(new Rgb((byte)r, (byte)g, (byte)b), true, 0, FillKind.Color, 0, Rgb.FromHex(colour), label);

    private static PaintRegion Kept(string label, int r, int g, int b) =>
        new(new Rgb((byte)r, (byte)g, (byte)b), false, 0, FillKind.Pattern, 0, default, label);

    // A strip of the hull texture that shows one side of the ship. The preset sits at 88% of the strip height.
    private static StampPreset Strip(string name, int top, int bottom, bool mid, bool flip) =>
        new(name, (mid ? 2600 : 1200) / Sheet, (top + bottom) / 2.0 / Sheet, (bottom - top) * 0.88 / Sheet, flip);

    private const int Hull = 0, Deck = 1, Super = 2, Gun = 3;

    private static readonly PaintRegion[] GunParts =
    [
        Part("Gun paint", 113, 136, 148, Gun), Part("Gun paint", 97, 112, 120, Gun),
        Kept("Dark metal", 45, 45, 45), Kept("Dark metal", 10, 10, 10), Kept("Dark metal", 28, 30, 34), Kept("Dark metal", 57, 65, 72),
        Kept("Bare metal", 151, 151, 151), Kept("Bare metal", 102, 100, 97), Kept("Bare metal", 80, 88, 94), Kept("Wood", 86, 71, 57),
    ];

    /// <summary>
    /// Italian battleship Lepanto. Colours, outlines, and placements come from the Lepanto Skin Maker on the main
    /// branch of this repository; positions are pixels on the 4096-pixel sheets.
    /// </summary>
    public static ShipProfile Lepanto { get; } = new()
    {
        Name = "Lepanto",
        Images =
        [
            new PatternImage("", 0.4, Name: "Hull pattern"),
            new PatternImage("", 0.55, Name: "Deck pattern"),
            new PatternImage("", 0.48, 0.45, new Rgb(240, 228, 205), "Superstructure pattern"),
            new PatternImage("", 0.4, Name: "Gun pattern"),
        ],
        Saturation = 1.3, Gamma = 0.78, Contrast = 1.1,
        ColorRules =
        [
            new ColorRule("Waterline band", [Hull, Deck, Super], true, 45),
            new ColorRule("Dark patches", [Hull, Deck, Super], false, 40),
            new ColorRule("Dark areas", [Super, Hull, Deck], false, 40),
        ],
        Sheets =
        [
            new SheetProfile
            {
                Stem = "ISB007_Lepanto_1945_a", Label = "Hull",
                Regions =
                [
                    Part("Hull sides", 112, 136, 148, Hull), Part("Hull sides", 101, 121, 129, Hull),
                    Part("Waterline band", 79, 76, 60, "#5c1422"), Part("Waterline band", 94, 91, 77, "#5c1422"),
                    Part("Deck areas", 60, 64, 63, Deck),
                    Part("Dark patches", 38, 38, 36, "#46261c"),
                    Kept("Markings", 174, 176, 176),
                ],
                Presets =
                [
                    Strip("Port bow", 3640, 3958, false, false), Strip("Starboard bow", 3205, 3508, false, true),
                    Strip("Port midships", 2520, 2739, true, false), Strip("Starboard midships", 2862, 3074, true, true),
                    Strip("Port stern", 1827, 2036, false, false), Strip("Starboard stern", 2168, 2377, false, true),
                ],
                StampFile = "character",
                Stamps =
                [
                    new("Port bow", 1200 / Sheet, 3799 / Sheet, 290 / Sheet), new("Port bow", 3000 / Sheet, 3799 / Sheet, 290 / Sheet),
                    new("Starboard bow", 1200 / Sheet, 3356 / Sheet, 270 / Sheet, true), new("Starboard bow", 3000 / Sheet, 3356 / Sheet, 270 / Sheet, true),
                    new("Port midships", 2600 / Sheet, 2630 / Sheet, 185 / Sheet), new("Starboard midships", 2600 / Sheet, 2968 / Sheet, 180 / Sheet, true),
                ],
            },
            new SheetProfile
            {
                Stem = "ISB007_Lepanto_1945_DeckHouse_a", Label = "Superstructure and decks",
                Regions =
                [
                    Part("Walls", 112, 136, 148, Super), Part("Walls", 101, 121, 129, Super),
                    Part("Dark areas", 60, 64, 63, "#0c1a36"),
                    Kept("Red stripes", 160, 50, 50), Kept("White paint", 190, 190, 190), Kept("Wood", 105, 85, 65),
                    Kept("Olive paint", 79, 76, 60), Kept("Black", 30, 30, 30), Kept("Red-brown", 120, 70, 50),
                ],
                Areas =
                [
                    new PaintArea
                    {
                        Name = "Foredeck wedge", Image = Deck, Striped = true,
                        Points = Outline(0, 1476, 1287, 1576, 2191, 1776, 2775, 2060, 2775, 2163, 1867, 2635, 48, 2763, 0, 2731),
                    },
                    new PaintArea
                    {
                        Name = "Wooden deck", Image = Deck,
                        Points = Outline(2266, 500, 2300, 373, 3442, 27, 4095, 24, 4095, 1190, 3650, 1170, 3000, 1040, 2500, 880, 2303, 787, 2266, 657),
                    },
                    new PaintArea
                    {
                        Name = "Round platform", Image = Deck,
                        Points = Outline(3220, 1120, 3680, 1120, 3720, 1700, 3700, 1900, 3400, 1930, 3300, 1500),
                    },
                ],
                CoverStripes = true, StripeImage = Deck,
                // Seen from above the bow is at the right and the texture is flipped top to bottom, so an upright
                // image is mirrored and turned half a circle.
                Presets =
                [
                    new("Along the deck", 1750 / Sheet, 2130 / Sheet, 640 / Sheet, true, 180),
                    new("Along the deck, reversed", 1750 / Sheet, 2130 / Sheet, 640 / Sheet, true, 0),
                    new("Across the deck", 1750 / Sheet, 2130 / Sheet, 640 / Sheet, true, 90),
                    new("Across the deck, reversed", 1750 / Sheet, 2130 / Sheet, 640 / Sheet, true, 270),
                ],
                StampFile = "character2",
                Stamps = [new("Deck stripes", 1750 / Sheet, 2130 / Sheet, 640 / Sheet, true, 180)],
            },
            // The gun textures are smaller, so the pattern is enlarged to keep its size on the model.
            new SheetProfile { Stem = "IGM068_381mm_50_quad_OTTO_a", Label = "Main guns", Regions = GunParts, ImageScale = 4 },
            new SheetProfile { Stem = "IGS014_152mm55_barrels_3_M1936_a", Label = "Secondary guns, 152 mm", Regions = GunParts, ImageScale = 4.4 },
            new SheetProfile { Stem = "IGS034_90mm50_barrels_2_M1939_a", Label = "Secondary guns, 90 mm", Regions = GunParts, ImageScale = 4.4 },
        ],
    };

    public static IReadOnlyList<ShipProfile> All { get; } = [Lepanto];

    /// <summary>Finds the profile and the sheet for a texture file by its name.</summary>
    public static (ShipProfile Ship, SheetProfile Sheet)? ForTexture(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string stem = Path.GetFileNameWithoutExtension(SkinFiles.Normalize(Path.GetFileName(path)));
        foreach (var ship in All)
        {
            foreach (var sheet in ship.Sheets)
            {
                if (sheet.Stem.Equals(stem, StringComparison.OrdinalIgnoreCase)) return (ship, sheet);
            }
        }
        return null;
    }
}
