using System.Numerics;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

/// <summary>
/// A ship of boxes for the surface tests: a hull that crosses the waterline, a deckhouse on its deck, a bulwark
/// that rises from the starboard side, and a gun. The hull, the deckhouse, and the bulwark share one texture.
/// The bow points to -Z and Y is up, as in a ship export.
/// </summary>
internal static class BoxShip
{
    public const string HullTexture = "Test_Hull", GunTexture = "Test_Gun";

    // Rectangles of the hull texture: left, top, right, bottom. The top of a side is the deck edge.
    public static readonly (float U0, float V0, float U1, float V1) Starboard = (0f, 0f, 0.5f, 0.2f), Port = (0.5f, 0f, 1f, 0.2f),
        Deck = (0f, 0.3f, 0.5f, 0.5f), Bottom = (0.5f, 0.3f, 1f, 0.5f), Bow = (0f, 0.6f, 0.1f, 0.8f), Stern = (0.2f, 0.6f, 0.3f, 0.8f),
        Walls = (0.4f, 0.6f, 0.8f, 0.8f), Roof = (0.85f, 0.6f, 0.95f, 0.8f), Bulwark = (0f, 0.85f, 0.5f, 0.9f);

    /// <param name="groups">True to sort the parts into the groups of a ship export.</param>
    /// <param name="normals">True to store normals and turn the corners of every triangle the wrong way round.</param>
    public static ShipModel Build(bool groups = true, bool normals = false)
    {
        var model = new ShipModel { HasAuthoredUvs = true };
        var hull = new MeshPart(SurfaceKind.Textured)
        {
            Name = "Test_Mid", NodePath = groups ? "Hull/Test_Mid" : "Test_Mid",
            Material = new PartMaterial { Name = "hull", BaseColorImage = HullTexture },
        };
        var gun = new MeshPart(SurfaceKind.Textured)
        {
            Name = "Gun", NodePath = groups ? "Main Battery/Gun" : "Gun",
            Material = new PartMaterial { Name = "gun", BaseColorImage = GunTexture },
        };

        const float half = 1, keel = -0.5f, deck = 1, bow = -8, stern = 8;
        Side(hull, new(half, deck, bow), new(half, deck, stern), keel, Starboard, Vector3.UnitX, normals);
        Side(hull, new(-half, deck, stern), new(-half, deck, bow), keel, Port, -Vector3.UnitX, normals);
        Side(hull, new(-half, deck, bow), new(half, deck, bow), keel, Bow, -Vector3.UnitZ, normals);
        Side(hull, new(half, deck, stern), new(-half, deck, stern), keel, Stern, Vector3.UnitZ, normals);
        Quad(hull, new(-half, deck, bow), new(half, deck, bow), new(half, deck, stern), new(-half, deck, stern), Deck, Vector3.UnitY, normals);
        Quad(hull, new(-half, keel, bow), new(half, keel, bow), new(half, keel, stern), new(-half, keel, stern), Bottom, -Vector3.UnitY, normals);

        // The deckhouse stands inside the deck edge: its walls share no edge with the hull plating.
        Box(hull, new(-0.5f, deck, -2), new(0.5f, 2, 2), Walls, Roof, normals);
        // The bulwark continues the starboard side upward from its top edge.
        Side(hull, new(half, 1.3f, bow), new(half, 1.3f, stern), deck, Bulwark, Vector3.UnitX, normals);

        Box(gun, new(-0.3f, deck, -6), new(0.3f, 1.4f, -5), (0f, 0f, 0.8f, 1f), (0.8f, 0f, 1f, 1f), normals);

        model.Parts.Add(hull);
        model.Parts.Add(gun);
        model.ComputeBounds();
        return model;
    }

    /// <summary>A vertical face from a top edge down to a height.</summary>
    private static void Side(MeshPart part, Vector3 topLeft, Vector3 topRight, float bottom, (float U0, float V0, float U1, float V1) uv,
        Vector3 outward, bool normals) =>
        Quad(part, topLeft, topRight, topRight with { Y = bottom }, topLeft with { Y = bottom }, uv, outward, normals);

    private static void Box(MeshPart part, Vector3 min, Vector3 max, (float U0, float V0, float U1, float V1) walls,
        (float U0, float V0, float U1, float V1) roof, bool normals)
    {
        float quarter = (walls.U1 - walls.U0) / 4;
        (float, float, float, float) Strip(int i) => (walls.U0 + quarter * i, walls.V0, walls.U0 + quarter * (i + 1), walls.V1);
        Side(part, new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), min.Y, Strip(0), Vector3.UnitX, normals);
        Side(part, new(min.X, max.Y, max.Z), new(min.X, max.Y, min.Z), min.Y, Strip(1), -Vector3.UnitX, normals);
        Side(part, new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), min.Y, Strip(2), -Vector3.UnitZ, normals);
        Side(part, new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z), min.Y, Strip(3), Vector3.UnitZ, normals);
        Quad(part, new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z), roof, Vector3.UnitY, normals);
    }

    private static void Quad(MeshPart part, Vector3 a, Vector3 b, Vector3 c, Vector3 d, (float U0, float V0, float U1, float V1) uv,
        Vector3 outward, bool normals)
    {
        int first = part.VertexCount;
        part.AddVertex(a.X, a.Y, a.Z, uv.U0, uv.V0);
        part.AddVertex(b.X, b.Y, b.Z, uv.U1, uv.V0);
        part.AddVertex(c.X, c.Y, c.Z, uv.U1, uv.V1);
        part.AddVertex(d.X, d.Y, d.Z, uv.U0, uv.V1);
        bool faces = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) > 0;
        // With normals stored, the corners run the wrong way round: the normals alone say where the outside is.
        if (normals) faces = !faces;
        int[] order = faces ? [0, 1, 2, 0, 2, 3] : [0, 2, 1, 0, 3, 2];
        foreach (int corner in order) part.Indices.Add(first + corner);
        if (!normals) return;
        for (int i = 0; i < 4; i++)
        {
            part.Normals.Add(outward.X); part.Normals.Add(outward.Y); part.Normals.Add(outward.Z);
        }
    }

    public static Func<MeshPart, bool> Shows(string texture) => part => part.Material?.TextureKey == texture;

    /// <summary>The middle of a rectangle of the texture, moved by fractions of its size.</summary>
    public static (double U, double V) In((float U0, float V0, float U1, float V1) r, double x = 0.5, double y = 0.5) =>
        (r.U0 + (r.U1 - r.U0) * x, r.V0 + (r.V1 - r.V0) * y);

    /// <summary>A texture for the hull: every rectangle in one colour.</summary>
    public static PixelBuffer Texture(int size, Rgb background, params ((float U0, float V0, float U1, float V1) Area, Rgb Color)[] fills)
    {
        var image = new PixelBuffer(size, size);
        void Fill((float U0, float V0, float U1, float V1) r, Rgb color)
        {
            // The pixels whose middle lies in the rectangle, as the map takes its cells.
            for (int y = (int)MathF.Ceiling(r.V0 * size - 0.5f); y + 0.5f < r.V1 * size; y++)
            {
                for (int x = (int)MathF.Ceiling(r.U0 * size - 0.5f); x + 0.5f < r.U1 * size; x++)
                {
                    int o = (y * size + x) * 4;
                    image.Data[o] = color.B; image.Data[o + 1] = color.G; image.Data[o + 2] = color.R; image.Data[o + 3] = 255;
                }
            }
        }
        Fill((0, 0, 1, 1), background);
        foreach (var (area, color) in fills) Fill(area, color);
        return image;
    }
}

public class ShipSurfaceTests
{
    private static readonly Rgb Grey = Rgb.FromHex("#70889A"), Red = Rgb.FromHex("#7C2B27"), White = Rgb.FromHex("#E8E8E4"),
        Wood = Rgb.FromHex("#6B4423"), Black = Rgb.FromHex("#101010");

    private static ShipSurface At(SurfaceMap map, (double U, double V) at) => map.AtUv(at.U, at.V);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_TellsThePartsOfTheShipApart(bool normals)
    {
        var map = SurfaceMap.Build(BoxShip.Build(normals: normals), BoxShip.Shows(BoxShip.HullTexture), 512);
        Assert.NotNull(map);

        // The sides run from the deck edge at the top of their rectangle to the keel: the waterline is two thirds down.
        foreach (var side in new[] { BoxShip.Starboard, BoxShip.Port, BoxShip.Bow, BoxShip.Stern })
        {
            Assert.Equal(ShipSurface.HullSides, At(map, BoxShip.In(side, y: 0.3)));
            Assert.Equal(ShipSurface.HullSides, At(map, BoxShip.In(side, 0.1, 0.6)));
            Assert.Equal(ShipSurface.Underwater, At(map, BoxShip.In(side, 0.9, 0.72)));
            Assert.Equal(ShipSurface.Underwater, At(map, BoxShip.In(side, y: 0.9)));
        }
        Assert.Equal(ShipSurface.Underwater, At(map, BoxShip.In(BoxShip.Bottom)));
        Assert.Equal(ShipSurface.Decks, At(map, BoxShip.In(BoxShip.Deck)));
        Assert.Equal(ShipSurface.Decks, At(map, BoxShip.In(BoxShip.Roof)));
        for (int wall = 0; wall < 4; wall++)
            Assert.Equal(ShipSurface.Structures, At(map, BoxShip.In(BoxShip.Walls, (wall + 0.5) / 4)));
        // A wall that rises from the edge of the hull plating is part of the hull side.
        Assert.Equal(ShipSurface.HullSides, At(map, BoxShip.In(BoxShip.Bulwark)));

        Assert.Equal([ShipSurface.HullSides, ShipSurface.Structures, ShipSurface.Decks, ShipSurface.Underwater], map.Surfaces);
        Assert.Equal(1, SurfaceMap.Order.Sum(map.Share), 6);
        Assert.True(map.Share(ShipSurface.HullSides) > map.Share(ShipSurface.Structures));
    }

    [Fact]
    public void Map_ReachesAFewCellsPastEachPieceOfTheTexture()
    {
        var map = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var inside = BoxShip.In(BoxShip.Deck);
        Assert.True(map.Used((int)(inside.U * map.Size), (int)(inside.V * map.Size)));
        // Just below the deck rectangle no triangle uses the texture: the cells take the surface beside them.
        var (u, v) = BoxShip.In(BoxShip.Deck, y: 1.02);
        int x = (int)(u * map.Size), y = (int)(v * map.Size);
        Assert.False(map.Used(x, y));
        Assert.Equal(ShipSurface.Decks, map.At(x, y));
        // Far from every piece the texture has no surface.
        Assert.Equal(ShipSurface.None, map.AtUv(0.95, 0.97));
        Assert.False(map.Used((int)(0.95 * map.Size), (int)(0.97 * map.Size)));
    }

    [Fact]
    public void Map_TakesGroupedPartsOutsideTheHullAsEquipment()
    {
        var grouped = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.GunTexture), 256)!;
        Assert.Equal([ShipSurface.Equipment], grouped.Surfaces);

        // Without the groups of a ship export the gun is a part of the ship like any other.
        var plain = SurfaceMap.Build(BoxShip.Build(groups: false), BoxShip.Shows(BoxShip.GunTexture), 256)!;
        Assert.Equal([ShipSurface.Structures, ShipSurface.Decks], plain.Surfaces);
        Assert.Equal(ShipSurface.Structures, plain.AtUv(0.4, 0.5));
        Assert.Equal(ShipSurface.Decks, plain.AtUv(0.9, 0.5));
    }

    [Fact]
    public void Map_IsNullWithoutTrianglesInTheTexture()
    {
        var ship = BoxShip.Build();
        Assert.Null(SurfaceMap.Build(ship, _ => false));
        Assert.Null(SurfaceMap.Build(ship, BoxShip.Shows("Another texture")));
        Assert.Null(SurfaceMap.Build(new ShipModel(), _ => true));
    }

    [Fact]
    public void Map_LeavesOutSeeThroughParts()
    {
        var ship = BoxShip.Build();
        // An armour shell around the hull, as in a ship export.
        var armour = new MeshPart(SurfaceKind.Textured)
        {
            Name = "CM_PA_united", NodePath = "Armor/CM_PA_united", Hidden = true,
            Material = new PartMaterial { Name = "armor_CM_PA_united", Blend = true },
        };
        armour.AddVertex(-30, -30, -30, 0, 0); armour.AddVertex(30, -30, 30, 1, 0); armour.AddVertex(0, 30, 0, 1, 1);
        armour.Indices.AddRange([0, 1, 2]);
        ship.Parts.Add(armour);
        ship.ComputeBounds();
        var map = SurfaceMap.Build(ship, BoxShip.Shows(BoxShip.HullTexture), 256)!;
        // The waterline stays where the hull has it.
        Assert.Equal(ShipSurface.HullSides, At(map, BoxShip.In(BoxShip.Starboard, y: 0.3)));
        Assert.Equal(ShipSurface.Underwater, At(map, BoxShip.In(BoxShip.Starboard, y: 0.9)));
    }

    [Fact]
    public void Waterline_IsZeroForAShipThatCrossesIt()
    {
        Assert.Equal(0, SurfaceMap.Waterline(-0.5f, 2));
        Assert.Equal(2, SurfaceMap.Waterline(0, 10), 5);
    }

    private static PixelBuffer HullTexture(int size = 512) => BoxShip.Texture(size, Black,
        (BoxShip.Starboard, Grey), (BoxShip.Port, Grey), (BoxShip.Bow, Grey), (BoxShip.Stern, Grey), (BoxShip.Bulwark, Grey),
        // The hull below the waterline is red: the lower third of each side.
        ((BoxShip.Starboard.U0, 0.1334f, BoxShip.Starboard.U1, BoxShip.Starboard.V1), Red),
        ((BoxShip.Port.U0, 0.1334f, BoxShip.Port.U1, BoxShip.Port.V1), Red),
        ((BoxShip.Bow.U0, 0.7334f, BoxShip.Bow.U1, BoxShip.Bow.V1), Red), ((BoxShip.Stern.U0, 0.7334f, BoxShip.Stern.U1, BoxShip.Stern.V1), Red),
        (BoxShip.Bottom, Red),
        // The deck has the grey of the hull sides, with a wooden part.
        (BoxShip.Deck, Grey), ((0.3f, 0.3f, 0.5f, 0.5f), Wood),
        (BoxShip.Walls, Grey), (BoxShip.Roof, Grey),
        // A white marking on the starboard side.
        ((0.2f, 0.02f, 0.3f, 0.1f), White));

    [Fact]
    public void Detect_NamesTheAreasAfterThePartsOfTheShip()
    {
        var texture = HullTexture();
        var map = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var regions = PaintRegions.Detect(texture, map);

        PaintRegion One(string label) => Assert.Single(regions, r => r.Label == label);
        var sides = One("Hull sides");
        Assert.True(sides is { Paint: true, Surface: ShipSurface.HullSides });
        Assert.Equal("Gray blue", ColorNames.Describe(sides.Color));
        Assert.True(One("Hull sides: white") is { Paint: false, Surface: ShipSurface.HullSides });
        Assert.True(One("Superstructure") is { Paint: true, Surface: ShipSurface.Structures });
        // A deck keeps its texture until a fill is chosen for it, and so does the hull below the waterline.
        Assert.True(One("Decks") is { Paint: false, Surface: ShipSurface.Decks });
        Assert.True(One("Decks: brown") is { Paint: false, Surface: ShipSurface.Decks });
        Assert.True(One("Underwater hull") is { Paint: false, Surface: ShipSurface.Underwater });
        Assert.All(regions, r => Assert.NotEqual(ShipSurface.None, r.Surface));
        // The black of the unused texture space is no area.
        Assert.DoesNotContain(regions, r => ColorNames.Describe(r.Color) == "Black");
        Assert.InRange(regions.Sum(r => r.Share), 0.3, 0.75);
    }

    [Fact]
    public void Mask_PaintsAColourOnOnePartAndKeepsItOnAnother()
    {
        var texture = HullTexture();
        var map = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var regions = PaintRegions.Detect(texture, map);

        float At(float[] mask, (double U, double V) at) => mask[(int)(at.V * texture.Height) * texture.Width + (int)(at.U * texture.Width)];
        var withMap = PaintRegions.Mask(texture, regions, r => r.Paint, default, map);
        Assert.Equal(1, At(withMap, BoxShip.In(BoxShip.Starboard, 0.8, 0.3)));
        Assert.Equal(1, At(withMap, BoxShip.In(BoxShip.Bulwark)));
        Assert.Equal(1, At(withMap, BoxShip.In(BoxShip.Walls)));
        // The same grey on the deck and on the roof of the deckhouse is kept.
        Assert.Equal(0, At(withMap, BoxShip.In(BoxShip.Deck, 0.25)));
        Assert.Equal(0, At(withMap, BoxShip.In(BoxShip.Roof)));
        Assert.Equal(0, At(withMap, BoxShip.In(BoxShip.Starboard, y: 0.85)));
        Assert.Equal(0, At(withMap, (0.25, 0.06)));

        // By colour alone the deck cannot be told from the hull side.
        var byColour = PaintRegions.Mask(texture, PaintRegions.Detect(texture), r => r.Paint);
        Assert.Equal(1, At(byColour, BoxShip.In(BoxShip.Starboard, 0.8, 0.3)));
        Assert.Equal(1, At(byColour, BoxShip.In(BoxShip.Deck, 0.25)));
    }

    [Fact]
    public void Render_FillsThePartsOfTheShipByTheirAreas()
    {
        var texture = HullTexture();
        var map = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var green = Rgb.FromHex("#208040");
        var recipe = new SkinRecipe
        {
            RegionMask = true,
            Regions = PaintRegions.Detect(texture, map).Select(r => r.Paint ? r with { Fill = FillKind.Color, Tint = green } : r).ToArray(),
        };
        var image = SkinRenderer.Render(recipe, texture.Width, texture.Height, texture, 1, surfaces: map);

        Rgb At(PixelBuffer picture, (double U, double V) at)
        {
            int o = ((int)(at.V * picture.Height) * picture.Width + (int)(at.U * picture.Width)) * 4;
            return new Rgb(picture.Data[o + 2], picture.Data[o + 1], picture.Data[o]);
        }
        // A fill keeps the shading of the texture, so the green is compared by its hue.
        static bool Green(Rgb c) => c.G > c.R * 2 && c.G > c.B * 1.5;
        Assert.True(Green(At(image, BoxShip.In(BoxShip.Port, y: 0.3))));
        Assert.True(Green(At(image, BoxShip.In(BoxShip.Walls))));
        Assert.Equal(Grey, At(image, BoxShip.In(BoxShip.Deck, 0.25)));
        Assert.Equal(Wood, At(image, BoxShip.In(BoxShip.Deck, 0.8)));
        Assert.Equal(Red, At(image, BoxShip.In(BoxShip.Bottom)));

        // A fill chosen for the deck reaches the deck and the roof, and nothing else.
        recipe.Regions = recipe.Regions.Select(r => r.Label == "Decks" ? r with { Paint = true, Fill = FillKind.Color, Tint = Wood } : r).ToArray();
        image = SkinRenderer.Render(recipe, texture.Width, texture.Height, texture, 1, surfaces: map);
        static bool Brown(Rgb c) => c.R > c.G * 1.3 && c.G > c.B * 1.3;
        Assert.True(Brown(At(image, BoxShip.In(BoxShip.Deck, 0.25))));
        Assert.True(Brown(At(image, BoxShip.In(BoxShip.Roof))));
        Assert.True(Green(At(image, BoxShip.In(BoxShip.Port, y: 0.3))));
        Assert.Equal(Red, At(image, BoxShip.In(BoxShip.Bottom)));
    }

    [Fact]
    public void Detect_FallsBackToTheColoursForATextureTheMapDoesNotCover()
    {
        // A sample grid finer than the triangles of the map leaves nothing in use.
        var texture = HullTexture(64);
        var ship = new ShipModel { HasAuthoredUvs = true };
        var part = new MeshPart(SurfaceKind.Textured) { Material = new PartMaterial { Name = "m", BaseColorImage = "t" } };
        part.AddVertex(0, 1, 0, 0.999, 0.999); part.AddVertex(1, 1, 0, 1, 0.999); part.AddVertex(0, 1, 1, 0.999, 1);
        part.Indices.AddRange([0, 1, 2]);
        ship.Parts.Add(part);
        ship.ComputeBounds();
        var map = SurfaceMap.Build(ship, _ => true, 4096)!;
        var regions = PaintRegions.Detect(texture, map);
        Assert.NotEmpty(regions);
        Assert.All(regions, r => Assert.Equal(ShipSurface.None, r.Surface));
    }

    [Fact]
    public void Recipe_KeepsTheSurfaceOfAnArea()
    {
        var recipe = new SkinRecipe
        {
            RegionMask = true,
            Regions = [new PaintRegion(Grey, true, 0.2, Label: "Hull sides", Surface: ShipSurface.HullSides), new PaintRegion(Wood, false, 0.1)],
        };
        string json = recipe.ToJson();
        Assert.Contains("\"HullSides\"", json);
        var copy = SkinRecipe.FromJson(json);
        Assert.Equal(recipe.Regions, copy.Regions);

        // A skin saved before areas had a surface.
        var old = SkinRecipe.FromJson(json.Replace("\"Surface\": \"HullSides\"", "\"Surface\": \"None\"").Replace(",\n      \"Surface\": \"None\"", ""));
        Assert.All(old.Regions, r => Assert.Equal(ShipSurface.None, r.Surface));
        Assert.Equal(2, old.Regions.Length);
    }

    [Fact]
    public void Detect_TakesTheShadesOfThePaintOfOnePartAsOneArea()
    {
        var model = BoxShip.Build(groups: true, normals: true);
        var map = SurfaceMap.Build(model, BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var shade = new Rgb((byte)(Grey.R * 0.7), (byte)(Grey.G * 0.7), (byte)(Grey.B * 0.7));
        var black = new Rgb(18, 18, 20);
        var white = new Rgb(236, 236, 232);
        // The starboard side in the paint, the port side in its shade, with a black and a white piece on the bow and stern.
        var texture = BoxShip.Texture(512, new Rgb(0, 0, 0),
            (BoxShip.Starboard, Grey), (BoxShip.Port, shade), (BoxShip.Bow, black), (BoxShip.Stern, white), (BoxShip.Deck, Wood), (BoxShip.Bottom, Wood));

        var regions = PaintRegions.Detect(texture, map);
        var sides = regions.Where(r => r.Surface == ShipSurface.HullSides).ToList();
        Assert.Equal(2, sides.Count(r => r.Paint && r.Label == "Hull sides"));
        Assert.Contains(sides, r => !r.Paint && r.Label == "Hull sides: black");
        Assert.Contains(sides, r => !r.Paint && r.Label == "Hull sides: white");
    }

    [Fact]
    public void Mask_GivesASmallPieceOfTheSidesTheAreasOfTheOtherSides()
    {
        var map = SurfaceMap.Build(BoxShip.Build(), BoxShip.Shows(BoxShip.HullTexture), 512)!;
        var texture = BoxShip.Texture(512, new Rgb(0, 0, 0), (BoxShip.Starboard, Grey), (BoxShip.Walls, Grey), (BoxShip.Deck, Grey), (BoxShip.Roof, Grey));
        // Areas for the hull sides and the deck only: the walls have none of their own.
        PaintRegion[] regions =
        [
            new(Grey, true, 0.2, Label: "Hull sides", Surface: ShipSurface.HullSides),
            new(Grey, false, 0.2, Label: "Decks", Surface: ShipSurface.Decks),
        ];
        var mask = PaintRegions.Mask(texture, regions, r => r.Paint, surfaces: map);
        float At((float U0, float V0, float U1, float V1) area) =>
            mask[(int)((area.V0 + area.V1) / 2 * 512) * 512 + (int)((area.U0 + area.U1) / 2 * 512)];
        Assert.Equal(1f, At(BoxShip.Walls));
        Assert.Equal(0f, At(BoxShip.Deck));
        Assert.Equal(0f, At(BoxShip.Roof));
    }

    [Fact]
    public void UseImages_GivesEachPartOfTheShipItsPatternImage()
    {
        PaintRegion[] regions =
        [
            new(Grey, true, 0.3, Label: "Hull sides", Surface: ShipSurface.HullSides),
            new(Grey, true, 0.2, Label: "Superstructure", Surface: ShipSurface.Structures),
            new(Wood, false, 0.2, Label: "Decks", Surface: ShipSurface.Decks),
            new(Grey, false, 0.02, Label: "Decks: gray", Surface: ShipSurface.Decks),
            new(Grey, true, 0.1, Label: "Guns and equipment", Surface: ShipSurface.Equipment),
            new(Wood, false, 0.1, Label: "Underwater hull", Surface: ShipSurface.Underwater),
        ];

        Assert.Equal(regions, PaintRegions.UseImages(regions, []));

        // One image without a role goes on everything that is painted. The decks stay.
        var one = PaintRegions.UseImages(regions, [(2, null)]);
        Assert.All(one.Where(r => r.Paint), r => Assert.Equal((FillKind.Image, 2), (r.Fill, r.Image)));
        Assert.Equal(regions.Select(r => r.Paint), one.Select(r => r.Paint));

        var named = PaintRegions.UseImages(regions, [(0, "Deck pattern"), (1, "Hull pattern"), (3, "Gun pattern")]);
        Assert.Equal((true, FillKind.Image, 1), (named[0].Paint, named[0].Fill, named[0].Image));
        // No image of its own: the first one that is not the deck pattern.
        Assert.Equal((true, FillKind.Image, 1), (named[1].Paint, named[1].Fill, named[1].Image));
        Assert.Equal((true, FillKind.Image, 0), (named[2].Paint, named[2].Fill, named[2].Image));
        Assert.False(named[3].Paint);
        Assert.Equal((true, FillKind.Image, 3), (named[4].Paint, named[4].Fill, named[4].Image));
        Assert.False(named[5].Paint);

        // The deck pattern alone stays off the sides.
        var deckOnly = PaintRegions.UseImages(regions, [(0, "Deck pattern")]);
        Assert.Equal(FillKind.Pattern, deckOnly[0].Fill);
        Assert.Equal((true, FillKind.Image, 0), (deckOnly[2].Paint, deckOnly[2].Fill, deckOnly[2].Image));

        // Areas found by colour alone take the first image, as before.
        PaintRegion[] plain = [new(Grey, true, 0.5), new(Wood, false, 0.5)];
        var first = PaintRegions.UseImages(plain, [(0, "Deck pattern")]);
        Assert.Equal((FillKind.Image, 0), (first[0].Fill, first[0].Image));
        Assert.False(first[1].Paint);
    }
}

/// <summary>The curved hulls of the app: plating in strips from keel to deck edge, with houses standing on the deck.</summary>
public class BuiltInHullSurfaceTests
{
    /// <summary>Triangles of the plating above the waterline: two sides, 72 stations, three strips.</summary>
    private const int Plating = 2 * 72 * 3 * 2;

    [Theory]
    [InlineData(HullClass.Destroyer)]
    [InlineData(HullClass.Cruiser)]
    [InlineData(HullClass.Battleship)]
    [InlineData(HullClass.Carrier)]
    public void Classify_FollowsACurvedHullAndStopsAtTheDeck(HullClass hull)
    {
        var model = ShipBuilder.Build(hull);
        var surfaces = SurfaceMap.Classify(model);

        var camo = surfaces[model.Parts.Single(p => p.Kind == SurfaceKind.Camo)];
        Assert.All(camo.Take(Plating), surface => Assert.Equal(ShipSurface.HullSides, surface));
        // The transom follows the plating. Everything after it stands on the deck.
        Assert.DoesNotContain(ShipSurface.HullSides, camo.Skip(Plating + 12));
        Assert.Contains(ShipSurface.Structures, camo.Skip(Plating + 12));
        Assert.DoesNotContain(ShipSurface.HullSides, surfaces[model.Parts.Single(p => p.Kind == SurfaceKind.Dark)]);

        var antifoul = surfaces[model.Parts.Single(p => p.Kind == SurfaceKind.Antifoul)];
        Assert.True(antifoul.Count(s => s == ShipSurface.Underwater) >= antifoul.Length * 0.99);

        // The step of a forecastle is steep: its faces are not a deck.
        var deck = surfaces[model.Parts.Single(p => p.Kind == SurfaceKind.Deck)].Take(144).ToList();
        Assert.True(deck.Count(s => s == ShipSurface.Decks) >= deck.Count * 0.97);
    }
}
