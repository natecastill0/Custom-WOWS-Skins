using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public sealed class ModelTextureTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "wos-textures-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private static MeshPart Part(string image, int triangles, bool blend = false)
    {
        var part = new MeshPart(SurfaceKind.Textured) { Name = image, Material = new PartMaterial { Name = image, BaseColorImage = image, Blend = blend } };
        for (int i = 0; i < triangles; i++)
        {
            int a = part.AddVertex(i, 0, 0, 0, 0), b = part.AddVertex(i, 1, 0, 0, 1), c = part.AddVertex(i, 0, 1, 1, 0);
            part.Indices.AddRange([a, b, c]);
        }
        return part;
    }

    private void Touch(string relative, int bytes = 16)
    {
        string path = Path.Combine(_temp, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    [Fact]
    public void List_GivesEachTextureItsMeshes_TheShipFirst()
    {
        var model = new ShipModel { HasAuthoredUvs = true };
        model.Parts.Add(Part("BGM037_6in45_MK_XII_skinned", 30));
        model.Parts.Add(Part("BSC010_Emerald_1943", 10));
        model.Parts.Add(Part("BGM037_6in45_MK_XII_skinned", 5));
        model.Parts.Add(Part("Glass", 50, blend: true));
        // The armour model of an export has no image.
        model.Parts.Add(new MeshPart(SurfaceKind.Textured) { Material = new PartMaterial { Name = "armor_Bow" } });

        var list = ModelTextures.List(model);

        Assert.Equal(["BSC010_Emerald_1943", "BGM037_6in45_MK_XII_skinned"], list.Select(t => t.Key));
        Assert.Equal([1], list[0].Parts);
        Assert.Equal([0, 2], list[1].Parts);
        Assert.Equal(35, list[1].Triangles);
        Assert.False(list[0].Shared);
        Assert.True(list[1].Shared);
    }

    [Theory]
    [InlineData("BSC010_Emerald_1943", false)]
    [InlineData("ISB007_Lepanto_1945_a", false)]
    [InlineData("ASB017_Montana", false)]
    [InlineData("BGM037_6in45_MK_XII_skinned", true)]
    [InlineData("BGA044_40mm_Vickers", true)]
    [InlineData("BRS038_Radar_Type_79_skinned", true)]
    [InlineData("BM704_Locker", true)]
    [InlineData("hull_texture", false)]
    [InlineData("Material.001", false)]
    public void IsShared_TellsEquipmentFromShips(string key, bool shared) => Assert.Equal(shared, ModelTextures.IsShared(key));

    [Theory]
    [InlineData("BGM037_6in45_MK_XII_skinned_a.dd0", "BGM037_6in45_MK_XII")]
    [InlineData("BGM037_6in45_MK_XII_a.dds", "BGM037_6in45_MK_XII")]
    [InlineData("BSC010_Emerald_1943_a (1).dd1", "BSC010_Emerald_1943")]
    [InlineData("BSC010_Emerald_1943", "BSC010_Emerald_1943")]
    public void Bare_DropsSuffixesAndExtension(string name, string bare) => Assert.Equal(bare, ModelTextures.Bare(name));

    [Fact]
    public void FindInFolder_FindsTheColorTextureOfEachKey()
    {
        Touch("content/gameplay/uk/ship/cruiser/BSC010_Emerald_1943/textures/BSC010_Emerald_1943_a.dd0", 64);
        Touch("content/gameplay/uk/ship/cruiser/BSC010_Emerald_1943/textures/BSC010_Emerald_1943_a.dds");
        Touch("content/gameplay/uk/ship/cruiser/BSC010_Emerald_1943/textures/BSC010_Emerald_1943_mg.dd0");
        Touch("content/gameplay/uk/gun/main/textures/BGM037_6in45_MK_XII_skinned_a.dds");
        Touch("content/gameplay/uk/gun/aa/textures/BGA044_40mm_Vickers_a.dd0");
        // Not a game texture, and a camouflage mask of the ship.
        Touch("content/gameplay/uk/gun/aa/textures/BGA044_40mm_Vickers_a.png");
        Touch("content/gameplay/common/camouflage/textures/BSC010_Emerald_1943_camo_01.dds");

        var found = ModelTextures.FindInFolder(_temp, ["BSC010_Emerald_1943", "BGM037_6in45_MK_XII_skinned", "BGA044_40mm_Vickers", "BRS038_Radar"]);

        Assert.Equal(3, found.Count);
        Assert.Contains(found["BSC010_Emerald_1943"], new[] { "dd0", "dds" }.Select(e => Path.Combine(_temp, "content", "gameplay", "uk", "ship", "cruiser",
            "BSC010_Emerald_1943", "textures", "BSC010_Emerald_1943_a." + e)));
        Assert.EndsWith("BGM037_6in45_MK_XII_skinned_a.dds", found["BGM037_6in45_MK_XII_skinned"], StringComparison.Ordinal);
        Assert.EndsWith("BGA044_40mm_Vickers_a.dd0", found["BGA044_40mm_Vickers"], StringComparison.Ordinal);
        Assert.False(found.ContainsKey("BRS038_Radar"));
    }

    [Fact]
    public void FindInFolder_TakesACopyInResModsOnlyWithoutAnother()
    {
        Touch("bin/123/res_mods/content/gameplay/uk/gun/main/textures/BGM037_6in45_MK_XII_a.dds");
        Touch("unpacked/content/gameplay/uk/gun/main/textures/BGM037_6in45_MK_XII_a.dds");
        Touch("bin/123/res_mods/content/gameplay/uk/gun/aa/textures/BGA044_40mm_Vickers_a.dds");

        var found = ModelTextures.FindInFolder(_temp, ["BGM037_6in45_MK_XII", "BGA044_40mm_Vickers"]);

        Assert.DoesNotContain("res_mods", found["BGM037_6in45_MK_XII"], StringComparison.Ordinal);
        Assert.Contains("res_mods", found["BGA044_40mm_Vickers"], StringComparison.Ordinal);
    }

    [Fact]
    public void FindInFolder_StopsAfterTheLimitOfFiles()
    {
        Touch("z/BGM037_6in45_MK_XII_a.dds");

        Assert.Empty(ModelTextures.FindInFolder(_temp, ["BGM037_6in45_MK_XII"], maxFiles: 0));
        Assert.Single(ModelTextures.FindInFolder(_temp, ["BGM037_6in45_MK_XII"]));
    }

    [Fact]
    public void FindInFolder_WithoutTheFolder_FindsNothing() =>
        Assert.Empty(ModelTextures.FindInFolder(Path.Combine(_temp, "missing"), ["BGM037_6in45_MK_XII"]));

    [Fact]
    public void GuessedPathOfEquipment_IsNeverReadFromTheFolder()
    {
        // A gun texture is guessed into the gun folder of its nation, and a guess is not a path read from the game.
        Assert.Equal("content/gameplay/uk/gun/main/textures/BGM037_6in45_MK_XII_a.dds", ModInstaller.GuessRelativePath("BGM037_6in45_MK_XII_a.dd0"));
        Assert.Null(ModInstaller.DeriveRelativePath("C:/Downloads/BGM037_6in45_MK_XII_a.dd0"));
        // Kinds of equipment without a known folder have no guess at all.
        Assert.Null(ModInstaller.GuessRelativePath("BGA044_40mm_Vickers_a.dd0"));
        Assert.Null(ModInstaller.GuessRelativePath("BM704_Locker_a.dd0"));
    }

    [Fact]
    public void FillPaint_ChangesThePaintAndLeavesTheOtherAreas()
    {
        PaintRegion[] regions =
        [
            new(new Rgb(110, 120, 115), true, 0.5, FillKind.Pattern, Label: "Hull sides", Surface: ShipSurface.HullSides),
            new(new Rgb(100, 80, 60), false, 0.3, Label: "Decks", Surface: ShipSurface.Decks),
            new(new Rgb(20, 20, 20), false, 0.1, Label: "Hull sides: black", Surface: ShipSurface.HullSides),
        ];

        var image = PaintRegions.FillPaint(regions, true, FillKind.Image, 2, default);
        Assert.Equal((true, FillKind.Image, 2), (image[0].Paint, image[0].Fill, image[0].Image));
        Assert.Equal(regions[1..], image[1..]);

        var kept = PaintRegions.FillPaint(image, false, FillKind.Pattern, 0, default);
        Assert.All(kept, r => Assert.False(r.Paint));

        // With nothing painted, the paint is the main area of each painted part, as the app found it.
        var color = PaintRegions.FillPaint(kept, true, FillKind.Color, 0, new Rgb(1, 2, 3));
        Assert.Equal((true, FillKind.Color, new Rgb(1, 2, 3)), (color[0].Paint, color[0].Fill, color[0].Tint));
        Assert.False(color[1].Paint);
        Assert.False(color[2].Paint);
    }

    [Fact]
    public void PaintOf_AreasFoundByColor_PicksTheLikelyHullPaint()
    {
        PaintRegion[] regions =
        [
            new(new Rgb(30, 30, 30), false, 0.4),
            new(new Rgb(120, 125, 128), false, 0.35),
            new(new Rgb(140, 40, 30), false, 0.25),
        ];

        Assert.Equal([false, true, false], PaintRegions.PaintOf(regions));
    }
}
