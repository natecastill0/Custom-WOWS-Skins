using System.IO.Compression;
using System.Numerics;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public class ModelPickerTests
{
    // A square in the plane z = 0 from (0,0) to (2,2), with the texture running left to right and top to bottom.
    private static MeshPart Square(float z, PartMaterial? material = null)
    {
        var part = new MeshPart(SurfaceKind.Textured) { Material = material };
        part.AddVertex(0, 0, z, 0, 1);
        part.AddVertex(2, 0, z, 1, 1);
        part.AddVertex(2, 2, z, 1, 0);
        part.AddVertex(0, 2, z, 0, 0);
        part.Indices.AddRange([0, 1, 2, 0, 2, 3]);
        return part;
    }

    [Fact]
    public void A_ray_gives_the_texture_point_it_meets()
    {
        var model = new ShipModel { HasAuthoredUvs = true };
        model.Parts.Add(Square(0));
        var hit = ModelPicker.Pick(model, _ => true, _ => true, new Vector3(0.5f, 1.5f, 5), new Vector3(0, 0, -1));
        Assert.NotNull(hit);
        Assert.Equal(0.25, hit.Value.U, 4);
        Assert.Equal(0.25, hit.Value.V, 4);

        // From behind as well: the faces of a ship are seen from both sides at the bow.
        Assert.NotNull(ModelPicker.Pick(model, _ => true, _ => true, new Vector3(1, 1, -5), new Vector3(0, 0, 3)));
        Assert.Null(ModelPicker.Pick(model, _ => true, _ => true, new Vector3(3, 1, 5), new Vector3(0, 0, -1)));
        Assert.Null(ModelPicker.Pick(model, _ => true, _ => true, new Vector3(1, 1, 5), new Vector3(0, 0, 1)));
        Assert.Null(ModelPicker.Pick(model, _ => true, _ => true, new Vector3(1, 1, 5), Vector3.Zero));
    }

    [Fact]
    public void A_part_in_front_hides_the_texture_behind_it()
    {
        var hull = new PartMaterial { Name = "hull" };
        var gun = new PartMaterial { Name = "gun" };
        var glass = new PartMaterial { Name = "glass", Blend = true };
        var model = new ShipModel { HasAuthoredUvs = true };
        model.Parts.Add(Square(0, hull));
        model.Parts.Add(Square(2, glass));
        bool Shows(MeshPart part) => part.Material == hull;
        static bool Hides(MeshPart part) => part.Material is not { Blend: true };

        // Glass in front does not hide the hull.
        Assert.NotNull(ModelPicker.Pick(model, Shows, Hides, new Vector3(1, 1, 5), new Vector3(0, 0, -1)));

        model.Parts.Add(Square(1, gun));
        Assert.Null(ModelPicker.Pick(model, Shows, Hides, new Vector3(1, 1, 5), new Vector3(0, 0, -1)));
        // Seen from the other side the hull is in front.
        Assert.NotNull(ModelPicker.Pick(model, Shows, Hides, new Vector3(1, 1, -5), new Vector3(0, 0, 1)));
    }

    [Fact]
    public void A_hidden_part_is_passed_over()
    {
        var hull = new PartMaterial { Name = "hull" };
        var model = new ShipModel { HasAuthoredUvs = true };
        model.Parts.Add(Square(0, hull));
        model.Parts.Add(Square(1, new PartMaterial { Name = "shell" }));
        bool Shows(MeshPart part) => part.Material == hull;
        var origin = new Vector3(1, 1, 5);
        var toward = new Vector3(0, 0, -1);

        Assert.Null(ModelPicker.Pick(model, Shows, _ => true, origin, toward));
        Assert.Equal(1, ModelPicker.PickPart(model, origin, toward));

        model.Parts[1].Hidden = true;
        Assert.NotNull(ModelPicker.Pick(model, Shows, _ => true, origin, toward));
        Assert.Equal(0, ModelPicker.PickPart(model, origin, toward));

        Assert.Equal(-1, ModelPicker.PickPart(model, new Vector3(5, 5, 5), toward));
        Assert.Equal(-1, ModelPicker.PickPart(model, origin, Vector3.Zero));
    }

    [Fact]
    public void Repeating_coordinates_land_in_the_first_tile()
    {
        var part = new MeshPart(SurfaceKind.Textured);
        part.AddVertex(0, 0, 0, 2.0, 3.0);
        part.AddVertex(2, 0, 0, 3.0, 3.0);
        part.AddVertex(0, 2, 0, 2.0, 2.0);
        part.Indices.AddRange([0, 1, 2]);
        var model = new ShipModel { HasAuthoredUvs = true };
        model.Parts.Add(part);
        var hit = ModelPicker.Pick(model, _ => true, _ => true, new Vector3(0.5f, 0.5f, 1), new Vector3(0, 0, -1));
        Assert.NotNull(hit);
        Assert.Equal(0.25, hit.Value.U, 4);
        Assert.Equal(0.75, hit.Value.V, 4);
    }
}

public class SkinPackageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-package-" + Guid.NewGuid().ToString("N"));

    public SkinPackageTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static Dictionary<string, byte[]> Group() => new()
    {
        [".dds"] = [4], [".dd1"] = [2, 2], [".dd0"] = [1, 1, 1], [".dd2"] = [3],
    };

    [Fact]
    public void Files_of_a_texture_sit_next_to_each_other_largest_first()
    {
        var files = SkinPackage.Files("res_mods\\content\\gameplay\\italy\\ship\\battleship\\textures\\ISB007_Lepanto_1945_a.dds", Group());
        Assert.Equal(
            [
                "content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_a.dd0",
                "content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_a.dd1",
                "content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_a.dd2",
                "content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_a.dds",
            ], files.Select(f => f.RelativePath));
        Assert.Equal(3, files[0].Data.Length);
        Assert.Throws<ArgumentException>(() => SkinPackage.Files("../outside/a.dds", Group()));
        Assert.Throws<ArgumentException>(() => SkinPackage.Files("content/a.dds", new Dictionary<string, byte[]> { ["/../x"] = [1] }));
    }

    [Fact]
    public void A_zip_holds_the_res_mods_folder()
    {
        string zipPath = Path.Combine(_root, "skin.zip");
        var files = SkinPackage.Files("content/gameplay/italy/gun/main/textures/IGM068_381mm_50_quad_OTTO_a.dds", Group());
        SkinPackage.WriteZip(zipPath, files);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal(4, zip.Entries.Count);
        Assert.All(zip.Entries, entry => Assert.StartsWith("res_mods/content/gameplay/italy/gun/main/textures/IGM068_381mm_50_quad_OTTO_a.d", entry.FullName));
        using var first = zip.GetEntry("res_mods/content/gameplay/italy/gun/main/textures/IGM068_381mm_50_quad_OTTO_a.dd0")!.Open();
        var data = new byte[8];
        Assert.Equal(3, first.ReadAtLeast(data, 8, throwOnEndOfStream: false));
    }

    [Fact]
    public void A_zip_refuses_two_textures_at_one_path()
    {
        var files = SkinPackage.Files("content/a.dds", Group()).Concat(SkinPackage.Files("content/A.dds", Group())).ToList();
        Assert.Throws<ArgumentException>(() => SkinPackage.WriteZip(Path.Combine(_root, "twice.zip"), files));
    }

    [Fact]
    public void A_folder_export_stays_below_res_mods()
    {
        var written = SkinPackage.WriteFolder(_root, SkinPackage.Files("content/gameplay/a.dds", Group()));
        Assert.Equal(4, written.Count);
        Assert.True(File.Exists(Path.Combine(_root, "res_mods", "content", "gameplay", "a.dd0")));
        Assert.Throws<ArgumentException>(() => SkinPackage.WriteFolder(_root, [new PackageFile("../../escape.dds", [1])]));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "escape.dds")));
    }

    [Fact]
    public void A_model_texture_name_with_an_extension_is_found()
    {
        string[] keys = ["SMK001_SmokeShip_1945.png", "SMK001_SmokeShip_1945_DeckHouse.png"];
        Assert.Equal("SMK001_SmokeShip_1945.png", ModelCatalog.TextureKey(keys, "SMK001_SmokeShip_1945_a.png"));
        Assert.Equal("SMK001_SmokeShip_1945_DeckHouse.png", ModelCatalog.TextureKey(keys, "SMK001_SmokeShip_1945_DeckHouse_a.dds"));
    }
}
