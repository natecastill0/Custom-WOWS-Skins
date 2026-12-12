using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public class RendererTests
{
    [Fact]
    public void Render_IsDeterministic()
    {
        var recipe = new SkinRecipe { Pattern = PatternKind.Dazzle, Seed = 5 };
        var a = SkinRenderer.Render(recipe, 256, 64);
        var b = SkinRenderer.Render(recipe.Clone(), 256, 64);
        Assert.Equal(a.Data, b.Data);
    }

    [Fact]
    public void Render_ChangesWithSeed()
    {
        var a = SkinRenderer.Render(new SkinRecipe { Seed = 1 }, 128, 64);
        var b = SkinRenderer.Render(new SkinRecipe { Seed = 2 }, 128, 64);
        Assert.NotEqual(a.Data, b.Data);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Render_EveryPatternUsesSeveralColors(PatternKind kind)
    {
        var recipe = new SkinRecipe { Pattern = kind, Fade = 0, Rust = 0, Grime = 0, Plating = 0, Distortion = 0 };
        var image = SkinRenderer.Render(recipe, 512, 128, null, 1);
        var distinct = new HashSet<int>();
        for (int i = 0; i < image.Data.Length; i += 4) distinct.Add(image.Data[i + 2] >> 3 << 10 | image.Data[i + 1] >> 3 << 5 | image.Data[i] >> 3);
        if (kind == PatternKind.Solid) Assert.True(distinct.Count <= 3);
        else Assert.True(distinct.Count >= 2, $"{kind} produced {distinct.Count} colors");
        for (int i = 3; i < image.Data.Length; i += 4) Assert.Equal(255, image.Data[i]);
    }

    public static IEnumerable<object[]> Kinds() => Enum.GetValues<PatternKind>().Select(k => new object[] { k });

    [Fact]
    public void Render_KeepsBaseAlphaAndHonorsOpacity()
    {
        var baseTex = new PixelBuffer(64, 64);
        for (int i = 0; i < baseTex.Data.Length; i += 4)
        {
            baseTex.Data[i] = 10; baseTex.Data[i + 1] = 200; baseTex.Data[i + 2] = 30; baseTex.Data[i + 3] = (byte)(i / 4 % 256);
        }
        var recipe = new SkinRecipe { Opacity = 0, Blend = BlendMode.Multiply };
        var image = SkinRenderer.Render(recipe, 64, 64, baseTex);
        Assert.Equal(baseTex.Data, image.Data);
    }

    [Fact]
    public void RenderBare_WithoutSourceIsOpaqueGrey()
    {
        var image = SkinRenderer.RenderBare(16, 8);
        Assert.Equal(16, image.Width);
        Assert.Equal(8, image.Height);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            Assert.Equal(SkinRenderer.BareHull.B, image.Data[i]);
            Assert.Equal(SkinRenderer.BareHull.G, image.Data[i + 1]);
            Assert.Equal(SkinRenderer.BareHull.R, image.Data[i + 2]);
            Assert.Equal(255, image.Data[i + 3]);
        }
    }

    [Fact]
    public void RenderBare_CopiesSourceTexture()
    {
        var baseTex = new PixelBuffer(32, 16);
        for (int i = 0; i < baseTex.Data.Length; i++) baseTex.Data[i] = (byte)(i * 7);
        var same = SkinRenderer.RenderBare(32, 16, baseTex);
        Assert.Equal(baseTex.Data, same.Data);
        Assert.NotSame(baseTex.Data, same.Data);
        var half = SkinRenderer.RenderBare(16, 8, baseTex);
        Assert.Equal(16, half.Width);
        Assert.Equal(8, half.Height);
    }

    [Fact]
    public void Render_HonorsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => SkinRenderer.Render(new SkinRecipe(), 256, 256, null, 2, cts.Token));
    }

    [Fact]
    public void Recipe_RoundTripsThroughJson()
    {
        var recipe = new SkinRecipe { Name = "Test", Pattern = PatternKind.Hex, Color2 = Rgb.FromHex("#123456"), Scale = 2.5, TargetPath = "content/a.dds" };
        var copy = SkinRecipe.FromJson(recipe.ToJson());
        Assert.Equal(recipe.ToJson(), copy.ToJson());
        Assert.Equal(Rgb.FromHex("#123456"), copy.Color2);
        Assert.Contains("\"Hex\"", recipe.ToJson());
    }

    [Theory]
    [InlineData("#738994", "Gray blue")]
    [InlineData("#3D4040", "Dark gray")]
    [InlineData("#7C2B27", "Dark red")]
    [InlineData("#E8E8E4", "White")]
    [InlineData("#000000", "Black")]
    [InlineData("#808080", "Gray")]
    [InlineData("#C8C8C8", "Light gray")]
    [InlineData("#C0392B", "Red")]
    [InlineData("#F0A030", "Orange")]
    [InlineData("#F2D21B", "Yellow")]
    [InlineData("#2E8B57", "Green")]
    [InlineData("#18306E", "Dark blue")]
    [InlineData("#9B59B6", "Purple")]
    [InlineData("#6B4423", "Brown")]
    [InlineData("#4A4A20", "Olive")]
    [InlineData("#A8C8E8", "Light blue")]
    [InlineData("#5E6B4E", "Gray green")]
    public void ColorNames_DescribeInPlainWords(string hex, string expected)
    {
        Assert.Equal(expected, ColorNames.Describe(Rgb.FromHex(hex)));
    }

    [Theory]
    [InlineData("#FFF", 255, 255, 255)]
    [InlineData("1a2B3c", 0x1A, 0x2B, 0x3C)]
    public void Rgb_ParsesHex(string text, byte r, byte g, byte b)
    {
        Assert.True(Rgb.TryParse(text, out var c));
        Assert.Equal(new Rgb(r, g, b), c);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("zzzzzz")]
    public void Rgb_RejectsInvalidHex(string text) => Assert.False(Rgb.TryParse(text, out _));
}

public class DdsTests
{
    private static PixelBuffer Gradient(int w, int h)
    {
        var image = new PixelBuffer(w, h);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                image.Data[i] = (byte)(x * 255 / Math.Max(1, w - 1));
                image.Data[i + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                image.Data[i + 2] = (byte)((x + y) * 127 / Math.Max(1, w + h - 2));
                image.Data[i + 3] = (byte)(255 - x * 200 / Math.Max(1, w - 1));
            }
        }
        return image;
    }

    private static double MeanError(PixelBuffer a, PixelBuffer b, bool alpha)
    {
        double sum = 0; int n = 0;
        for (int i = 0; i < a.Data.Length; i++)
        {
            if (!alpha && i % 4 == 3) continue;
            sum += Math.Abs(a.Data[i] - b.Data[i]); n++;
        }
        return sum / n;
    }

    [Fact]
    public void Bgra8_RoundTripsExactly()
    {
        var image = Gradient(40, 24);
        var decoded = Dds.Decode(Dds.Encode(image, DdsFormat.Bgra8));
        Assert.Equal(image.Data, decoded.Data);
    }

    [Theory]
    [InlineData(DdsFormat.Bc1, false)]
    [InlineData(DdsFormat.Bc3, true)]
    public void BlockFormats_RoundTripWithLowError(DdsFormat format, bool alpha)
    {
        var image = Gradient(64, 64);
        var decoded = Dds.Decode(Dds.Encode(image, format));
        Assert.Equal(64, decoded.Width);
        Assert.True(MeanError(image, decoded, alpha) < 4.0, $"mean error {MeanError(image, decoded, alpha)}");
    }

    [Fact]
    public void Encode_WritesExpectedSizes()
    {
        var image = Gradient(64, 32);
        Assert.Equal(128 + 64 * 32 / 2, Dds.Encode(image, DdsFormat.Bc1, mipmaps: false).Length);
        Assert.Equal(128 + 64 * 32, Dds.Encode(image, DdsFormat.Bc3, mipmaps: false).Length);
        var withMips = Dds.Encode(image, DdsFormat.Bc1);
        Assert.Equal(7, BitConverter.ToInt32(withMips, 28));
    }

    [Fact]
    public void Encode_HandlesNonMultipleOfFour()
    {
        var image = Gradient(30, 18);
        var decoded = Dds.Decode(Dds.Encode(image, DdsFormat.Bc3));
        Assert.Equal((30, 18), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void Decode_RejectsGarbage()
    {
        Assert.Throws<InvalidDataException>(() => Dds.Decode(new byte[200]));
        Assert.Throws<InvalidDataException>(() => Dds.Decode(new byte[10]));
    }

    [Fact]
    public void Png_HasSignatureAndEndChunk()
    {
        var png = Png.Encode(Gradient(8, 8));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        Assert.Equal("IEND", System.Text.Encoding.ASCII.GetString(png, png.Length - 8, 4));
    }
}

public class GameLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-tests-" + Guid.NewGuid().ToString("N"));

    public GameLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ParseLibraryFolders_ReadsCurrentFormat()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0" { "path"   "C:\\Program Files (x86)\\Steam"  "label" "" }
                "1" { "path"   "D:\\SteamLibrary" }
            }
            """;
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], GameLocator.ParseLibraryFolders(vdf));
    }

    [Fact]
    public void ParseLibraryFolders_ReadsLegacyFormat()
    {
        const string vdf = "\"LibraryFolders\"\n{\n \"TimeNextStatsReport\" \"123\"\n \"1\" \"E:\\\\Games\\\\Steam\"\n}";
        Assert.Equal([@"E:\Games\Steam"], GameLocator.ParseLibraryFolders(vdf));
    }

    [Fact]
    public void ParseInstallDir_ReadsManifest() =>
        Assert.Equal("World of Warships", GameLocator.ParseInstallDir("\"AppState\"\n{\n\t\"appid\"\t\"552990\"\n\t\"installdir\"\t\"World of Warships\"\n}"));

    [Fact]
    public void Inspect_PicksNewestBuild()
    {
        string game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(game, "bin", "999999"));
        Directory.CreateDirectory(Path.Combine(game, "bin", "10000001", "res_mods"));
        Directory.CreateDirectory(Path.Combine(game, "bin", "clientrunner"));
        var install = GameLocator.Inspect(game);
        Assert.NotNull(install);
        Assert.Equal("10000001", install.Build);
        Assert.Equal(Path.Combine(Path.GetFullPath(game), "bin", "10000001", "res_mods"), Path.GetFullPath(install.ModsPath));
    }

    [Fact]
    public void Inspect_UsesVersionSubfolderWhenPresent()
    {
        string game = Path.Combine(_root, "old");
        Directory.CreateDirectory(Path.Combine(game, "bin", "42", "res_mods", "0.7.2.0"));
        Directory.CreateDirectory(Path.Combine(game, "bin", "42", "res_mods", "0.7.10.1"));
        Assert.EndsWith("0.7.10.1", GameLocator.Inspect(game)!.ModsPath);
    }

    [Fact]
    public void Inspect_RejectsFoldersWithoutBuilds()
    {
        Assert.Null(GameLocator.Inspect(_root));
        Directory.CreateDirectory(Path.Combine(_root, "bin", "notabuild"));
        Assert.Null(GameLocator.Inspect(_root));
    }

    [Fact]
    public void FindInSteam_FollowsLibraryFoldersAndManifest()
    {
        string steam = Path.Combine(_root, "Steam"), library = Path.Combine(_root, "Lib2");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", "WoWS", "bin", "777"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"1\" {{ \"path\" \"{library.Replace("\\", "\\\\")}\" }} }}");
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_552990.acf"), "\"AppState\" { \"installdir\" \"WoWS\" }");
        var install = GameLocator.FindInSteam(steam);
        Assert.NotNull(install);
        Assert.True(install.IsSteam);
        Assert.Equal("777", install.Build);
    }

    [Fact]
    public void Installer_WritesBacksUpAndRestores()
    {
        string game = Path.Combine(_root, "game2");
        string mods = Path.Combine(game, "bin", "5", "res_mods");
        Directory.CreateDirectory(Path.Combine(mods, "content", "ship"));
        string existing = Path.Combine(mods, "content", "ship", "Hull_a.dds");
        File.WriteAllText(existing, "original");
        var install = GameLocator.Inspect(game)!;
        var installer = new ModInstaller(Path.Combine(_root, "manifest.json"));

        var files = new Dictionary<string, byte[]> { [".dds"] = [1, 2, 3], [".dd0"] = [4, 5] };
        var skin = installer.Install(install, "Test", @"content\ship\Hull_a.dds", files);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(existing));
        Assert.True(File.Exists(Path.ChangeExtension(existing, ".dd0")));
        Assert.Equal("original", File.ReadAllText(existing + ModInstaller.BackupSuffix));
        Assert.Single(installer.Load());

        // Reinstalling replaces the entry and keeps the first backup.
        skin = installer.Install(install, "Test 2", "content/ship/Hull_a.dds", new Dictionary<string, byte[]> { [".dds"] = [9] });
        Assert.Single(installer.Load());
        Assert.False(File.Exists(Path.ChangeExtension(existing, ".dd0")));
        Assert.Equal("original", File.ReadAllText(existing + ModInstaller.BackupSuffix));

        installer.Remove(skin);
        Assert.Equal("original", File.ReadAllText(existing));
        Assert.False(File.Exists(existing + ModInstaller.BackupSuffix));
        Assert.Empty(installer.Load());
    }

    [Fact]
    public void Installer_KeepsCorruptManifestAside()
    {
        string game = Path.Combine(_root, "game4");
        Directory.CreateDirectory(Path.Combine(game, "bin", "5", "res_mods"));
        var install = GameLocator.Inspect(game)!;
        string manifest = Path.Combine(_root, "manifest4.json");
        File.WriteAllText(manifest, "[{ not json");
        var installer = new ModInstaller(manifest);

        Assert.Empty(installer.Load());
        Assert.Equal("[{ not json", File.ReadAllText(manifest + ".bad"));

        installer.Install(install, "T", "content/a.dds", new Dictionary<string, byte[]> { [".dds"] = [1] });
        Assert.Single(installer.Load());
        Assert.Equal("[{ not json", File.ReadAllText(manifest + ".bad"));
    }

    [Fact]
    public void Installer_RemoveLeavesFilesOutsideTheModsFolder()
    {
        string game = Path.Combine(_root, "game5");
        Directory.CreateDirectory(Path.Combine(game, "bin", "5", "res_mods"));
        var install = GameLocator.Inspect(game)!;
        string outside = Path.Combine(_root, "outside.txt");
        File.WriteAllText(outside, "keep");
        var installer = new ModInstaller(Path.Combine(_root, "manifest5.json"));
        var skin = installer.Install(install, "T", "content/b.dds", new Dictionary<string, byte[]> { [".dds"] = [1] });
        string inside = skin.Files[0];
        skin.Files.Add(outside);

        installer.Remove(skin);
        Assert.False(File.Exists(inside));
        Assert.Equal("keep", File.ReadAllText(outside));
    }

    [Fact]
    public void Installer_PrunesFoldersItCreated()
    {
        string game = Path.Combine(_root, "game3");
        Directory.CreateDirectory(Path.Combine(game, "bin", "5", "res_mods"));
        var install = GameLocator.Inspect(game)!;
        var installer = new ModInstaller(Path.Combine(_root, "manifest3.json"));
        var skin = installer.Install(install, "T", "content/a/b/c.dds", new Dictionary<string, byte[]> { [".dds"] = [1] });
        installer.Remove(skin);
        Assert.False(Directory.Exists(Path.Combine(install.ModsPath, "content")));
        Assert.True(Directory.Exists(install.ModsPath));
    }

    [Theory]
    [InlineData("../evil.dds")]
    [InlineData("content/../../evil.dds")]
    [InlineData("C:/Windows/evil.dds")]
    [InlineData("content/texture.png")]
    [InlineData("")]
    public void NormalizeRelative_RejectsUnsafePaths(string path) =>
        Assert.Throws<ArgumentException>(() => ModInstaller.NormalizeRelative(path));

    [Fact]
    public void NormalizeRelative_CleansSeparators() =>
        Assert.Equal("content/gameplay/a.dds", ModInstaller.NormalizeRelative(@"\res_mods\content\gameplay\a.dds"));

    [Fact]
    public void DeriveRelativePath_StartsAtContentFolder()
    {
        Assert.Equal("content/gameplay/japan/ship/x_a.dds",
            ModInstaller.DeriveRelativePath(@"D:\unpacked\content\gameplay\japan\ship\x_a.dd0"));
        Assert.Null(ModInstaller.DeriveRelativePath(@"D:\textures\x_a.dds"));
    }
}

public class ModelTests
{
    [Theory]
    [InlineData(HullClass.Destroyer)]
    [InlineData(HullClass.Cruiser)]
    [InlineData(HullClass.Battleship)]
    [InlineData(HullClass.Carrier)]
    public void Build_ProducesValidMeshes(HullClass hull)
    {
        var model = ShipBuilder.Build(hull);
        Assert.True(model.TriangleCount > 500);
        foreach (var part in model.Parts)
        {
            Assert.Equal(part.Positions.Count / 3, part.Uvs.Count / 2);
            Assert.Equal(0, part.Indices.Count % 3);
            Assert.All(part.Indices, i => Assert.InRange(i, 0, part.VertexCount - 1));
            Assert.All(part.Positions, p => Assert.True(float.IsFinite(p)));
            Assert.All(part.Uvs, p => Assert.True(float.IsFinite(p)));
        }
        Assert.True(model.Max.X - model.Min.X > 100);
        Assert.True(model.Min.Y < 0 && model.Max.Y > 10);
        Assert.InRange(model.Max.Z + model.Min.Z, -2f, 2f);
    }

    [Fact]
    public void Build_KeepsCamoUvsInsideTexture()
    {
        foreach (var hull in Enum.GetValues<HullClass>())
        {
            var camo = ShipBuilder.Build(hull).Part(SurfaceKind.Camo);
            for (int i = 1; i < camo.Uvs.Count; i += 2) Assert.InRange(camo.Uvs[i], 0f, 1f);
        }
    }

    [Fact]
    public void Obj_ParsesQuadsNegativeIndicesAndFlipsV()
    {
        const string obj = "v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nf 1/1 2/2 3/3 4/4\nf -4/-4 -3/-3 -2/-2\n";
        var model = ObjLoader.Parse(new StringReader(obj));
        var part = model.Parts.Single();
        Assert.Equal(3, model.TriangleCount);
        Assert.Equal(4, part.VertexCount);
        Assert.Equal(1f, part.Uvs[1]);
        Assert.True(model.HasAuthoredUvs);
    }

    [Fact]
    public void Obj_RejectsEmptyAndBrokenFiles()
    {
        Assert.Throws<InvalidDataException>(() => ObjLoader.Parse(new StringReader("# nothing\n")));
        Assert.Throws<InvalidDataException>(() => ObjLoader.Parse(new StringReader("v 0 0 0\nf 1 2 3\n")));
    }
}

public class GameTextureSetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-set-" + Guid.NewGuid().ToString("N"));

    public GameTextureSetTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static PixelBuffer Noise(int size)
    {
        var image = new PixelBuffer(size, size);
        new Random(3).NextBytes(image.Data);
        return image;
    }

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Plan_WritesTheWholeGroupFromTheLargestFileAlone()
    {
        // Only the .dd0 file was unpacked. The client still needs all four files replaced.
        var group = GameTextureSet.BuildSynthetic(Noise(2048), DdsFormat.Bc1);
        Assert.Equal([".dd0", ".dd1", ".dds"], group.Keys.Order());
        string dd0 = Write("hull_a.dd0", group[".dd0"]);

        var siblings = GameTextureSet.FindSiblings(dd0);
        Assert.False(GameTextureSet.IsComplete(siblings));
        var plan = GameTextureSet.Plan(2048, 2048, siblings);
        Assert.Equal([".dd0", ".dd1", ".dds"], plan.Select(f => f.Extension));
        Assert.Equal([dd0, null, null], plan.Select(f => f.Original));
        Assert.Equal(DdsFormat.Bc1, GameTextureSet.FormatOf(plan));

        var files = GameTextureSet.Build(Noise(2048), plan, DdsFormat.Bc3);
        Assert.Equal([".dd0", ".dd1", ".dds"], files.Keys.Order());
        foreach (var (extension, bytes) in files)
        {
            // Same size and header as the files of a whole group.
            Assert.Equal(group[extension].Length, bytes.Length);
            Assert.Equal(group[extension][..128], bytes[..128]);
        }
    }

    [Fact]
    public void Plan_FillsAFileMissingInTheMiddle()
    {
        var group = GameTextureSet.BuildSynthetic(Noise(4096), DdsFormat.Bc1);
        string dd0 = Write("deck_a.dd0", group[".dd0"]);
        Write("deck_a.dd1", group[".dd1"]);
        Write("deck_a.dds", group[".dds"]);
        var siblings = GameTextureSet.FindSiblings(dd0);
        Assert.False(GameTextureSet.IsComplete(siblings));
        var plan = GameTextureSet.Plan(4096, 4096, siblings);
        Assert.Equal([".dd0", ".dd1", ".dd2", ".dds"], plan.Select(f => f.Extension));
        Assert.Equal([true, true, false, true], plan.Select(f => f.Original is not null));
        Assert.Equal((1024, 1024, false, 0), (plan[2].Width, plan[2].Height, plan[2].MipChain, plan[2].Parts));
    }

    [Fact]
    public void Plan_DropsCopiesOfTheLargestFileUnderOtherExtensions()
    {
        var group = GameTextureSet.BuildSynthetic(Noise(2048), DdsFormat.Bc1);
        string dd0 = Write("house_a.dd0", group[".dd0"]);
        Write("house_a.dd1", group[".dd0"]);
        Write("house_a.dds", group[".dd0"]);
        var plan = GameTextureSet.Plan(2048, 2048, GameTextureSet.FindSiblings(dd0));
        Assert.Equal([dd0, null, null], plan.Select(f => f.Original));
        Assert.Equal((512, true, 2), (plan[2].Width, plan[2].MipChain, plan[2].Parts));
    }

    [Fact]
    public void Plan_CopiesAWholeGroupAsItIs()
    {
        var group = GameTextureSet.BuildSynthetic(Noise(1024), DdsFormat.Bc1);
        string dd0 = Write("gun_a.dd0", group[".dd0"]);
        string dds = Write("gun_a.dds", group[".dds"]);
        var siblings = GameTextureSet.FindSiblings(dd0);
        Assert.True(GameTextureSet.IsComplete(siblings));
        var plan = GameTextureSet.Plan(1024, 1024, siblings);
        Assert.Equal([dd0, dds], plan.Select(f => f.Original));
        Assert.Equal(1, plan[1].Parts);

        string alone = Write("small_a.dds", GameTextureSet.BuildSynthetic(Noise(512), DdsFormat.Bc1)[".dds"]);
        Assert.True(GameTextureSet.IsComplete(GameTextureSet.FindSiblings(alone)));
    }

    [Fact]
    public void BuildSynthetic_MatchesClientLayoutFor4096()
    {
        var files = GameTextureSet.BuildSynthetic(Noise(4096), DdsFormat.Bc1);
        Assert.Equal([".dd0", ".dd1", ".dd2", ".dds"], files.Keys.Order());
        // Sizes of the client's own 4096 color textures.
        Assert.Equal(8388736, files[".dd0"].Length);
        Assert.Equal(2097280, files[".dd1"].Length);
        Assert.Equal(524416, files[".dd2"].Length);
        Assert.Equal(174904, files[".dds"].Length);

        var dd0 = files[".dd0"];
        Assert.Equal(0x1007u, BitConverter.ToUInt32(dd0, 8));
        Assert.Equal(4096, BitConverter.ToInt32(dd0, 16));
        Assert.Equal(0, BitConverter.ToInt32(dd0, 28));
        Assert.Equal(0x1000u, BitConverter.ToUInt32(dd0, 108));

        var dds = files[".dds"];
        Assert.Equal(0x21007u, BitConverter.ToUInt32(dds, 8));
        Assert.Equal(512, BitConverter.ToInt32(dds, 16));
        Assert.Equal(10, BitConverter.ToInt32(dds, 28));
        Assert.Equal(3, BitConverter.ToInt32(dds, 32));
        Assert.Equal("QHDD", System.Text.Encoding.ASCII.GetString(dds, 36, 4));
        Assert.Equal("DXT1", System.Text.Encoding.ASCII.GetString(dds, 84, 4));
        Assert.Equal(0x401008u, BitConverter.ToUInt32(dds, 108));
    }

    // Headers of a hull color texture group as shipped with the client.
    [Theory]
    [InlineData(".dd0", "444453207c000000071000000010000000100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000040000004458543100000000000000000000000000000000000000000010000000000000000000000000000000000000")]
    [InlineData(".dd1", "444453207c000000071000000008000000080000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000040000004458543100000000000000000000000000000000000000000010000000000000000000000000000000000000")]
    [InlineData(".dd2", "444453207c000000071000000004000000040000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000040000004458543100000000000000000000000000000000000000000010000000000000000000000000000000000000")]
    [InlineData(".dds", "444453207c00000007100200000200000002000000000000000000000a000000030000005148444400000000000000000000000000000000000000000000000000000000000000000000000020000000040000004458543100000000000000000000000000000000000000000810400000000000000000000000000000000000")]
    public void BuildSynthetic_HeadersMatchClientFilesByteForByte(string extension, string clientHeader)
    {
        var files = GameTextureSet.BuildSynthetic(Noise(4096), DdsFormat.Bc1);
        Assert.Equal(clientHeader, Convert.ToHexString(files[extension], 0, 128).ToLowerInvariant());
    }

    [Theory]
    [InlineData(1024, 1)]
    [InlineData(512, 0)]
    [InlineData(256, 0)]
    public void BuildSynthetic_ScalesPartCount(int size, int parts)
    {
        var files = GameTextureSet.BuildSynthetic(Noise(size), DdsFormat.Bc1);
        Assert.Equal(parts + 1, files.Count);
        Assert.Equal(parts, BitConverter.ToInt32(files[".dds"], 32));
        Assert.Equal(Math.Min(size, 512), BitConverter.ToInt32(files[".dds"], 16));
    }

    [Fact]
    public void BuildFromOriginals_KeepsHeadersAndSizes()
    {
        var originals = GameTextureSet.BuildSynthetic(Noise(1024), DdsFormat.Bc1);
        string stem = Path.Combine(_root, "Ship_a");
        foreach (var (ext, bytes) in originals)
        {
            bytes[60] = 0xAB; // Unknown header bytes have to survive.
            File.WriteAllBytes(stem + ext, bytes);
        }

        var siblings = GameTextureSet.FindSiblings(stem + ".dds");
        Assert.Equal(2, siblings.Count);
        Assert.EndsWith(".dd0", GameTextureSet.LargestSibling(stem + ".dds"));

        var rebuilt = GameTextureSet.BuildFromOriginals(Noise(2048), siblings);
        foreach (var (ext, bytes) in originals)
        {
            Assert.Equal(bytes.Length, rebuilt[ext].Length);
            Assert.Equal(bytes[..128], rebuilt[ext][..128]);
        }
        Assert.Equal(1024, Dds.Decode(rebuilt[".dd0"]).Width);
    }

    [Fact]
    public void EncodeLike_RejectsUnsupportedOriginals()
    {
        var original = Dds.Encode(Noise(64), DdsFormat.Bc1, mipmaps: false);
        "ATI2"u8.CopyTo(original.AsSpan(84));
        Assert.Throws<NotSupportedException>(() => Dds.EncodeLike(Noise(64), original));
        Assert.Throws<InvalidDataException>(() => Dds.EncodeLike(Noise(64), new byte[64]));
    }
}

public class MeshBakerTests
{
    [Fact]
    public void Bake_SmoothsShallowAnglesAndKeepsCreases()
    {
        // Two quads: the second is tilted 20 degrees against the first, a third wall stands at 90 degrees.
        var part = new MeshPart(SurfaceKind.Camo);
        double rise = Math.Tan(20 * Math.PI / 180);
        int a = part.AddVertex(0, 0, 0, 0, 0), b = part.AddVertex(1, 0, 0, 1, 0), c = part.AddVertex(1, 0, 1, 1, 1), d = part.AddVertex(0, 0, 1, 0, 1);
        int e = part.AddVertex(2, rise, 0, 0, 0), f = part.AddVertex(2, rise, 1, 0, 0);
        int g = part.AddVertex(0, 1, 0, 0, 0), h = part.AddVertex(0, 1, 1, 0, 0);
        part.Indices.AddRange([a, c, b, a, d, c, b, c, f, b, f, e, a, g, h, a, h, d]);

        float[] baked = MeshBaker.Bake(part);
        Assert.Equal(6 * 3 * MeshBaker.Stride, baked.Length);

        System.Numerics.Vector3 Normal(int vertex) => new(baked[vertex * 8 + 3], baked[vertex * 8 + 4], baked[vertex * 8 + 5]);
        for (int v = 0; v < 18; v++) Assert.InRange(Normal(v).Length(), 0.999f, 1.001f);

        // Vertex 2 is corner b of the first quad: shared with the tilted quad, so its normal leans toward it.
        Assert.True(Normal(2).X < -0.05f);
        Assert.True(Normal(2).Y > 0.9f);
        // Vertex 0 is corner a: shared with the wall at 90 degrees, so it keeps the flat normal.
        Assert.Equal(0f, Normal(0).X, 3);
        Assert.Equal(1f, Normal(0).Y, 3);
    }

    [Fact]
    public void Bake_HandlesBuiltInHulls()
    {
        foreach (var hull in Enum.GetValues<HullClass>())
        {
            foreach (var part in ShipBuilder.Build(hull).Parts)
            {
                float[] baked = MeshBaker.Bake(part);
                Assert.Equal(part.Indices.Count * MeshBaker.Stride, baked.Length);
                Assert.DoesNotContain(baked, float.IsNaN);
            }
        }
    }
}

public class GltfLoaderTests
{
    internal static byte[] BuildGlb(string json, byte[] bin)
    {
        byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
        int jsonPadded = (jsonBytes.Length + 3) & ~3, binPadded = (bin.Length + 3) & ~3;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + jsonPadded + 8 + binPadded));
        w.Write((uint)jsonPadded); w.Write(0x4E4F534Au); w.Write(jsonBytes); w.Write(new string(' ', jsonPadded - jsonBytes.Length).ToCharArray());
        w.Write((uint)binPadded); w.Write(0x004E4942u); w.Write(bin); w.Write(new byte[binPadded - bin.Length]);
        w.Flush();
        return ms.ToArray();
    }

    internal static byte[] TriangleBin()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        foreach (float f in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) w.Write(f);            // positions, offset 0
        foreach (float f in new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 }) w.Write(f);            // normals, offset 36
        foreach (float f in new float[] { 0, 0, 1, 0, 0, 1 }) w.Write(f);                     // uvs, offset 72
        foreach (ushort i in new ushort[] { 0, 1, 2 }) w.Write(i);                            // indices, offset 96
        w.Write(new byte[] { 1, 2, 3, 4 });                                                   // image, offset 102
        w.Flush();
        return ms.ToArray();
    }

    internal const string TriangleJson = """
        {
          "asset": { "version": "2.0" },
          "scene": 0,
          "scenes": [ { "nodes": [0] } ],
          "nodes": [ { "children": [1], "translation": [10, 0, 0] }, { "mesh": 0, "scale": [2, 2, 2] } ],
          "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 } ] } ],
          "materials": [ { "name": "Hull", "alphaMode": "MASK",
            "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 }, "metallicFactor": 0.25, "roughnessFactor": 0.5 } } ],
          "textures": [ { "source": 0 } ],
          "images": [ { "name": "Ship_Hull_a", "bufferView": 4, "mimeType": "image/png" } ],
          "buffers": [ { "byteLength": 106 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 72, "byteLength": 24 }, { "buffer": 0, "byteOffset": 96, "byteLength": 6 },
            { "buffer": 0, "byteOffset": 102, "byteLength": 4 } ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5123, "count": 3, "type": "SCALAR" } ]
        }
        """;

    [Fact]
    public void Parse_ReadsGeometryTransformsAndMaterial()
    {
        byte[]? decoded = null;
        var model = GltfLoader.Parse(BuildGlb(TriangleJson, TriangleBin()), bytes => { decoded = bytes; return new PixelBuffer(2, 2); });

        Assert.True(model.HasAuthoredUvs);
        var part = Assert.Single(model.Parts);
        Assert.Equal(SurfaceKind.Textured, part.Kind);
        Assert.Equal([0, 1, 2], part.Indices);
        // Scale by 2 in the child, then translate by 10 in the parent.
        Assert.Equal([10f, 0f, 0f, 12f, 0f, 0f, 10f, 2f, 0f], part.Positions);
        Assert.Equal(9, part.Normals.Count);
        Assert.Equal([0f, 0f, 1f, 0f, 0f, 1f], part.Uvs);

        var material = Assert.Single(model.Materials);
        Assert.Equal("Hull", material.Name);
        Assert.Equal("Ship_Hull_a", material.BaseColorImage);
        Assert.NotNull(material.BaseColor);
        Assert.Null(material.Normal);
        Assert.Equal(0.25f, material.Metallic);
        Assert.Equal(0.5f, material.Roughness);
        Assert.Equal(0.5f, material.AlphaCutoff);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, decoded);

        float[] baked = MeshBaker.Bake(part);
        Assert.Equal(1f, baked[5], 4); // authored normal kept, length restored after scaling
    }

    [Fact]
    public void Parse_HidesTheArmourModel()
    {
        // The same triangle a second time, with a see-through material that has no texture.
        static string WithShell(string name) => TriangleJson
            .Replace("\"indices\": 3, \"material\": 0 } ]",
                "\"indices\": 3, \"material\": 0 }, { \"attributes\": { \"POSITION\": 0 }, \"indices\": 3, \"material\": 1 } ]")
            .Replace("\"roughnessFactor\": 0.5 } } ]",
                "\"roughnessFactor\": 0.5 } }, { \"name\": \"" + name + "\", \"alphaMode\": \"BLEND\", \"doubleSided\": true } ]");

        // A ship export names the materials of its armour model armor_...
        var model = GltfLoader.Parse(BuildGlb(WithShell("armor_Armor_Bow"), TriangleBin()), _ => new PixelBuffer(2, 2));
        Assert.Equal([("Hull", false), ("armor_Armor_Bow", true)], model.Parts.Select(p => (p.Material!.Name, p.Hidden)));
        Assert.Equal(2, model.TriangleCount);
        Assert.Equal(1, model.VisibleTriangleCount);

        // Other see-through parts without a texture stay.
        var glazed = GltfLoader.Parse(BuildGlb(WithShell("Glass"), TriangleBin()), _ => new PixelBuffer(2, 2));
        Assert.Equal([("Hull", false), ("Glass", false)], glazed.Parts.Select(p => (p.Material!.Name, p.Hidden)));

        Assert.True(GltfLoader.IsArmor(new PartMaterial { Name = "Armor_Armor_Hull", Blend = true }));
        Assert.False(GltfLoader.IsArmor(new PartMaterial { Name = "armor_Plate", Blend = true, BaseColorImage = "Plate_a" }));
        Assert.False(GltfLoader.IsArmor(new PartMaterial { Name = "armor_Plate" }));
    }

    [Fact]
    public void Parse_RejectsBrokenFiles()
    {
        Assert.Throws<InvalidDataException>(() => GltfLoader.Parse(new byte[32], _ => null));
        string outOfRange = TriangleJson.Replace("\"count\": 3, \"type\": \"SCALAR\"", "\"count\": 300, \"type\": \"SCALAR\"");
        Assert.Throws<InvalidDataException>(() => GltfLoader.Parse(BuildGlb(outOfRange, TriangleBin()), _ => null));
        string badIndex = TriangleJson.Replace("\"POSITION\": 0", "\"POSITION\": 9");
        Assert.Throws<InvalidDataException>(() => GltfLoader.Parse(BuildGlb(badIndex, TriangleBin()), _ => null));
    }
}

public class RealFileRuleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-rules-" + Guid.NewGuid().ToString("N"));

    public RealFileRuleTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void PngDecode_RoundTripsEncoderOutput()
    {
        var image = new PixelBuffer(37, 19);
        new Random(11).NextBytes(image.Data);
        var decoded = Png.Decode(Png.Encode(image));
        Assert.Equal(image.Width, decoded.Width);
        Assert.Equal(image.Data, decoded.Data);
        Assert.Throws<InvalidDataException>(() => Png.Decode(new byte[64]));
    }

    [Fact]
    public void IsConsistent_RejectsCopiesOfOneFile()
    {
        var image = new PixelBuffer(1024, 1024);
        var group = GameTextureSet.BuildSynthetic(image, DdsFormat.Bc1);
        foreach (var (ext, bytes) in group) File.WriteAllBytes(Path.Combine(_root, "Good_a" + ext), bytes);
        Assert.True(GameTextureSet.IsConsistent(GameTextureSet.FindSiblings(Path.Combine(_root, "Good_a.dds"))));

        // The same single-level file saved under every extension, as found in a hand-assembled pack.
        foreach (string ext in new[] { ".dd0", ".dd1", ".dds" }) File.WriteAllBytes(Path.Combine(_root, "Bad_a" + ext), group[".dd0"]);
        Assert.False(GameTextureSet.IsConsistent(GameTextureSet.FindSiblings(Path.Combine(_root, "Bad_a.dds"))));
    }

    [Theory]
    [InlineData("ISB007_Lepanto_1945_a.dd0", "content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_a.dds")]
    [InlineData("IGM068_381mm_50_quad_OTTO_a.dds", "content/gameplay/italy/gun/main/textures/IGM068_381mm_50_quad_OTTO_a.dds")]
    [InlineData("IGS034_90mm50_barrels_2_M1939_a.dds", "content/gameplay/italy/gun/secondary/textures/IGS034_90mm50_barrels_2_M1939_a.dds")]
    [InlineData("camo.dds", null)]
    [InlineData("XSB001_Unknown_a.dds", null)]
    public void GuessRelativePath_FollowsClientNaming(string file, string? expected) =>
        Assert.Equal(expected, ModInstaller.GuessRelativePath(file));
}

public class PaintRegionTests
{
    private static readonly Rgb Paint = new(115, 137, 148), Deck = new(61, 64, 64), Band = new(124, 43, 39);

    /// <summary>Sheet with grey paint on the top 55 percent, a dark deck below it, and a red band at the bottom.</summary>
    private static PixelBuffer Sheet(int size = 256)
    {
        var sheet = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            var c = y < size * 55 / 100 ? Paint : y < size * 85 / 100 ? Deck : Band;
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;
                // Panel lines on the paint, as detail for the repaint to keep.
                double k = c == Paint && x % 32 == 0 ? 0.7 : 1;
                sheet.Data[o] = (byte)(c.B * k); sheet.Data[o + 1] = (byte)(c.G * k); sheet.Data[o + 2] = (byte)(c.R * k);
                sheet.Data[o + 3] = 255;
            }
        }
        return sheet;
    }

    private static bool Near(Rgb a, Rgb b, int tolerance = 10) =>
        Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    [Fact]
    public void Detect_finds_the_areas_and_selects_the_paint()
    {
        var regions = PaintRegions.Detect(Sheet());
        Assert.Contains(regions, r => Near(r.Color, Paint) && r.Paint);
        Assert.Contains(regions, r => Near(r.Color, Deck) && !r.Paint);
        Assert.Contains(regions, r => Near(r.Color, Band) && !r.Paint);
        Assert.True(regions[0].Share >= regions[^1].Share);
        Assert.InRange(regions.Sum(r => r.Share), 0.9, 1.0001);
    }

    [Fact]
    public void Mask_covers_the_painted_area_only()
    {
        var sheet = Sheet();
        var mask = PaintRegions.Mask(sheet, PaintRegions.Detect(sheet));
        Assert.Equal(1f, mask[40 * 256 + 100]);
        Assert.Equal(0f, mask[180 * 256 + 100]);
        Assert.Equal(0f, mask[240 * 256 + 100]);
    }

    [Fact]
    public void Mask_without_regions_covers_everything()
    {
        var mask = PaintRegions.Mask(Sheet(32), []);
        Assert.All(mask, v => Assert.Equal(1f, v));
    }

    [Fact]
    public void Masked_render_keeps_unselected_areas_and_carries_detail_into_the_paint()
    {
        var sheet = Sheet();
        var recipe = new SkinRecipe
        {
            Pattern = PatternKind.Solid, Color1 = new Rgb(200, 40, 40), Fade = 0, Rust = 0, Grime = 0, Plating = 0,
            RegionMask = true, Regions = PaintRegions.Detect(sheet),
        };
        var result = SkinRenderer.Render(recipe, 256, 256, sheet, 1);

        // Deck and band pixels away from the borders are untouched.
        foreach (int y in new[] { 180, 240 })
        {
            int o = (y * 256 + 100) * 4;
            Assert.Equal(sheet.Data.AsSpan(o, 4).ToArray(), result.Data.AsSpan(o, 4).ToArray());
        }

        // The paint takes the new colour, and a panel line stays darker than the plate beside it.
        int plate = (40 * 256 + 112) * 4, line = (40 * 256 + 96) * 4;
        Assert.True(result.Data[plate + 2] > 150 && result.Data[plate + 1] < 90);
        Assert.True(result.Data[line + 2] < result.Data[plate + 2] - 15);
    }

    [Fact]
    public void Unmasked_render_paints_every_area()
    {
        var sheet = Sheet();
        var recipe = new SkinRecipe { Pattern = PatternKind.Solid, Color1 = new Rgb(200, 40, 40), Blend = BlendMode.Replace };
        var result = SkinRenderer.Render(recipe, 256, 256, sheet, 1);
        int o = (180 * 256 + 100) * 4;
        Assert.NotEqual(sheet.Data.AsSpan(o, 3).ToArray(), result.Data.AsSpan(o, 3).ToArray());
    }

    [Fact]
    public void Regions_survive_the_project_file()
    {
        var recipe = new SkinRecipe { RegionMask = true, Regions = [new PaintRegion(Paint, true, 0.55), new PaintRegion(Deck, false, 0.3)] };
        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.True(loaded.RegionMask);
        Assert.Equal(recipe.Regions, loaded.Regions);
        Assert.Empty(SkinRecipe.FromJson("{}").Regions);
    }
}

public class StampTests
{
    private static PixelBuffer Filled(int width, int height, Rgb color, byte alpha = 255)
    {
        var image = new PixelBuffer(width, height);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            image.Data[i] = color.B; image.Data[i + 1] = color.G; image.Data[i + 2] = color.R; image.Data[i + 3] = alpha;
        }
        return image;
    }

    private static void Box(PixelBuffer image, int x0, int y0, int x1, int y1, Rgb color, byte alpha = 255)
    {
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int o = (y * image.Width + x) * 4;
                image.Data[o] = color.B; image.Data[o + 1] = color.G; image.Data[o + 2] = color.R; image.Data[o + 3] = alpha;
            }
        }
    }

    private static Rgb At(PixelBuffer image, int x, int y)
    {
        int o = (y * image.Width + x) * 4;
        return new Rgb(image.Data[o + 2], image.Data[o + 1], image.Data[o]);
    }

    private static readonly Rgb White = new(255, 255, 255), Blue = new(30, 60, 200), Red = new(200, 30, 30), Grey = new(120, 120, 120);

    [Fact]
    public void Cutout_removes_the_white_around_the_subject_and_crops_to_it()
    {
        var image = Filled(100, 80, White);
        Box(image, 20, 10, 59, 49, Blue);
        Box(image, 30, 20, 32, 22, White); // a highlight, too small to be background

        var cut = Stamps.Cutout(image, removeBackground: true);
        Assert.Equal((40, 40), (cut.Width, cut.Height));
        Assert.Equal(255, cut.Data[(20 * 40 + 20) * 4 + 3]);
        Assert.Equal(255, cut.Data[(11 * 40 + 11) * 4 + 3]);
        Assert.Equal(White, At(cut, 11, 11));
    }

    [Fact]
    public void Cutout_removes_large_enclosed_white()
    {
        var image = Filled(100, 100, White);
        Box(image, 10, 10, 89, 89, Blue);
        Box(image, 30, 30, 69, 69, White);

        var cut = Stamps.Cutout(image, removeBackground: true);
        Assert.Equal((80, 80), (cut.Width, cut.Height));
        Assert.Equal(0, cut.Data[(40 * 80 + 40) * 4 + 3]);
        Assert.Equal(255, cut.Data[(5 * 80 + 40) * 4 + 3]);
    }

    [Fact]
    public void Cutout_keeps_white_when_the_image_has_its_own_transparency_or_removal_is_off()
    {
        var image = Filled(60, 60, White, alpha: 0);
        Box(image, 10, 10, 49, 49, White);
        var cut = Stamps.Cutout(image, removeBackground: true);
        Assert.Equal((40, 40), (cut.Width, cut.Height));
        Assert.Equal(255, cut.Data[(20 * 40 + 20) * 4 + 3]);

        var opaque = Filled(30, 20, White);
        var kept = Stamps.Cutout(opaque, removeBackground: false);
        Assert.Equal((30, 20), (kept.Width, kept.Height));
    }

    [Fact]
    public void Draw_places_scales_and_rotates_the_image()
    {
        var cut = Filled(10, 20, Red);
        var target = Filled(200, 100, Grey);
        Stamps.Draw(target, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2));
        Assert.Equal(Red, At(target, 100, 50));
        Assert.Equal(Red, At(target, 100, 57));
        Assert.Equal(Grey, At(target, 108, 50));

        var turned = Filled(200, 100, Grey);
        Stamps.Draw(turned, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2, Rotation: 90));
        Assert.Equal(Red, At(turned, 108, 50));
        Assert.Equal(Grey, At(turned, 100, 57));
    }

    [Fact]
    public void Draw_mirrors_and_rotates_clockwise()
    {
        var cut = Filled(20, 20, Red);
        Box(cut, 10, 0, 19, 19, Blue); // blue on the right half
        var plain = Filled(100, 100, Grey);
        Stamps.Draw(plain, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2));
        Assert.Equal(Red, At(plain, 45, 50));
        Assert.Equal(Blue, At(plain, 55, 50));

        var mirrored = Filled(100, 100, Grey);
        Stamps.Draw(mirrored, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2, Flip: true));
        Assert.Equal(Blue, At(mirrored, 45, 50));

        // A quarter turn clockwise moves the right half to the bottom.
        var turned = Filled(100, 100, Grey);
        Stamps.Draw(turned, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2, Rotation: 90));
        Assert.Equal(Blue, At(turned, 50, 55));
        Assert.Equal(Red, At(turned, 50, 45));
    }

    [Fact]
    public void Draw_blends_by_coverage_and_ignores_stamps_off_the_texture()
    {
        var cut = Filled(10, 10, Red, alpha: 128);
        var target = Filled(50, 50, Grey);
        Stamps.Draw(target, cut, new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2));
        var mixed = At(target, 25, 25);
        Assert.InRange(mixed.R, 155, 165);
        Assert.InRange(mixed.G, 70, 80);

        var untouched = Filled(50, 50, Grey);
        Stamps.Draw(untouched, cut, new SkinStamp("stamp.png", 3, 3, Size: 0.2));
        Assert.Equal(Filled(50, 50, Grey).Data, untouched.Data);
    }

    [Fact]
    public void Contains_follows_the_size_aspect_and_rotation_of_a_stamp()
    {
        // 40 pixels high and 80 wide on a 200 by 100 texture, centred at 100, 50.
        var stamp = new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.4);
        Assert.True(Stamps.Contains(stamp, 2, 0.5, 0.5, 200, 100));
        Assert.True(Stamps.Contains(stamp, 2, 0.69, 0.5, 200, 100));
        Assert.False(Stamps.Contains(stamp, 2, 0.71, 0.5, 200, 100));
        Assert.True(Stamps.Contains(stamp, 2, 0.5, 0.69, 200, 100));
        Assert.False(Stamps.Contains(stamp, 2, 0.5, 0.71, 200, 100));

        // A quarter turn swaps the reach along the two axes.
        var turned = stamp with { Rotation = 90 };
        Assert.False(Stamps.Contains(turned, 2, 0.69, 0.5, 200, 100));
        Assert.True(Stamps.Contains(turned, 2, 0.59, 0.5, 200, 100));
        Assert.True(Stamps.Contains(turned, 2, 0.5, 0.89, 200, 100));
        Assert.False(Stamps.Contains(turned, 2, 0.5, 0.91, 200, 100));
        Assert.False(Stamps.Contains(stamp, 2, 0.5, 0.5, 0, 0));
    }

    [Fact]
    public void HitTest_returns_the_preferred_stamp_then_the_one_drawn_last()
    {
        SkinStamp[] stamps =
        [
            new("a.png", 0.3, 0.5, Size: 0.4),
            new("b.png", 0.4, 0.5, Size: 0.4),
            new("c.png", 0.8, 0.5, Size: 0.2),
        ];
        static double Square(SkinStamp stamp) => 1;

        Assert.Equal(0, Stamps.HitTest(stamps, Square, 0.15, 0.5, 100, 100));
        // Both a and b cover this point.
        Assert.Equal(1, Stamps.HitTest(stamps, Square, 0.35, 0.5, 100, 100));
        Assert.Equal(0, Stamps.HitTest(stamps, Square, 0.35, 0.5, 100, 100, preferred: 0));
        Assert.Equal(2, Stamps.HitTest(stamps, Square, 0.8, 0.5, 100, 100, preferred: 0));
        Assert.Equal(-1, Stamps.HitTest(stamps, Square, 0.8, 0.9, 100, 100));
        Assert.Equal(-1, Stamps.HitTest([], Square, 0.5, 0.5, 100, 100, preferred: 3));
    }

    [Fact]
    public void HitTest_passes_over_locked_and_hidden_stamps()
    {
        SkinStamp[] stamps =
        [
            new("a.png", 0.3, 0.5, Size: 0.4),
            new("b.png", 0.3, 0.5, Size: 0.4, Locked: true),
            new("c.png", 0.3, 0.5, Size: 0.4, Hidden: true),
        ];
        static double Square(SkinStamp stamp) => 1;

        // The stamps drawn over the first one cannot be picked, so the click reaches it.
        Assert.Equal(0, Stamps.HitTest(stamps, Square, 0.3, 0.5, 100, 100));
        Assert.Equal(0, Stamps.HitTest(stamps, Square, 0.3, 0.5, 100, 100, preferred: 1));
        Assert.Equal(-1, Stamps.HitTest(stamps[1..], Square, 0.3, 0.5, 100, 100, preferred: 0));
    }

    [Fact]
    public void HandleAt_finds_the_corners_the_rotation_handle_and_the_body()
    {
        // 200 pixels high and wide on a 1000-pixel texture, centred: corners at 400 and 600.
        var stamp = new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2);
        double above = 0.4 - Stamps.RotateOffset;
        Assert.Equal(StampHandle.Body, Stamps.HandleAt(stamp, 1, 0.5, 0.5, 1000, 1000));
        Assert.Equal(StampHandle.Corner, Stamps.HandleAt(stamp, 1, 0.4, 0.4, 1000, 1000));
        Assert.Equal(StampHandle.Corner, Stamps.HandleAt(stamp, 1, 0.605, 0.595, 1000, 1000));
        Assert.Equal(StampHandle.Rotate, Stamps.HandleAt(stamp, 1, 0.5, above, 1000, 1000));
        Assert.Equal(StampHandle.None, Stamps.HandleAt(stamp, 1, 0.5, above - 0.03, 1000, 1000));
        Assert.Equal(StampHandle.None, Stamps.HandleAt(stamp, 1, 0.7, 0.5, 1000, 1000));

        // A quarter turn clockwise puts the rotation handle to the right of the stamp.
        var turned = stamp with { Rotation = 90 };
        Assert.Equal(StampHandle.Rotate, Stamps.HandleAt(turned, 1, 0.6 + Stamps.RotateOffset, 0.5, 1000, 1000));
        Assert.Equal(StampHandle.None, Stamps.HandleAt(turned, 1, 0.5, above, 1000, 1000));
        Assert.Equal(StampHandle.None, Stamps.HandleAt(stamp, 1, 0.5, 0.5, 0, 0));
    }

    [Fact]
    public void SizeToward_and_RotationToward_follow_the_pointer()
    {
        var stamp = new SkinStamp("stamp.png", 0.5, 0.5, Size: 0.2);
        // A corner dragged to 300 pixels left and above the centre of a square stamp: 600 pixels high.
        Assert.Equal(0.6, Stamps.SizeToward(stamp, 1, 0.2, 0.2, 1000, 1000), 6);
        // Twice as wide as high: the corner lies 2 across and 1 down from the centre.
        Assert.Equal(0.2, Stamps.SizeToward(stamp, 2, 0.7, 0.6, 1000, 1000), 6);
        Assert.Equal(0.005, Stamps.SizeToward(stamp, 1, 0.5, 0.5, 1000, 1000), 6);

        Assert.Equal(0, Stamps.RotationToward(stamp, 0.5, 0.1, 1000, 1000), 6);
        Assert.Equal(90, Stamps.RotationToward(stamp, 0.9, 0.5, 1000, 1000), 6);
        Assert.Equal(180, Math.Abs(Stamps.RotationToward(stamp, 0.5, 0.9, 1000, 1000)), 6);
        Assert.Equal(-90, Stamps.RotationToward(stamp, 0.1, 0.5, 1000, 1000), 6);
        // The texture is twice as wide as high: equal fractions are not equal distances.
        Assert.Equal(Math.Atan2(2, 1) * 180 / Math.PI, Stamps.RotationToward(stamp, 0.6, 0.4, 2000, 1000), 6);
        Assert.Equal(15, Stamps.RotationToward(stamp with { Rotation = 15 }, 0.5, 0.5, 1000, 1000), 6);
    }

    [Fact]
    public void Handles_lie_where_Contains_ends()
    {
        var stamp = new SkinStamp("stamp.png", 0.4, 0.6, Size: 0.2, Rotation: 30);
        var handles = Stamps.Handles(stamp, 1.5, 800, 400);
        Assert.Equal(5, handles.Length);
        for (int i = 0; i < 4; i++)
        {
            // A little toward the centre from a corner is inside the stamp; a little away is outside.
            double cx = 0.4 * 800, cy = 0.6 * 400;
            double inX = (handles[i].X * 0.98 + cx * 0.02) / 800, inY = (handles[i].Y * 0.98 + cy * 0.02) / 400;
            double outX = (handles[i].X * 1.02 - cx * 0.02) / 800, outY = (handles[i].Y * 1.02 - cy * 0.02) / 400;
            Assert.True(Stamps.Contains(stamp, 1.5, inX, inY, 800, 400));
            Assert.False(Stamps.Contains(stamp, 1.5, outX, outY, 800, 400));
        }
        Assert.False(Stamps.Contains(stamp, 1.5, handles[4].X / 800, handles[4].Y / 400, 800, 400));
    }

    [Fact]
    public void Render_leaves_hidden_stamps_out()
    {
        var recipe = new SkinRecipe
        {
            Pattern = PatternKind.Solid, Color1 = Grey, Fade = 0, Rust = 0, Grime = 0, Plating = 0,
            Stamps = [new SkinStamp("a.png", 0.25, 0.5, Size: 0.3), new SkinStamp("a.png", 0.75, 0.5, Size: 0.3, Hidden: true)],
        };
        var cut = Filled(16, 16, Red);
        var image = SkinRenderer.Render(recipe, 128, 64, null, 1, stampImage: _ => cut);
        Assert.Equal(Red, At(image, 32, 32));
        Assert.True(At(image, 96, 32).G > 100);
    }

    [Fact]
    public void Locked_and_hidden_are_saved_with_a_stamp_and_default_to_off()
    {
        var recipe = new SkinRecipe { Stamps = [new SkinStamp("a.png", Locked: true), new SkinStamp("b.png", Hidden: true)] };
        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.True(loaded.Stamps[0].Locked);
        Assert.False(loaded.Stamps[0].Hidden);
        Assert.True(loaded.Stamps[1].Hidden);

        var old = SkinRecipe.FromJson("""{"Stamps":[{"ImagePath":"a.png","X":0.2,"Y":0.3,"Size":0.1}]}""");
        Assert.False(old.Stamps[0].Locked);
        Assert.False(old.Stamps[0].Hidden);
    }

    [Fact]
    public void Render_draws_stamps_through_the_resolver_and_skips_missing_images()
    {
        var recipe = new SkinRecipe
        {
            Pattern = PatternKind.Solid, Color1 = Grey, Fade = 0, Rust = 0, Grime = 0, Plating = 0,
            Stamps = [new SkinStamp("a.png", 0.25, 0.5, Size: 0.3), new SkinStamp("missing.png", 0.75, 0.5, Size: 0.3)],
        };
        var cut = Filled(16, 16, Red);
        var image = SkinRenderer.Render(recipe, 128, 64, null, 1, stampImage: s => s.ImagePath == "a.png" ? cut : null);
        Assert.Equal(Red, At(image, 32, 32));
        Assert.True(At(image, 96, 32).G > 100);

        var without = SkinRenderer.Render(recipe, 128, 64, null, 1);
        Assert.True(At(without, 32, 32).G > 100);
    }

    [Fact]
    public void Grade_is_neutral_at_one_and_follows_each_control()
    {
        var image = Filled(4, 4, new Rgb(180, 90, 60));
        SkinRenderer.Grade(image, 1, 1, 1);
        Assert.Equal(new Rgb(180, 90, 60), At(image, 1, 1));

        var grey = Filled(4, 4, new Rgb(180, 90, 60));
        SkinRenderer.Grade(grey, 0, 1, 1);
        Assert.Equal(new Rgb(180, 180, 180), At(grey, 1, 1));

        var bright = Filled(4, 4, new Rgb(180, 90, 60));
        SkinRenderer.Grade(bright, 1, 0.7, 1);
        Assert.True(At(bright, 1, 1).R > 190);
        // Hue is kept: channels keep their ratio to the brightest one.
        Assert.InRange(At(bright, 1, 1).G / (double)At(bright, 1, 1).R, 0.49, 0.51);

        var vivid = Filled(4, 4, new Rgb(180, 90, 60));
        SkinRenderer.Grade(vivid, 1.5, 1, 1);
        Assert.Equal(180, At(vivid, 1, 1).R);
        Assert.True(At(vivid, 1, 1).B < 10);
    }

    [Fact]
    public void Stamps_and_grade_survive_the_project_file()
    {
        var recipe = new SkinRecipe
        {
            Stamps = [new SkinStamp(@"C:\art\emblem.png", 0.2, 0.7, 0.1, 45, true, false)],
            Saturation = 1.3, Gamma = 0.78, Contrast = 1.1,
        };
        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.Equal(recipe.Stamps, loaded.Stamps);
        Assert.Equal((1.3, 0.78, 1.1), (loaded.Saturation, loaded.Gamma, loaded.Contrast));
        Assert.True(loaded.HasGrade);

        var old = SkinRecipe.FromJson("{}");
        Assert.Empty(old.Stamps);
        Assert.False(old.HasGrade);
    }
}


public class IslandTests
{
    /// <summary>Adds a rectangle to a part: two triangles at height <paramref name="z"/> over the given UV range.</summary>
    private static void Quad(MeshPart part, double u0, double v0, double u1, double v1, double z = 0, double shiftX = 0)
    {
        int a = part.AddVertex(u0 + shiftX, v0, z, u0, v0), b = part.AddVertex(u1 + shiftX, v0, z, u1, v0);
        int c = part.AddVertex(u1 + shiftX, v1, z, u1, v1), d = part.AddVertex(u0 + shiftX, v1, z, u0, v1);
        part.Indices.AddRange([a, b, c, a, c, d]);
    }

    private static ShipModel Model(Action<MeshPart> build)
    {
        var model = new ShipModel { HasAuthoredUvs = true };
        var part = new MeshPart(SurfaceKind.Textured);
        build(part);
        model.Parts.Add(part);
        return model;
    }

    private static PixelBuffer Filled(int width, int height, Rgb color)
    {
        var image = new PixelBuffer(width, height);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            image.Data[i] = color.B; image.Data[i + 1] = color.G; image.Data[i + 2] = color.R; image.Data[i + 3] = 255;
        }
        return image;
    }

    private static Rgb At(PixelBuffer image, int x, int y)
    {
        int o = (y * image.Width + x) * 4;
        return new Rgb(image.Data[o + 2], image.Data[o + 1], image.Data[o]);
    }

    private static readonly Rgb Blue = new(30, 60, 200), Red = new(200, 30, 30), Grey = new(120, 120, 120);

    [Fact]
    public void Separate_rectangles_are_separate_islands()
    {
        var model = Model(p => { Quad(p, 0.05, 0.1, 0.45, 0.9); Quad(p, 0.55, 0.1, 0.95, 0.9, z: 1); });
        var map = IslandMap.Build(model, _ => true, 256);
        Assert.Equal(2, map.Count);
        Assert.NotEqual(0, map.IdAt(64, 128));
        Assert.NotEqual(map.IdAt(64, 128), map.IdAt(192, 128));
        Assert.Equal(0, map.IdAt(128, 128));

        var left = map.Around(0.25, 0.5)!;
        Assert.Equal(1, left.Coverage(0.25, 0.5), 3);
        Assert.Equal(1, left.Coverage(0.44, 0.5), 3);
        Assert.Equal(0, left.Coverage(0.75, 0.5), 3);
        Assert.Equal(0, left.Coverage(0.5, 0.5), 3);
    }

    [Fact]
    public void Triangles_that_share_corners_form_one_island()
    {
        // Two rectangles side by side, with the shared corners stored twice as exporters do at hard edges.
        var model = Model(p => { Quad(p, 0.1, 0.1, 0.5, 0.9); Quad(p, 0.5, 0.1, 0.9, 0.9); });
        Assert.Equal(1, IslandMap.Build(model, _ => true, 256).Count);
    }

    [Fact]
    public void Islands_that_only_touch_in_the_texture_stay_apart()
    {
        // Same texture edge, different places on the ship.
        var model = Model(p => { Quad(p, 0.1, 0.1, 0.5, 0.9); Quad(p, 0.5, 0.1, 0.9, 0.9, z: 3, shiftX: 7); });
        var map = IslandMap.Build(model, _ => true, 256);
        Assert.Equal(2, map.Count);
        var left = map.Around(0.3, 0.5)!;
        Assert.Equal(1, left.Coverage(0.3, 0.5), 3);
        Assert.Equal(0, left.Coverage(0.7, 0.5), 3);
    }

    [Fact]
    public void Parts_that_use_the_same_texels_form_one_island()
    {
        // Port and starboard sides mapped to the same area.
        var model = Model(p => { Quad(p, 0.1, 0.1, 0.9, 0.9); Quad(p, 0.3, 0.3, 0.7, 0.7, z: 5, shiftX: 2); });
        Assert.Equal(1, IslandMap.Build(model, _ => true, 256).Count);
    }

    [Fact]
    public void Only_the_chosen_parts_are_mapped()
    {
        var model = new ShipModel { HasAuthoredUvs = true };
        var hull = new MeshPart(SurfaceKind.Textured) { Material = new PartMaterial { Name = "hull" } };
        var gun = new MeshPart(SurfaceKind.Textured) { Material = new PartMaterial { Name = "gun" } };
        Quad(hull, 0.1, 0.1, 0.4, 0.4);
        Quad(gun, 0.6, 0.6, 0.9, 0.9);
        model.Parts.Add(hull);
        model.Parts.Add(gun);
        var map = IslandMap.Build(model, p => p.Material?.TextureKey == "hull", 128);
        Assert.Equal(1, map.Count);
        Assert.Equal(0, map.IdAt(96, 96));
    }

    [Fact]
    public void Around_takes_the_nearest_island_in_a_gap_and_none_far_away()
    {
        var model = Model(p => Quad(p, 0.1, 0.1, 0.4, 0.4));
        var map = IslandMap.Build(model, _ => true, 256);
        Assert.NotNull(map.Around(0.41, 0.25));
        Assert.Null(map.Around(0.8, 0.8));
    }

    [Fact]
    public void Repeating_coordinates_land_in_the_first_tile()
    {
        var model = Model(p => Quad(p, 2.1, -0.9, 2.4, -0.6));
        var map = IslandMap.Build(model, _ => true, 128);
        Assert.Equal(1, map.Count);
        Assert.NotEqual(0, map.IdAt(32, 32));
    }

    [Fact]
    public void A_clipped_stamp_stays_on_its_island()
    {
        var model = Model(p => { Quad(p, 0.0, 0.0, 0.48, 1.0); Quad(p, 0.52, 0.0, 1.0, 1.0, z: 1); });
        var map = IslandMap.Build(model, _ => true, 256);
        var target = Filled(200, 200, Grey);
        // The stamp is centred on the left island and wide enough to reach well into the right one.
        var stamp = new SkinStamp("s", 0.4, 0.5, 0.5);
        Stamps.Draw(target, Filled(40, 40, Red), stamp, map.Around(stamp.X, stamp.Y));
        Assert.Equal(Red, At(target, 70, 100));
        Assert.Equal(Red, At(target, 92, 100));
        Assert.Equal(Grey, At(target, 110, 100));
        Assert.Equal(Grey, At(target, 125, 100));

        var open = Filled(200, 200, Grey);
        Stamps.Draw(open, Filled(40, 40, Red), stamp);
        Assert.Equal(Red, At(open, 125, 100));
    }

    [Fact]
    public void Render_clips_stamps_unless_they_run_across_parts()
    {
        var model = Model(p => { Quad(p, 0.0, 0.0, 0.48, 1.0); Quad(p, 0.52, 0.0, 1.0, 1.0, z: 1); });
        var map = IslandMap.Build(model, _ => true, 256);
        var recipe = new SkinRecipe
        {
            Pattern = PatternKind.Solid, Color1 = Grey, Fade = 0, Rust = 0, Grime = 0, Plating = 0,
            Stamps = [new SkinStamp("s", 0.4, 0.5, 0.5)],
        };
        var image = Filled(40, 40, Red);
        var clipped = SkinRenderer.Render(recipe, 200, 200, null, 1, stampImage: _ => image, islands: map);
        Assert.Equal(Red, At(clipped, 70, 100));
        Assert.Equal(Grey, At(clipped, 125, 100));

        recipe.Stamps = [recipe.Stamps[0] with { AcrossParts = true }];
        var across = SkinRenderer.Render(recipe, 200, 200, null, 1, stampImage: _ => image, islands: map);
        Assert.Equal(Red, At(across, 125, 100));
    }

    [Fact]
    public void Stamps_saved_without_the_setting_are_clipped()
    {
        var recipe = SkinRecipe.FromJson("""{"Stamps":[{"ImagePath":"a.png","X":0.2,"Y":0.3,"Size":0.1,"Rotation":0,"Flip":false,"RemoveBackground":true}]}""");
        Assert.False(Assert.Single(recipe.Stamps).AcrossParts);
        recipe.Stamps = [recipe.Stamps[0] with { AcrossParts = true }];
        Assert.True(SkinRecipe.FromJson(recipe.ToJson()).Stamps[0].AcrossParts);
    }

    [Fact]
    public void Render_without_a_model_draws_stamps_whole()
    {
        // A striped deck: one part of the ship in two colours. Without a model nothing tells where the part ends,
        // so the stamp is not cut at the stripe.
        var texture = Filled(256, 128, Blue);
        for (int y = 0; y < 128; y++)
            for (int x = 128; x < 256; x++) { int o = (y * 256 + x) * 4; texture.Data[o] = Grey.B; texture.Data[o + 1] = Grey.G; texture.Data[o + 2] = Grey.R; }
        var recipe = new SkinRecipe
        {
            Blend = BlendMode.Tint, Opacity = 0, Fade = 0, Rust = 0, Grime = 0, Plating = 0,
            Regions = [new(Blue, true, 0.5), new(Grey, false, 0.5)],
            Stamps = [new SkinStamp("s", 0.42, 0.5, 0.5)],
        };
        var image = Filled(40, 40, Red);
        var result = SkinRenderer.Render(recipe, 256, 128, texture, 1, stampImage: _ => image);
        Assert.Equal(Red, At(result, 100, 64));
        Assert.Equal(Red, At(result, 136, 64));
    }
}

public class ModelCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-models-" + Guid.NewGuid().ToString("N"));

    public ModelCatalogTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Touch(string relative)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    [Fact]
    public void Find_lists_glb_files_of_the_folder_and_its_subfolders()
    {
        Touch("Lepanto.glb");
        Touch("notes.txt");
        Touch("hull.obj");
        Touch(Path.Combine("Japan", "Yamato.GLB"));
        var entries = ModelCatalog.Find(_root);
        Assert.Equal(["Japan" + Path.DirectorySeparatorChar + "Yamato", "Lepanto"], entries.Select(e => e.Name));
        Assert.All(entries, e => Assert.True(File.Exists(e.Path)));
    }

    [Fact]
    public void Find_returns_nothing_for_a_missing_or_empty_folder()
    {
        Assert.Empty(ModelCatalog.Find(Path.Combine(_root, "missing")));
        Assert.Empty(ModelCatalog.Find(null));
        Assert.Empty(ModelCatalog.Find("  "));
        Assert.Empty(ModelCatalog.Find(_root));
    }

    [Fact]
    public void Match_fits_model_names_to_texture_names()
    {
        ModelEntry[] entries =
        [
            new(Path.Combine("m", "Lepanto.glb"), "Lepanto"), new(Path.Combine("m", "Roma.glb"), "Roma"),
            new(Path.Combine("m", "ISB007_Lepanto_1945.glb"), "ISB007_Lepanto_1945"), new(Path.Combine("m", "ab.glb"), "ab"),
        ];
        Assert.Equal("ISB007_Lepanto_1945", ModelCatalog.Match(entries, Path.Combine("x", "ISB007_Lepanto_1945_a.dd0"))?.Name);
        Assert.Equal("Lepanto", ModelCatalog.Match(entries[..2], "ISB007_Lepanto_1945_DeckHouse_a.dds")?.Name);
        Assert.Equal("Roma", ModelCatalog.Match(entries, "ISB510_Roma_1943_a.dds")?.Name);
        Assert.Null(ModelCatalog.Match(entries, "JSB018_Yamato_1945_a.dds"));
        Assert.Null(ModelCatalog.Match(entries, null));
        Assert.Null(ModelCatalog.Match([], "ISB007_Lepanto_1945_a.dds"));
    }
}

public class SheetTests
{
    private static SkinRecipe TwoSheets()
    {
        var recipe = new SkinRecipe
        {
            Name = "Whole ship", BaseTexturePath = "hull_a.dd0", TargetPath = "content/hull_a.dds", RegionMask = true,
            Regions = [new(new Rgb(10, 20, 30), true, 0.5)],
            Stamps = [new SkinStamp("a.png", 0.25, 0.75, Name: "bow")],
        };
        int index = recipe.AddSheet(new SkinSheet
        {
            BaseTexturePath = "deck_a.dd0", TargetPath = "content/deck_a.dds", ImageScale = 2,
            Regions = [new(new Rgb(200, 0, 0), true, 0.2, FillKind.Color, Tint: new Rgb(1, 2, 3))],
        });
        Assert.Equal(1, index);
        return recipe;
    }

    [Fact]
    public void A_new_recipe_has_one_sheet()
    {
        var recipe = new SkinRecipe { BaseTexturePath = "hull_a.dd0" };
        Assert.Equal(1, recipe.SheetCount);
        Assert.Empty(recipe.Sheets);
        Assert.Equal("hull_a.dd0", recipe.SheetAt(0).BaseTexturePath);
        Assert.DoesNotContain("\"Sheets\": [\n    {", recipe.ToJson());
    }

    [Fact]
    public void Selecting_a_sheet_swaps_the_sheet_values_and_keeps_the_shared_ones()
    {
        var recipe = TwoSheets();
        recipe.Saturation = 1.3;
        Assert.Equal(2, recipe.SheetCount);
        Assert.Equal("hull_a.dd0", recipe.BaseTexturePath);

        recipe.SelectSheet(1);
        Assert.Equal(1, recipe.ActiveSheet);
        Assert.Equal("deck_a.dd0", recipe.BaseTexturePath);
        Assert.Equal("content/deck_a.dds", recipe.TargetPath);
        Assert.Equal(2, recipe.ImageScale);
        Assert.Empty(recipe.Stamps);
        Assert.Equal(FillKind.Color, recipe.Regions[0].Fill);
        Assert.Equal(1.3, recipe.Saturation);

        // Edits go to the active sheet only.
        recipe.Stamps = [new SkinStamp("b.png")];
        recipe.SelectSheet(0);
        Assert.Equal("a.png", recipe.Stamps[0].ImagePath);
        Assert.Equal("bow", recipe.Stamps[0].Name);
        Assert.Equal("b.png", recipe.SheetAt(1).Stamps[0].ImagePath);
        Assert.Equal(1, recipe.ImageScale);
    }

    [Fact]
    public void Sheets_survive_saving_and_loading()
    {
        var recipe = TwoSheets();
        recipe.SelectSheet(1);
        recipe.RegionMask = true;
        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.Equal(2, loaded.SheetCount);
        Assert.Equal(1, loaded.ActiveSheet);
        Assert.Equal("deck_a.dd0", loaded.BaseTexturePath);
        Assert.True(loaded.RegionMask);
        Assert.Equal(new Rgb(1, 2, 3), loaded.Regions[0].Tint);
        loaded.SelectSheet(0);
        Assert.Equal("hull_a.dd0", loaded.BaseTexturePath);
        Assert.Equal("bow", loaded.Stamps[0].Name);

        var copy = new SkinRecipe();
        copy.CopyFrom(recipe);
        Assert.Equal(2, copy.SheetCount);
        Assert.Equal("deck_a.dd0", copy.BaseTexturePath);
        copy.SelectSheet(0);
        Assert.Equal("hull_a.dd0", copy.BaseTexturePath);
    }

    [Fact]
    public void A_file_saved_before_sheets_existed_loads_as_one_sheet()
    {
        const string json = """
            { "Name": "Old", "BaseTexturePath": "hull_a.dd0", "RegionMask": true,
              "Regions": [ { "Color": "#7389A0", "Paint": true, "Share": 0.6 } ],
              "Stamps": [ { "ImagePath": "a.png", "X": 0.3, "Y": 0.4, "Size": 0.1 } ] }
            """;
        var recipe = SkinRecipe.FromJson(json);
        Assert.Equal(1, recipe.SheetCount);
        Assert.Equal("hull_a.dd0", recipe.BaseTexturePath);
        Assert.Equal(FillKind.Pattern, recipe.Regions[0].Fill);
        Assert.Null(recipe.Stamps[0].Name);
        Assert.Equal(1, recipe.ImageScale);
        Assert.Empty(recipe.Images);
    }

    [Fact]
    public void ForSheet_gives_a_copy_with_that_sheet_active()
    {
        var recipe = TwoSheets();
        var deck = recipe.ForSheet(1);
        Assert.Equal("deck_a.dd0", deck.BaseTexturePath);
        Assert.Equal("hull_a.dd0", recipe.BaseTexturePath);
        Assert.Equal(0, recipe.ActiveSheet);
        Assert.Equal("hull_a.dd0", recipe.ForSheet(0).BaseTexturePath);
    }

    [Fact]
    public void Removing_sheets_ends_with_one_empty_sheet()
    {
        var recipe = TwoSheets();
        recipe.RemoveSheet(0);
        Assert.Equal(1, recipe.SheetCount);
        Assert.Equal(0, recipe.ActiveSheet);
        Assert.Equal("deck_a.dd0", recipe.BaseTexturePath);
        recipe.RemoveSheet(0);
        Assert.Equal(1, recipe.SheetCount);
        Assert.Null(recipe.BaseTexturePath);
        Assert.Empty(recipe.Regions);

        var other = TwoSheets();
        other.AddSheet(new SkinSheet { BaseTexturePath = "gun_a.dd0" });
        other.SelectSheet(2);
        other.RemoveSheet(0);
        Assert.Equal(2, other.SheetCount);
        Assert.Equal(1, other.ActiveSheet);
        Assert.Equal("gun_a.dd0", other.BaseTexturePath);
    }
}

public class FillTests
{
    private static readonly Rgb Blue = new(30, 60, 200), Grey = new(120, 120, 120), Dark = new(20, 20, 20);

    private static void Rect(PixelBuffer image, int x0, int x1, Rgb color)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int o = (y * image.Width + x) * 4;
                image.Data[o] = color.B; image.Data[o + 1] = color.G; image.Data[o + 2] = color.R; image.Data[o + 3] = 255;
            }
        }
    }

    private static Rgb At(PixelBuffer image, int x, int y)
    {
        int o = (y * image.Width + x) * 4;
        return new Rgb(image.Data[o + 2], image.Data[o + 1], image.Data[o]);
    }

    /// <summary>Blue on the left third, grey in the middle, dark on the right.</summary>
    private static PixelBuffer Source()
    {
        var texture = new PixelBuffer(384, 96);
        Rect(texture, 0, 128, Blue);
        Rect(texture, 128, 256, Grey);
        Rect(texture, 256, 384, Dark);
        return texture;
    }

    private static SkinRecipe Recipe(params PaintRegion[] regions) => new()
    {
        Blend = BlendMode.Tint, Fade = 0, Rust = 0, Grime = 0, Plating = 0, RegionMask = true, Regions = regions,
        Pattern = PatternKind.Solid, Color1 = new Rgb(250, 250, 250),
    };

    [Fact]
    public void A_colour_fill_paints_its_area_and_leaves_the_others()
    {
        var recipe = Recipe(
            new PaintRegion(Blue, true, 0.33, FillKind.Color, Tint: new Rgb(200, 40, 40)),
            new PaintRegion(Grey, false, 0.33),
            new PaintRegion(Dark, false, 0.33));
        var result = SkinRenderer.Render(recipe, 384, 96, Source(), 1);
        Assert.Equal(new Rgb(200, 40, 40), At(result, 60, 48));
        Assert.Equal(Grey, At(result, 190, 48));
        Assert.Equal(Dark, At(result, 320, 48));
    }

    [Fact]
    public void A_colour_fill_keeps_the_shading_of_the_source()
    {
        var texture = Source();
        // A darker band inside the blue area.
        for (int y = 40; y < 56; y++)
            for (int x = 0; x < 128; x++) { int o = (y * 384 + x) * 4; texture.Data[o] = 150; texture.Data[o + 1] = 45; texture.Data[o + 2] = 22; }
        var recipe = Recipe(new PaintRegion(Blue, true, 0.33, FillKind.Color, Tint: new Rgb(200, 40, 40)), new PaintRegion(Grey, false), new PaintRegion(Dark, false));
        var result = SkinRenderer.Render(recipe, 384, 96, texture, 1);
        Assert.True(At(result, 60, 48).R < At(result, 60, 12).R - 20);
    }

    [Fact]
    public void An_image_fill_tiles_the_pattern_image_at_its_scale()
    {
        // 64 pixels wide: left half green, right half yellow. At scale 1 on a 384-pixel render the tile is 6 pixels.
        var image = new PixelBuffer(64, 64);
        Rect(image, 0, 32, new Rgb(0, 160, 0));
        Rect(image, 32, 64, new Rgb(220, 220, 0));
        var recipe = Recipe(new PaintRegion(Blue, false), new PaintRegion(Grey, true, 0.33, FillKind.Image, Image: 0), new PaintRegion(Dark, false));
        recipe.Images = [new PatternImage("tile.png", Scale: 1)];
        int asked = 0;
        var result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: path => { asked++; return path == "tile.png" ? image : null; });
        Assert.Equal(1, asked);
        Assert.Equal(Blue, At(result, 60, 48));
        Assert.Equal(Dark, At(result, 320, 48));
        var a = At(result, 180, 48);
        Assert.Equal(new Rgb(0, 160, 0), a);
        Assert.Equal(new Rgb(220, 220, 0), At(result, 184, 48));
        Assert.Equal(a, At(result, 186, 48));

        // Twice the size on this sheet: the tile is 12 pixels.
        recipe.ImageScale = 2;
        result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: _ => image);
        Assert.Equal(At(result, 180, 48), At(result, 192, 48));
        Assert.NotEqual(At(result, 180, 48), At(result, 186, 48));
    }

    [Fact]
    public void An_image_fill_blends_toward_its_mix_colour()
    {
        var image = new PixelBuffer(64, 64);
        Rect(image, 0, 64, new Rgb(0, 100, 0));
        var recipe = Recipe(new PaintRegion(Blue, false), new PaintRegion(Grey, true, 0.33, FillKind.Image), new PaintRegion(Dark, false));
        recipe.Images = [new PatternImage("tile.png", 1, 0.5, new Rgb(240, 228, 204))];
        var result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: _ => image);
        Assert.Equal(new Rgb(120, 164, 102), At(result, 190, 48));
    }

    [Fact]
    public void A_missing_pattern_image_leaves_the_area_as_it_is()
    {
        var recipe = Recipe(new PaintRegion(Blue, false), new PaintRegion(Grey, true, 0.33, FillKind.Image, Image: 3), new PaintRegion(Dark, false));
        var result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: _ => null);
        Assert.Equal(Grey, At(result, 190, 48));
        recipe.Images = [new PatternImage("gone.png")];
        recipe.Regions = [new PaintRegion(Blue, false), new PaintRegion(Grey, true, 0.33, FillKind.Image), new PaintRegion(Dark, false)];
        result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: _ => null);
        Assert.Equal(Grey, At(result, 190, 48));
    }

    [Fact]
    public void Each_area_takes_its_own_fill_next_to_the_generated_pattern()
    {
        var image = new PixelBuffer(64, 64);
        Rect(image, 0, 64, new Rgb(0, 160, 0));
        var recipe = Recipe(
            new PaintRegion(Blue, true, 0.33),
            new PaintRegion(Grey, true, 0.33, FillKind.Image),
            new PaintRegion(Dark, true, 0.33, FillKind.Color, Tint: new Rgb(90, 20, 34)));
        recipe.Images = [new PatternImage("tile.png", 1)];
        var result = SkinRenderer.Render(recipe, 384, 96, Source(), 1, fillImage: _ => image);
        // The generated pattern is a solid near-white on the blue area.
        var paint = At(result, 60, 48);
        Assert.True(paint.R > 230 && paint.G > 230 && paint.B > 230, paint.ToString());
        Assert.Equal(new Rgb(0, 160, 0), At(result, 190, 48));
        Assert.Equal(new Rgb(90, 20, 34), At(result, 320, 48));
    }
}

public class AreaTests
{
    private static readonly Rgb Grey = new(120, 120, 120), Red = new(170, 40, 40), White = new(200, 200, 200), Wood = new(105, 85, 65);

    private static PixelBuffer Filled(int width, int height, Rgb color)
    {
        var image = new PixelBuffer(width, height);
        Rect(image, 0, 0, width, height, color);
        return image;
    }

    private static void Rect(PixelBuffer image, int x0, int y0, int x1, int y1, Rgb color)
    {
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int o = (y * image.Width + x) * 4;
                image.Data[o] = color.B; image.Data[o + 1] = color.G; image.Data[o + 2] = color.R; image.Data[o + 3] = 255;
            }
        }
    }

    private static Rgb At(PixelBuffer image, int x, int y)
    {
        int o = (y * image.Width + x) * 4;
        return new Rgb(image.Data[o + 2], image.Data[o + 1], image.Data[o]);
    }

    private static readonly PaintArea Square = new() { Name = "Deck", Points = [0.25, 0.25, 0.75, 0.25, 0.75, 0.75, 0.25, 0.75], Fill = FillKind.Color, Tint = new Rgb(10, 200, 10) };

    [Fact]
    public void An_outline_knows_what_is_inside()
    {
        Assert.True(Square.Contains(0.5, 0.5));
        Assert.False(Square.Contains(0.1, 0.5));
        Assert.False(Square.Contains(0.5, 0.9));
        var mask = PaintRegions.PolygonMask(Square.Points, 200, 100);
        Assert.Equal(1f, mask[50 * 200 + 100]);
        Assert.Equal(0f, mask[50 * 200 + 20]);
        Assert.Equal(0f, mask[10 * 200 + 100]);
        var clip = PaintRegions.AreaClip(Square, 200, 100);
        Assert.Equal(1, clip.Coverage(0.5, 0.5), 3);
        Assert.Equal(0, clip.Coverage(0.1, 0.5), 3);
    }

    [Fact]
    public void An_outlined_area_is_filled_whatever_its_colours_are()
    {
        var texture = Filled(200, 100, Grey);
        Rect(texture, 90, 40, 110, 60, Wood);
        var recipe = new SkinRecipe { Opacity = 0, Areas = [Square] };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1);
        Assert.Equal(Grey, At(result, 20, 50));
        // The fill follows the shading of the source: the grey is a little above the mean of the area, the patch below.
        var filled = At(result, 70, 50);
        Assert.InRange(filled.G, 196, 210);
        Assert.InRange(filled.R, 8, 12);
        Assert.True(At(result, 100, 50).G < 190);

        recipe.Areas = [Square with { Paint = false }];
        Assert.Equal(Wood, At(SkinRenderer.Render(recipe, 200, 100, texture, 1), 100, 50));
    }

    private static PixelBuffer Quarters()
    {
        // Four plain quarters: red, green above blue, yellow.
        var image = new PixelBuffer(40, 40);
        Rect(image, 0, 0, 20, 20, new Rgb(250, 0, 0));
        Rect(image, 20, 0, 40, 20, new Rgb(0, 250, 0));
        Rect(image, 0, 20, 20, 40, new Rgb(0, 0, 250));
        Rect(image, 20, 20, 40, 40, new Rgb(250, 250, 0));
        return image;
    }

    [Fact]
    public void A_rectangle_added_by_hand_keeps_its_corners_in_order_and_inside_the_texture()
    {
        var area = PaintArea.Rectangle(0.75, 0.5, -0.5, 0.9);
        Assert.Equal([0.25, 0.5, 0.75, 0.5, 0.75, 1, 0.25, 1], area.Points);
        Assert.True(area.Custom);
        Assert.False(area.Paint);
        var (x, y, width, height) = area.Bounds();
        Assert.Equal((0.25, 0.5, 0.5, 0.5), (x, y, width, height));
        Assert.False(area.CoversAll());
        Assert.True(PaintArea.Whole().CoversAll());
        Assert.False(Square.CoversAll());
        Assert.Equal((0, 0, 0, 0), new PaintArea().Bounds());
    }

    [Fact]
    public void An_area_added_by_hand_has_hard_edges()
    {
        var area = PaintArea.Rectangle(0.25, 0.25, 0.5, 0.5);
        var hard = PaintRegions.PolygonMask(area.Points, 200, 100, soft: false);
        Assert.Equal(1f, hard[25 * 200 + 50]);
        Assert.Equal(0f, hard[25 * 200 + 49]);
        Assert.Equal(0f, hard[24 * 200 + 50]);
        Assert.Equal(1f, hard[74 * 200 + 149]);
        Assert.Equal(0f, hard[75 * 200 + 149]);
        Assert.Equal(0f, hard[74 * 200 + 150]);
        Assert.All(PaintRegions.PolygonMask(PaintArea.Whole().Points, 64, 32, soft: false), value => Assert.Equal(1f, value));
    }

    [Fact]
    public void A_fitted_image_is_drawn_once_over_the_rectangle_and_replaces_the_texture()
    {
        var texture = Filled(200, 100, Grey);
        Rect(texture, 90, 40, 110, 60, Wood);
        var image = Quarters();
        var recipe = new SkinRecipe
        {
            Opacity = 0, Images = [new PatternImage("art.png", 1)],
            Areas = [PaintArea.Rectangle(0.25, 0.25, 0.5, 0.5) with { Paint = true, Fill = FillKind.Image, Image = 0 }],
        };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => image);
        // The rectangle covers 50 to 150 across and 25 to 75 down: one quarter of the image in each quarter of it.
        Assert.Equal(new Rgb(250, 0, 0), At(result, 60, 30));
        Assert.Equal(new Rgb(0, 250, 0), At(result, 140, 30));
        Assert.Equal(new Rgb(0, 0, 250), At(result, 60, 70));
        Assert.Equal(new Rgb(250, 250, 0), At(result, 140, 70));
        // Flat: the patch of the source does not show through. The edge is hard.
        Assert.Equal(new Rgb(250, 0, 0), At(result, 95, 45));
        Assert.Equal(new Rgb(250, 0, 0), At(result, 50, 25));
        Assert.Equal(Grey, At(result, 49, 25));
        Assert.Equal(Grey, At(result, 50, 24));
        Assert.Equal(new Rgb(250, 250, 0), At(result, 149, 74));
        Assert.Equal(Grey, At(result, 150, 74));

        // Without the image, the area stays as it is.
        Assert.Equal(Wood, At(SkinRenderer.Render(recipe, 200, 100, texture, 1), 100, 50));
    }

    [Fact]
    public void A_fitted_image_over_the_whole_texture_replaces_every_pixel()
    {
        var texture = Filled(80, 40, Grey);
        var image = Quarters();
        var recipe = new SkinRecipe
        {
            Images = [new PatternImage("sheet.png", 1)],
            Areas = [PaintArea.Whole() with { Paint = true, Fill = FillKind.Image, Image = 0 }],
        };
        var result = SkinRenderer.Render(recipe, 80, 40, texture, 1, fillImage: _ => image);
        var expected = image.Resize(80, 40);
        Assert.Equal(expected.Data, result.Data);
    }

    [Fact]
    public void A_fitted_image_leaves_the_texture_where_it_is_transparent()
    {
        var texture = Filled(100, 100, Grey);
        var image = new PixelBuffer(10, 10);
        // Left half opaque blue, right half transparent white.
        for (int y = 0; y < 10; y++)
        {
            for (int x = 0; x < 10; x++)
            {
                int o = (y * 10 + x) * 4;
                bool left = x < 5;
                image.Data[o] = (byte)(left ? 250 : 255); image.Data[o + 1] = (byte)(left ? 0 : 255);
                image.Data[o + 2] = (byte)(left ? 0 : 255); image.Data[o + 3] = (byte)(left ? 255 : 0);
            }
        }
        var recipe = new SkinRecipe
        {
            Opacity = 0, Images = [new PatternImage("mark.png", 1)],
            Areas = [PaintArea.Whole() with { Paint = true, Fill = FillKind.Image, Image = 0 }],
        };
        var result = SkinRenderer.Render(recipe, 100, 100, texture, 1, fillImage: _ => image);
        Assert.Equal(new Rgb(0, 0, 250), At(result, 20, 50));
        Assert.Equal(Grey, At(result, 80, 50));
        // The blended edge carries no white from the transparent half.
        var edge = At(result, 50, 50);
        Assert.True(edge.R <= Grey.R && edge.G <= Grey.G, $"edge {edge}");
    }

    [Fact]
    public void An_area_added_by_hand_can_repeat_the_image_and_keep_the_panel_lines()
    {
        var texture = Filled(200, 100, Grey);
        Rect(texture, 90, 40, 110, 60, new Rgb(60, 60, 60));
        var tile = Filled(8, 8, new Rgb(20, 90, 160));
        var area = PaintArea.Rectangle(0.25, 0.25, 0.5, 0.5) with { Paint = true, Fill = FillKind.Image, Image = 0, Fit = false, Flat = false };
        var recipe = new SkinRecipe { Opacity = 0, Images = [new PatternImage("tile.png", 1)], Areas = [area] };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => tile);
        var plain = At(result, 60, 30);
        var patch = At(result, 100, 50);
        Assert.InRange(plain.B, 140, 200);
        Assert.True(patch.B < plain.B - 20, $"patch {patch} plain {plain}");
        Assert.Equal(Grey, At(result, 49, 30));

        // Flat: the dark patch is gone.
        recipe.Areas = [area with { Flat = true }];
        result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => tile);
        Assert.Equal(new Rgb(20, 90, 160), At(result, 100, 50));
        Assert.Equal(new Rgb(20, 90, 160), At(result, 60, 30));

        // A single colour, flat.
        recipe.Areas = [area with { Flat = true, Fill = FillKind.Color, Tint = new Rgb(200, 30, 30) }];
        Assert.Equal(new Rgb(200, 30, 30), At(SkinRenderer.Render(recipe, 200, 100, texture, 1), 100, 50));
    }

    [Fact]
    public void An_image_that_keeps_its_proportions_sits_in_the_middle_of_its_area()
    {
        var texture = Filled(200, 100, Grey);
        var blue = new Rgb(0, 0, 250);
        var image = Filled(10, 10, blue);
        // The area is 160 by 60 pixels at 20, 20: the square image becomes 60 by 60 at 70, 20.
        var area = PaintArea.Rectangle(0.1, 0.2, 0.8, 0.6) with { Paint = true, Fill = FillKind.Image, Image = 0, KeepShape = true };
        var recipe = new SkinRecipe { Opacity = 0, Images = [new PatternImage("mark.png", 1)], Areas = [area] };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => image);
        Assert.Equal(blue, At(result, 100, 50));
        Assert.Equal(blue, At(result, 71, 21));
        Assert.Equal(blue, At(result, 128, 78));
        Assert.Equal(Grey, At(result, 68, 50));
        Assert.Equal(Grey, At(result, 132, 50));
        Assert.Equal(Grey, At(result, 100, 18));

        // Stretched, the image covers the whole area.
        recipe.Areas = [area with { KeepShape = false }];
        result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => image);
        Assert.Equal(blue, At(result, 22, 50));
        Assert.Equal(blue, At(result, 178, 50));

        // In an area higher than wide the image takes the width: 40 by 40 at 80, 30.
        recipe.Areas = [PaintArea.Rectangle(0.4, 0, 0.2, 1) with { Paint = true, Fill = FillKind.Image, Image = 0, KeepShape = true }];
        result = SkinRenderer.Render(recipe, 200, 100, texture, 1, fillImage: _ => image);
        Assert.Equal(blue, At(result, 100, 50));
        Assert.Equal(blue, At(result, 81, 31));
        Assert.Equal(Grey, At(result, 100, 28));
        Assert.Equal(Grey, At(result, 100, 72));

        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.True(loaded.Areas[0].KeepShape && loaded.Areas[0].Fit);
    }

    [Theory]
    [InlineData(100, 50, 40, 40, 40, 20)]
    [InlineData(50, 100, 40, 40, 20, 40)]
    [InlineData(10, 10, 160, 60, 60, 60)]
    [InlineData(1000, 1, 10, 10, 10, 1)]
    [InlineData(0, 0, 8, 6, 8, 6)]
    public void InnerSize_KeepsTheProportionsInsideTheBox(int imageWidth, int imageHeight, int boxWidth, int boxHeight, int width, int height)
    {
        Assert.Equal((width, height), SkinRenderer.InnerSize(imageWidth, imageHeight, boxWidth, boxHeight));
    }

    [Fact]
    public void A_later_area_is_drawn_over_an_earlier_one_and_areas_survive_saving()
    {
        var texture = Filled(100, 100, Grey);
        var recipe = new SkinRecipe
        {
            Opacity = 0, BaseTexturePath = "hull_a.dds",
            Areas =
            [
                PaintArea.Whole() with { Paint = true, Fill = FillKind.Color, Tint = new Rgb(10, 20, 30) },
                PaintArea.Rectangle(0.5, 0, 0.5, 1) with { Paint = true, Fill = FillKind.Color, Tint = new Rgb(200, 210, 220) },
            ],
        };
        var result = SkinRenderer.Render(recipe, 100, 100, texture, 1);
        Assert.Equal(new Rgb(10, 20, 30), At(result, 25, 50));
        Assert.Equal(new Rgb(200, 210, 220), At(result, 75, 50));

        var loaded = SkinRecipe.FromJson(recipe.ToJson());
        Assert.Equal(2, loaded.Areas.Length);
        Assert.True(loaded.Areas[1].Custom && loaded.Areas[1].Fit && loaded.Areas[1].Flat);
        Assert.Equal(recipe.Areas[1].Points, loaded.Areas[1].Points);
        Assert.Equal(result.Data, SkinRenderer.Render(loaded, 100, 100, texture, 1).Data);
    }

    [Fact]
    public void An_area_added_by_hand_does_not_hold_a_stamp_inside_it()
    {
        var texture = Filled(200, 100, Grey);
        var stamp = Filled(40, 40, new Rgb(0, 0, 250));
        var recipe = new SkinRecipe
        {
            Opacity = 0, Areas = [PaintArea.Rectangle(0.25, 0.25, 0.5, 0.5)],
            Stamps = [new SkinStamp("s", 0.3, 0.5, 0.4)],
        };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1, stampImage: _ => stamp);
        Assert.Equal(new Rgb(0, 0, 250), At(result, 62, 50));
        Assert.Equal(new Rgb(0, 0, 250), At(result, 44, 50));
    }

    [Fact]
    public void A_stamp_stays_inside_the_outlined_area_without_a_model()
    {
        var texture = Filled(200, 100, Grey);
        var stamp = Filled(40, 40, new Rgb(0, 0, 250));
        var recipe = new SkinRecipe
        {
            Opacity = 0, Areas = [Square with { Paint = false }],
            Stamps = [new SkinStamp("s", 0.3, 0.5, 0.4)],
        };
        var result = SkinRenderer.Render(recipe, 200, 100, texture, 1, stampImage: _ => stamp);
        Assert.Equal(new Rgb(0, 0, 250), At(result, 62, 50));
        Assert.Equal(Grey, At(result, 44, 50));

        recipe.Stamps = [recipe.Stamps[0] with { AcrossParts = true }];
        Assert.Equal(new Rgb(0, 0, 250), At(SkinRenderer.Render(recipe, 200, 100, texture, 1, stampImage: _ => stamp), 44, 50));
    }

    [Fact]
    public void Marking_stripes_are_covered_and_a_striped_area_shows_no_ghost_of_them()
    {
        // Red and white stripes across the middle of a grey sheet, 4096 pixels wide so the radii are as in the game.
        var texture = Filled(512, 256, Grey);
        for (int x = 128; x < 384; x += 32)
        {
            Rect(texture, x, 64, x + 16, 192, Red);
            Rect(texture, x + 16, 64, x + 32, 192, White);
        }
        var tile = Filled(8, 8, new Rgb(20, 90, 160));
        var recipe = new SkinRecipe
        {
            Opacity = 0, CoverStripes = true, StripeImage = 0, Images = [new PatternImage("deck.png", 1)],
            Regions = [new(Grey, false), new(Red, false), new(White, false)],
        };
        var mask = PaintRegions.StripeMask(texture, recipe.Regions);
        Assert.Equal(1f, mask[128 * 512 + 200]);
        Assert.Equal(1f, mask[128 * 512 + 216]);
        Assert.Equal(0f, mask[128 * 512 + 40]);
        Assert.Equal(0f, mask[20 * 512 + 200]);

        var result = SkinRenderer.Render(recipe, 512, 256, texture, 1, fillImage: _ => tile);
        Assert.Equal(new Rgb(20, 90, 160), At(result, 200, 128));
        Assert.Equal(new Rgb(20, 90, 160), At(result, 216, 128));
        Assert.Equal(Grey, At(result, 40, 128));

        // Without the stripe image nothing is covered.
        Assert.Equal(Red, At(SkinRenderer.Render(recipe, 512, 256, texture, 1, fillImage: _ => null), 200, 128));
        recipe.CoverStripes = false;
        Assert.Equal(Red, At(SkinRenderer.Render(recipe, 512, 256, texture, 1, fillImage: _ => tile), 200, 128));
    }

    [Fact]
    public void White_far_from_red_is_not_a_stripe()
    {
        var texture = Filled(512, 256, Grey);
        Rect(texture, 40, 40, 80, 80, White);
        var mask = PaintRegions.StripeMask(texture, []);
        Assert.Equal(0f, mask[60 * 512 + 60]);
    }
}

public class ShipProfileTests
{
    [Fact]
    public void A_texture_name_finds_its_profile()
    {
        var hull = ShipProfiles.ForTexture(Path.Combine("x", "ISB007_Lepanto_1945_a.dd0"));
        Assert.NotNull(hull);
        Assert.Equal("Lepanto", hull.Value.Ship.Name);
        Assert.Equal("Hull", hull.Value.Sheet.Label);
        Assert.Equal("Main guns", ShipProfiles.ForTexture("igm068_381mm_50_quad_otto_a.DDS")!.Value.Sheet.Label);
        // A second download of the same file.
        Assert.Equal("Superstructure and decks", ShipProfiles.ForTexture("ISB007_Lepanto_1945_DeckHouse_a_1.dd0")!.Value.Sheet.Label);
        Assert.Null(ShipProfiles.ForTexture("ISB007_Lepanto_1945_n.dd0"));
        Assert.Null(ShipProfiles.ForTexture("ASB001_Other_a.dd0"));
        Assert.Null(ShipProfiles.ForTexture(null));
    }

    [Fact]
    public void A_sheet_of_the_profile_points_its_fills_at_the_pattern_images_of_the_recipe()
    {
        var recipe = new SkinRecipe { Images = [new PatternImage("mine.png", 1, Name: null)] };
        var (ship, profile) = ShipProfiles.ForTexture("ISB007_Lepanto_1945_DeckHouse_a.dd0")!.Value;
        var sheet = ship.CreateSheet(recipe, profile, Path.Combine("content", "gameplay", "italy", "ship", "battleship", "textures", "ISB007_Lepanto_1945_DeckHouse_a.dd0"));
        Assert.Equal(5, recipe.Images.Length);
        Assert.Equal("mine.png", recipe.Images[0].Path);
        Assert.Equal(["Hull pattern", "Deck pattern", "Superstructure pattern", "Gun pattern"], recipe.Images.Skip(1).Select(i => i.Name));
        Assert.Equal(0.45, recipe.Images[3].Mix);
        Assert.True(sheet.RegionMask);
        Assert.Equal("content/gameplay/italy/ship/battleship/textures/ISB007_Lepanto_1945_DeckHouse_a.dds", sheet.TargetPath);
        // Walls take the superstructure pattern, the decks the deck pattern: slots 3 and 2 of this recipe.
        Assert.All(sheet.Regions.Where(r => r.Label == "Walls"), r => Assert.Equal((FillKind.Image, 3), (r.Fill, r.Image)));
        Assert.All(sheet.Areas, a => Assert.Equal(2, a.Image));
        Assert.Equal(2, sheet.StripeImage);
        Assert.True(sheet.CoverStripes);
        Assert.True(sheet.Areas[0].Striped);
        Assert.True(sheet.Areas[0].Contains(1750 / 4096.0, 2130 / 4096.0));

        // A second sheet reuses the slots.
        ship.CreateSheet(recipe, ship.Sheets[0], "ISB007_Lepanto_1945_a.dd0");
        Assert.Equal(5, recipe.Images.Length);
    }

    [Fact]
    public void The_default_placements_are_those_of_the_original_tool()
    {
        var hull = ShipProfiles.Lepanto.Sheets[0];
        Assert.Equal("character", hull.StampFile);
        Assert.Equal(6, hull.Stamps.Length);
        var first = hull.Stamps[0].ToStamp("c.png");
        Assert.Equal((1200 / 4096.0, 3799 / 4096.0, 290 / 4096.0, false, 0.0), (first.X, first.Y, first.Size, first.Flip, first.Rotation));
        Assert.Equal("Port bow", first.Name);
        Assert.True(hull.Stamps[2].Flip);
        var deck = ShipProfiles.Lepanto.Sheets[1].Stamps.Single().ToStamp("d.png");
        Assert.Equal((1750 / 4096.0, 2130 / 4096.0, 640 / 4096.0, true, 180.0), (deck.X, deck.Y, deck.Size, deck.Flip, deck.Rotation));
        // Presets: midships strips sit further aft, at 88% of the strip height.
        var mid = hull.Presets.Single(p => p.Name == "Port midships");
        Assert.Equal(2600 / 4096.0, mid.X);
        Assert.Equal((2520 + 2739) / 2.0 / 4096, mid.Y, 9);
        Assert.Equal((2739 - 2520) * 0.88 / 4096, mid.Size, 9);
        Assert.Equal(4, ShipProfiles.Lepanto.Sheets[1].Presets.Length);
    }

    [Fact]
    public void Colours_are_taken_from_the_pattern_images()
    {
        // Mostly pink with a dark plum part: the accent is the pink, the darkest the plum.
        var hull = new PixelBuffer(48, 48);
        for (int i = 0; i < 48 * 48; i++)
        {
            bool dark = i % 48 < 12;
            hull.Data[i * 4] = (byte)(dark ? 60 : 150); hull.Data[i * 4 + 1] = (byte)(dark ? 30 : 90); hull.Data[i * 4 + 2] = (byte)(dark ? 70 : 230); hull.Data[i * 4 + 3] = 255;
        }
        var palette = PatternColors.Palette(hull);
        Assert.Equal(1, palette.Sum(c => c.Share), 6);
        Assert.Equal(new Rgb(230, 90, 150), PatternColors.Accent(palette));
        Assert.Equal(new Rgb(70, 30, 60), PatternColors.Darkest(palette));
        Assert.Equal(40, 0.299 * PatternColors.FitLuma(new Rgb(70, 30, 60), 40).R + 0.587 * PatternColors.FitLuma(new Rgb(70, 30, 60), 40).G + 0.114 * PatternColors.FitLuma(new Rgb(70, 30, 60), 40).B, 0);
        Assert.Equal(2, PatternColors.Swatches([hull, hull]).Count);

        var recipe = new SkinRecipe();
        ShipProfiles.Lepanto.EnsureImages(recipe);
        recipe.Images = recipe.Images.Select((image, i) => i == 0 ? image with { Path = "hull.png" } : image).ToArray();
        var colours = ShipProfiles.Lepanto.MatchColors(recipe, path => path == "hull.png" ? hull : null);
        Assert.Equal(3, colours.Count);
        Assert.Equal(PatternColors.FitLuma(new Rgb(230, 90, 150), 45), colours["Waterline band"]);
        Assert.Equal(PatternColors.FitLuma(new Rgb(70, 30, 60), 40), colours["Dark patches"]);
        // No superstructure pattern: its dark areas fall back to the hull pattern.
        Assert.Equal(colours["Dark patches"], colours["Dark areas"]);
        Assert.Empty(ShipProfiles.Lepanto.MatchColors(recipe, _ => null));
    }
}

public class SkinFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wos-files-" + Guid.NewGuid().ToString("N"));

    public SkinFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("ISB007_Lepanto_1945_a.dd0", SkinFileKind.Texture)]
    [InlineData("ISB007_Lepanto_1945_a_1.dd0", SkinFileKind.Texture)]
    [InlineData("IGS014_152mm55_barrels_3_M1936_a.DDS", SkinFileKind.Texture)]
    [InlineData("ISB007_Lepanto_1945_DeckHouse_a.png", SkinFileKind.Texture)]
    [InlineData("ISB007_Lepanto_1945_n.png", SkinFileKind.OtherMap)]
    [InlineData("dragon_n.png", SkinFileKind.Stamp)]
    [InlineData("ISB007_Lepanto_1945_n.dd0", SkinFileKind.OtherMap)]
    [InlineData("ISB007_Lepanto_1945_DeckHouse_mg.dds", SkinFileKind.OtherMap)]
    [InlineData("IGM068_381mm_50_quad_OTTO_ao.dds", SkinFileKind.OtherMap)]
    [InlineData("Lepanto.glb", SkinFileKind.Model)]
    [InlineData("hull.obj", SkinFileKind.Model)]
    [InlineData("hull_pattern.png", SkinFileKind.Pattern)]
    [InlineData("Deck_Pattern (2).JPG", SkinFileKind.Pattern)]
    [InlineData("character.png", SkinFileKind.Stamp)]
    [InlineData("emblem.jpeg", SkinFileKind.Stamp)]
    [InlineData("originals.zip", SkinFileKind.Archive)]
    [InlineData("My skin.wosskin", SkinFileKind.Skin)]
    [InlineData("notes.txt", SkinFileKind.Unknown)]
    [InlineData("ISB007_Lepanto_1945_DeckHouse.mfm", SkinFileKind.Unknown)]
    public void Files_are_sorted_by_name(string name, SkinFileKind kind) => Assert.Equal(kind, SkinFiles.Classify(Path.Combine("some folder", name)));

    [Fact]
    public void Browser_suffixes_are_dropped()
    {
        Assert.Equal("hull_pattern.png", SkinFiles.Normalize("hull_pattern (3).png"));
        Assert.Equal("ISB007_Lepanto_1945_a.dd0", SkinFiles.Normalize("ISB007_Lepanto_1945_a_2.dd0"));
        Assert.Equal("a (1) b.png", SkinFiles.Normalize("a (1) b.png"));
    }

    [Fact]
    public void A_pattern_file_goes_to_the_slot_its_name_says()
    {
        var recipe = new SkinRecipe();
        ShipProfiles.Lepanto.EnsureImages(recipe);
        Assert.Equal(0, SkinFiles.PatternSlot(recipe.Images, "hull_pattern.png"));
        Assert.Equal(1, SkinFiles.PatternSlot(recipe.Images, "Deck_Pattern (1).png"));
        Assert.Equal(2, SkinFiles.PatternSlot(recipe.Images, "super_pattern_v2.jpg"));
        Assert.Equal(3, SkinFiles.PatternSlot(recipe.Images, "gun-pattern.png"));
        Assert.Equal(-1, SkinFiles.PatternSlot(recipe.Images, "floral_pattern.png"));
        Assert.Equal(-1, SkinFiles.PatternSlot(recipe.Images, "pattern.png"));
        Assert.Equal("floral", SkinFiles.PatternRole("floral_pattern.png"));
    }

    [Fact]
    public void A_coloured_test_grid_is_told_from_ship_paint()
    {
        var grid = new PixelBuffer(256, 256);
        var paint = new PixelBuffer(256, 256);
        for (int i = 0; i < 256 * 256; i++)
        {
            int x = i % 256, y = i / 256;
            grid.Data[i * 4] = (byte)((x / 32) % 2 * 255); grid.Data[i * 4 + 1] = (byte)((y / 32) % 2 * 255); grid.Data[i * 4 + 2] = (byte)(((x + y) / 32) % 2 * 255); grid.Data[i * 4 + 3] = 255;
            paint.Data[i * 4] = 148; paint.Data[i * 4 + 1] = 136; paint.Data[i * 4 + 2] = 112; paint.Data[i * 4 + 3] = 255;
        }
        Assert.True(SkinFiles.LooksLikeTestGrid(grid));
        Assert.False(SkinFiles.LooksLikeTestGrid(paint));
    }

    [Theory]
    [InlineData("ASB017_Montana_camo_01.dds", "ASB017_Montana_a")]
    [InlineData(@"C:\unpacked\content\gameplay\common\camouflage\textures\ASB017_Montana_Deckhouse_camo_01.dd0", "ASB017_Montana_Deckhouse_a")]
    [InlineData("agm034_16in50_mk7_CAMO_12 (1).dds", "agm034_16in50_mk7_a")]
    [InlineData("ASB017_Montana_a.dds", null)]
    [InlineData("ASB042_Montana_Skin_Hull_a.dds", null)]
    [InlineData("ASB017_Montana_camo_01.png", null)]
    [InlineData("camo_pattern.png", null)]
    public void The_mask_of_a_camouflage_names_the_colour_texture_to_use_instead(string file, string? expected)
    {
        Assert.Equal(expected, SkinFiles.CamouflageMaskOf(file.Replace('\\', Path.DirectorySeparatorChar)));
    }

    [Fact]
    public void A_zip_gives_its_usable_files_and_prefers_copies_outside_res_mods()
    {
        string zipPath = Path.Combine(_root, "pack.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }

            Add("bin/123/res_mods/content/ship/ISB007_Lepanto_1945_a.dd0", "modded");
            Add("unpacked/content/ship/ISB007_Lepanto_1945_a.dd0", "original");
            Add("unpacked/content/ship/ISB007_Lepanto_1945_n.dd0", "normal map");
            Add("res_mods/only/IGS034_90mm50_barrels_2_M1939_a.dds", "only copy");
            Add("__MACOSX/unpacked/._hull_pattern.png", "resource fork");
            Add("art/hull_pattern (1).png", "pattern");
            Add("art/character.png", "stamp");
            Add("../outside/Lepanto.glb", "model");
            Add("readme.txt", "text");
            Add("nested/more.zip", "zip");
        }

        string folder = Path.Combine(_root, "out");
        var files = SkinFiles.ExtractArchive(zipPath, folder);
        Assert.Equal(["character.png", "hull_pattern.png", "IGS034_90mm50_barrels_2_M1939_a.dds", "ISB007_Lepanto_1945_a.dd0", "Lepanto.glb"],
            files.Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(files, file => Assert.Equal(Path.GetFullPath(folder), Path.GetDirectoryName(file)));
        Assert.Equal("original", File.ReadAllText(Path.Combine(folder, "ISB007_Lepanto_1945_a.dd0")));
        Assert.Equal("only copy", File.ReadAllText(Path.Combine(folder, "IGS034_90mm50_barrels_2_M1939_a.dds")));
        Assert.False(File.Exists(Path.Combine(_root, "outside", "Lepanto.glb")));
    }

    [Fact]
    public void A_model_texture_is_found_for_a_texture_file()
    {
        string[] keys = ["ISB007_Lepanto_1945_DeckHouse", "ISB007_Lepanto_1945", "IGM068_381mm_50_quad_OTTO_skinned", "IM026_Reels"];
        Assert.Equal("ISB007_Lepanto_1945", ModelCatalog.TextureKey(keys, Path.Combine("t", "ISB007_Lepanto_1945_a.dd0")));
        Assert.Equal("ISB007_Lepanto_1945_DeckHouse", ModelCatalog.TextureKey(keys, "isb007_lepanto_1945_deckhouse_a_1.dds"));
        Assert.Equal("IGM068_381mm_50_quad_OTTO_skinned", ModelCatalog.TextureKey(keys, "IGM068_381mm_50_quad_OTTO_a.dd0"));
        Assert.Null(ModelCatalog.TextureKey(keys, "IGS014_152mm55_barrels_3_M1936_a.dds"));
        Assert.Null(ModelCatalog.TextureKey(keys, null));
    }
}

public class EditHistoryTests
{
    [Fact]
    public void Undo_and_redo_walk_the_stored_states()
    {
        var history = new EditHistory<string>();
        Assert.False(history.CanUndo);
        Assert.False(history.TryUndo("a", out _));

        history.Record("a");
        history.Record("b");
        Assert.True(history.TryUndo("c", out string state));
        Assert.Equal("b", state);
        Assert.True(history.TryUndo("b", out state));
        Assert.Equal("a", state);
        Assert.False(history.CanUndo);
        Assert.True(history.TryRedo("a", out state));
        Assert.Equal("b", state);
        Assert.True(history.TryRedo("b", out state));
        Assert.Equal("c", state);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void A_new_change_drops_the_states_kept_for_redo()
    {
        var history = new EditHistory<int>();
        history.Record(1);
        Assert.True(history.TryUndo(2, out _));
        Assert.True(history.CanRedo);
        history.Record(1);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Changes_of_one_group_are_one_step()
    {
        var history = new EditHistory<int>();
        history.Record(1, "drag1");
        history.Record(2, "drag1");
        history.Record(3, "drag1");
        Assert.True(history.TryUndo(4, out int state));
        Assert.Equal(1, state);
        Assert.False(history.CanUndo);

        // A pause longer than the window, another group, or a sealed group starts a new step.
        history.Clear();
        history.Record(1, "edit0", now: 0, window: 800);
        history.Record(2, "edit0", now: 500, window: 800);
        history.Record(3, "edit0", now: 2000, window: 800);
        history.Record(4, "edit1", now: 2100, window: 800);
        history.Seal();
        history.Record(5, "edit1", now: 2200, window: 800);
        int steps = 0;
        var seen = new List<int>();
        while (history.TryUndo(0, out state)) { steps++; seen.Add(state); }
        Assert.Equal(4, steps);
        Assert.Equal([5, 4, 3, 1], seen);
    }

    [Fact]
    public void The_oldest_states_are_dropped_past_the_limit()
    {
        var history = new EditHistory<int>(limit: 3);
        for (int i = 0; i < 5; i++) history.Record(i);
        var seen = new List<int>();
        while (history.TryUndo(9, out int state)) seen.Add(state);
        Assert.Equal([4, 3, 2], seen);
        Assert.True(history.TryPeekRedo(out int next));
        Assert.Equal(9, next);
    }
}

public class MeshColorsTests
{
    private static double HueOf(Rgb color)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B)), spread = max - Math.Min(color.R, Math.Min(color.G, color.B));
        Assert.True(spread > 0, $"{color} has no hue");
        double sector = max == color.R ? (color.G - color.B) / (double)spread
            : max == color.G ? (color.B - color.R) / (double)spread + 2
            : (color.R - color.G) / (double)spread + 4;
        return (sector * 60 + 360) % 360;
    }

    private static double HueDistance(double a, double b)
    {
        double apart = Math.Abs(a - b) % 360;
        return Math.Min(apart, 360 - apart);
    }

    [Fact]
    public void ForIndex_GivesTheSameColourEachTime()
    {
        for (int i = 0; i < 200; i++) Assert.Equal(MeshColors.ForIndex(i), MeshColors.ForIndex(i));
        Assert.Equal(20, MeshColors.HueOf(0), 6);
        Assert.Equal(20, HueOf(MeshColors.ForIndex(0)), 0);
    }

    [Fact]
    public void ForIndex_GivesTheHueItReports()
    {
        for (int i = 0; i < 500; i++)
            Assert.True(HueDistance(HueOf(MeshColors.ForIndex(i)), MeshColors.HueOf(i)) < 1.5, $"mesh {i}: {MeshColors.ForIndex(i)}");
    }

    [Fact]
    public void ForIndex_SeparatesNeighboursInTheList()
    {
        for (int i = 0; i < 2000; i++)
        {
            Assert.True(HueDistance(MeshColors.HueOf(i), MeshColors.HueOf(i + 1)) >= 60, $"meshes {i} and {i + 1}");
            Assert.NotEqual(MeshColors.ForIndex(i), MeshColors.ForIndex(i + 1));
        }
    }

    [Fact]
    public void ForIndex_GivesTheFirstMeshesColoursOfTheirOwn()
    {
        var colors = Enumerable.Range(0, 64).Select(MeshColors.ForIndex).ToList();
        Assert.Equal(64, colors.Distinct().Count());
        // No two of the first twelve are close enough to be taken for one another.
        for (int a = 0; a < 12; a++)
        {
            for (int b = a + 1; b < 12; b++)
            {
                int distance = Math.Abs(colors[a].R - colors[b].R) + Math.Abs(colors[a].G - colors[b].G) + Math.Abs(colors[a].B - colors[b].B);
                Assert.True(distance >= 60, $"meshes {a} and {b}: {colors[a]} and {colors[b]}");
            }
        }
    }

    [Fact]
    public void ForIndex_LeavesTheTintOfTheSelectedMeshFree()
    {
        for (int i = 0; i < 5000; i++)
        {
            double hue = HueOf(MeshColors.ForIndex(i));
            Assert.False(hue > MeshColors.ReservedHueStart + 1 && hue < MeshColors.ReservedHueEnd - 1, $"mesh {i} has hue {hue:0}");
        }
    }

    [Fact]
    public void ForIndex_TakesAnyIndex()
    {
        foreach (int index in new[] { -1, int.MinValue, int.MaxValue })
        {
            var color = MeshColors.ForIndex(index);
            Assert.Equal(color, MeshColors.ForIndex(index));
            Assert.InRange(MeshColors.HueOf(index), 0, 360);
        }
    }
}

public class MeshCleanupTests
{
    // One triangle three times: a hull with a textured and a plain primitive, and the hull at a lower level of detail.
    private const string ShipJson = """
        {
          "asset": { "version": "2.0" },
          "scene": 0,
          "scenes": [ { "nodes": [0] } ],
          "nodes": [ { "name": "Ship", "children": [1, 2] }, { "name": "Hull_LOD0", "mesh": 0 }, { "name": "Hull_LOD1", "mesh": 1 } ],
          "meshes": [
            { "name": "Hull_LOD0", "primitives": [
              { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 },
              { "attributes": { "POSITION": 0 }, "indices": 3, "material": 1 } ] },
            { "name": "Hull_LOD1", "primitives": [
              { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 } ] } ],
          "materials": [
            { "name": "Hull", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } },
            { "name": "Plain" } ],
          "textures": [ { "source": 0 } ],
          "images": [ { "name": "Ship_Hull_a", "bufferView": 4, "mimeType": "image/png" } ],
          "buffers": [ { "byteLength": 106 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 72, "byteLength": 24 }, { "buffer": 0, "byteOffset": 96, "byteLength": 6 },
            { "buffer": 0, "byteOffset": 102, "byteLength": 4 } ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5123, "count": 3, "type": "SCALAR" } ]
        }
        """;

    private static byte[] Ship(string? json = null) => GltfLoaderTests.BuildGlb(json ?? ShipJson, GltfLoaderTests.TriangleBin());

    private static ShipModel Load(byte[] file, Action? onImage = null) =>
        GltfLoader.Parse(file, _ => { onImage?.Invoke(); return new PixelBuffer(4, 2); });

    [Fact]
    public void Parse_keeps_the_name_the_node_path_and_the_place_of_every_part()
    {
        var model = Load(Ship());
        Assert.Equal(["Hull_LOD0", "Hull_LOD0", "Hull_LOD1"], model.Parts.Select(p => p.Name));
        Assert.Equal(["Ship/Hull_LOD0", "Ship/Hull_LOD0", "Ship/Hull_LOD1"], model.Parts.Select(p => p.NodePath));
        Assert.Equal([new MeshSource(1, 0, 0), new MeshSource(1, 0, 1), new MeshSource(2, 1, 0)], model.Parts.Select(p => p.Source!.Value));
        Assert.All(model.Parts, p => Assert.False(p.Hidden));

        // The armour model is loaded hidden and flagged in the list.
        var armoured = Load(Ship(ShipJson.Replace("{ \"name\": \"Plain\" }", "{ \"name\": \"armor_Belt\", \"alphaMode\": \"BLEND\" }")));
        Assert.Equal([false, true, false], armoured.Parts.Select(p => p.Hidden));
        var meshes = MeshCleanup.Describe(armoured);
        Assert.Equal([false, true, false], meshes.Select(m => m.Armor));
        Assert.Equal(["armour", "no texture", "LOD 0", "duplicate"], MeshCleanup.Flags(meshes[1]));
        Assert.Equal(["LOD 0", "overlaps"], MeshCleanup.Flags(meshes[0]));
    }

    [Theory]
    [InlineData("Hull_LOD1", 1)]
    [InlineData("lod 2/Turret", 2)]
    [InlineData("Mast.lod0", 0)]
    [InlineData("Explode3", null)]
    [InlineData("Hull", null)]
    public void LodOf_reads_the_level_of_detail_from_a_name(string name, int? expected) =>
        Assert.Equal(expected, MeshCleanup.LodOf(name));

    [Fact]
    public void Describe_lists_every_part_with_its_flags()
    {
        var meshes = MeshCleanup.Describe(Load(Ship()));
        Assert.Equal(3, meshes.Count);
        Assert.Equal(["1/0/Hull_LOD0", "1/1/Hull_LOD0", "2/0/Hull_LOD1"], meshes.Select(m => m.Key));
        Assert.Equal(["Hull", "Plain", "Hull"], meshes.Select(m => m.Material));
        Assert.All(meshes, m => Assert.Equal(1, m.Triangles));
        Assert.Equal([(4, 2), (0, 0), (4, 2)], meshes.Select(m => (m.TextureWidth, m.TextureHeight)));
        Assert.Equal([false, true, false], meshes.Select(m => m.NoTexture));
        Assert.Equal(new int?[] { 0, 0, 1 }, meshes.Select(m => m.Lod));
        // All three parts hold the same triangle in the same place.
        Assert.Equal(new int?[] { null, 0, 0 }, meshes.Select(m => m.DuplicateOf));
        Assert.All(meshes, m => Assert.True(m.Overlaps));

        Assert.Equal([2], MeshCleanup.LowerLods(meshes));
        Assert.Equal([1, 2], MeshCleanup.Duplicates(meshes));
        Assert.Equal([1], MeshCleanup.Untextured(meshes));
    }

    [Fact]
    public void Describe_tells_parts_in_other_places_apart()
    {
        // The second hull is moved away: same triangles, another place.
        var meshes = MeshCleanup.Describe(Load(Ship(ShipJson.Replace(
            "{ \"name\": \"Hull_LOD1\", \"mesh\": 1 }", "{ \"name\": \"Hull_LOD1\", \"mesh\": 1, \"translation\": [5, 0, 0] }"))));
        Assert.Equal(new int?[] { null, 0, null }, meshes.Select(m => m.DuplicateOf));
        Assert.Equal([true, true, false], meshes.Select(m => m.Overlaps));
        // An object with one level of detail keeps it.
        Assert.Equal([2], MeshCleanup.LowerLods(meshes));
        Assert.Empty(MeshCleanup.LowerLods(meshes.Where(m => m.Index == 2).ToList()));
    }

    [Fact]
    public void Describe_reads_only_the_vertices_a_part_uses()
    {
        // Two parts with the same vertex list, as in a file whose primitives share one accessor. Each uses its own triangle.
        var model = new ShipModel { HasAuthoredUvs = true };
        foreach (int first in new[] { 0, 3 })
        {
            var part = new MeshPart(SurfaceKind.Textured) { Name = $"Part at {first}" };
            foreach (float x in new[] { 0f, 10f })
            {
                part.AddVertex(x, 0, 0, 0, 0);
                part.AddVertex(x + 1, 0, 0, 1, 0);
                part.AddVertex(x, 1, 0, 0, 1);
            }
            part.Indices.AddRange([first, first + 1, first + 2]);
            model.Parts.Add(part);
        }
        model.ComputeBounds();
        var meshes = MeshCleanup.Describe(model);
        Assert.All(meshes, m => Assert.Null(m.DuplicateOf));
        Assert.All(meshes, m => Assert.False(m.Overlaps));
        Assert.Equal(["0//Part at 0", "1//Part at 3"], meshes.Select(m => m.Key));
    }

    [Fact]
    public void RemoveFromGlb_takes_out_primitives_and_what_only_they_used()
    {
        byte[] original = Ship();

        // The plain primitive: its material goes, the mesh and the other primitives stay.
        var cleaned = MeshCleanup.RemoveFromGlb(original, [new MeshSource(1, 0, 1)]);
        Assert.Equal((1, true), (cleaned.PrimitivesRemoved, cleaned.Compacted));
        var model = Load(cleaned.File);
        Assert.Equal(["Hull_LOD0", "Hull_LOD1"], model.Parts.Select(p => p.Name));
        Assert.Equal("Hull", Assert.Single(model.Materials).Name);
        Assert.Equal([0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f], model.Parts[0].Positions);
        Assert.Equal([0f, 0f, 1f, 0f, 0f, 1f], model.Parts[0].Uvs);
        Assert.Equal(0, cleaned.File.Length % 4);

        // A whole mesh: the node stays without it.
        model = Load(MeshCleanup.RemoveFromGlb(original, [new MeshSource(2, 1, 0)]).File);
        Assert.Equal(["Ship/Hull_LOD0", "Ship/Hull_LOD0"], model.Parts.Select(p => p.NodePath));

        // Every textured primitive: the image, the texture, the normals, and the texture coordinates go with them.
        cleaned = MeshCleanup.RemoveFromGlb(original, [new MeshSource(1, 0, 0), new MeshSource(2, 1, 0)]);
        int decoded = 0;
        model = Load(cleaned.File, () => decoded++);
        var plain = Assert.Single(model.Parts);
        Assert.Equal("Plain", plain.Material!.Name);
        Assert.Equal(0, decoded);
        Assert.Equal([0, 1, 2], plain.Indices);
        Assert.Equal([0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f], plain.Positions);
        string json = System.Text.Encoding.UTF8.GetString(cleaned.File, 20, BitConverter.ToInt32(cleaned.File, 12));
        Assert.DoesNotContain("\"images\"", json);
        Assert.DoesNotContain("\"textures\"", json);
        Assert.Contains("\"buffers\":[{\"byteLength\":42}]", json); // 36 bytes of positions and 6 of indices
        Assert.True(cleaned.File.Length < original.Length);
        Assert.Equal(cleaned.File.Length, BitConverter.ToInt32(cleaned.File, 8));

        Assert.Throws<InvalidOperationException>(() => MeshCleanup.RemoveFromGlb(original,
            [new MeshSource(1, 0, 0), new MeshSource(1, 0, 1), new MeshSource(2, 1, 0)]));
        Assert.Throws<InvalidDataException>(() => MeshCleanup.RemoveFromGlb(new byte[32], []));
    }

    [Fact]
    public void RemoveFromGlb_copies_a_mesh_that_two_nodes_show_differently()
    {
        // Both nodes show the first mesh. The plain primitive is removed from the second node only.
        byte[] shared = Ship(ShipJson.Replace("{ \"name\": \"Hull_LOD1\", \"mesh\": 1 }", "{ \"name\": \"Copy\", \"mesh\": 0 }"));
        Assert.Equal(4, Load(shared).Parts.Count);
        var model = Load(MeshCleanup.RemoveFromGlb(shared, [new MeshSource(2, 0, 1)]).File);
        Assert.Equal(["Ship/Hull_LOD0", "Ship/Hull_LOD0", "Ship/Copy"], model.Parts.Select(p => p.NodePath));
        Assert.Equal(["Hull", "Plain", "Hull"], model.Parts.Select(p => p.Material!.Name));
    }

    [Fact]
    public void RemoveFromGlb_keeps_all_data_of_a_file_with_an_unknown_extension()
    {
        byte[] original = Ship(ShipJson.Replace("\"scene\": 0,", "\"scene\": 0, \"extensionsUsed\": [ \"EXT_meshopt_compression\" ],"));
        var cleaned = MeshCleanup.RemoveFromGlb(original, [new MeshSource(1, 0, 0), new MeshSource(2, 1, 0)]);
        Assert.False(cleaned.Compacted);
        string json = System.Text.Encoding.UTF8.GetString(cleaned.File, 20, BitConverter.ToInt32(cleaned.File, 12));
        Assert.Contains("\"images\"", json);
        Assert.Equal("Plain", Assert.Single(Load(cleaned.File).Parts).Material!.Name);

        // Material extensions are read for their textures.
        byte[] coated = Ship(ShipJson.Replace("\"scene\": 0,", "\"scene\": 0, \"extensionsUsed\": [ \"KHR_materials_clearcoat\" ],")
            .Replace("{ \"name\": \"Plain\" }",
                "{ \"name\": \"Plain\", \"extensions\": { \"KHR_materials_clearcoat\": { \"clearcoatTexture\": { \"index\": 0 } } } }"));
        cleaned = MeshCleanup.RemoveFromGlb(coated, [new MeshSource(1, 0, 0), new MeshSource(2, 1, 0)]);
        Assert.True(cleaned.Compacted);
        json = System.Text.Encoding.UTF8.GetString(cleaned.File, 20, BitConverter.ToInt32(cleaned.File, 12));
        Assert.Contains("\"clearcoatTexture\":{\"index\":0}", json);
        Assert.Contains("\"images\"", json);
    }

    [Fact]
    public void RemovedList_has_one_line_per_removed_part()
    {
        var meshes = MeshCleanup.Describe(Load(Ship()));
        string text = MeshCleanup.RemovedList("Ship.glb", meshes.Where(m => m.Index >= 1));
        Assert.Equal(
            "Meshes removed from Ship.glb: 2\n"
            + "Name\tNode path\tTriangles\tMaterial\tFlags\n"
            + "Hull_LOD0\tShip/Hull_LOD0\t1\tPlain\tno texture, LOD 0, duplicate\n"
            + "Hull_LOD1\tShip/Hull_LOD1\t1\tHull\tLOD 1, duplicate\n", text);
    }
}

public class TextureMatchTests
{
    /// <summary>Blocks of colour with fine noise, the same for a seed at any size.</summary>
    private static PixelBuffer Picture(int size, int seed)
    {
        var image = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int block = (y * 8 / size) * 8 + x * 8 / size;
                uint colour = (uint)((block + 1) * 2654435761u * (uint)(seed + 7));
                int noise = (int)((uint)(x * 73856093 ^ y * 19349663) % 13) - 6;
                int o = (y * size + x) * 4;
                image.Data[o] = (byte)Math.Clamp((int)(colour & 255) + noise, 0, 255);
                image.Data[o + 1] = (byte)Math.Clamp((int)((colour >> 8) & 255) + noise, 0, 255);
                image.Data[o + 2] = (byte)Math.Clamp((int)((colour >> 16) & 255) + noise, 0, 255);
                image.Data[o + 3] = 255;
            }
        }
        return image;
    }

    [Fact]
    public void Print_SharesItsCellsWithOnePictureAtAnotherSize_AndNotWithAnother()
    {
        var print = TextureMatch.Print(Picture(256, 1));
        Assert.Equal(TextureMatch.Side * TextureMatch.Side * 3, print.Length);
        Assert.True(TextureMatch.Share(print, TextureMatch.Print(Picture(256, 1).Resize(96, 96))) > 0.9);
        // Above 512 pixels the image is read every few pixels.
        Assert.True(TextureMatch.Share(print, TextureMatch.Print(Picture(1100, 1))) > 0.7);
        Assert.True(TextureMatch.Share(print, TextureMatch.Print(Picture(256, 2))) < 0.1);
        Assert.Equal(0, TextureMatch.Share(print, []));
    }

    [Fact]
    public void Find_ReturnsTheKeyOfTheSamePicture()
    {
        var prints = new Dictionary<string, byte[]>
        {
            ["Hull"] = TextureMatch.Print(Picture(128, 1)),
            ["DeckHouse"] = TextureMatch.Print(Picture(128, 2)),
            ["Gun"] = TextureMatch.Print(Picture(64, 3)),
        };
        Assert.Equal("DeckHouse", TextureMatch.Find(TextureMatch.Print(Picture(512, 2)), prints));
        Assert.Equal("Gun", TextureMatch.Find(TextureMatch.Print(Picture(200, 3)), prints));
        Assert.Null(TextureMatch.Find(TextureMatch.Print(Picture(512, 4)), prints));
        Assert.Null(TextureMatch.Find(TextureMatch.Print(Picture(512, 2)), prints.Where(p => p.Key != "DeckHouse")));
    }

    [Fact]
    public void Find_TakesAPictureWithABlankedHalf_AndRefusesTwoEqualPictures()
    {
        // Ship exports fill a part of the gun images with one colour.
        var blanked = Picture(256, 3);
        for (int y = 0; y < 256; y++)
        {
            for (int x = 256 - y; x < 256; x++)
            {
                int o = (y * 256 + x) * 4;
                blanked.Data[o] = 64; blanked.Data[o + 1] = 60; blanked.Data[o + 2] = 56;
            }
        }
        var prints = new Dictionary<string, byte[]>
        {
            ["Hull"] = TextureMatch.Print(Picture(128, 1)),
            ["Gun"] = TextureMatch.Print(blanked),
        };
        Assert.Equal("Gun", TextureMatch.Find(TextureMatch.Print(Picture(256, 3)), prints));

        prints["Gun again"] = TextureMatch.Print(blanked);
        Assert.Null(TextureMatch.Find(TextureMatch.Print(Picture(256, 3)), prints));
    }

    [Fact]
    public void Find_RefusesAPlainTexture()
    {
        var plain = new PixelBuffer(32, 32);
        Array.Fill(plain.Data, (byte)128);
        var prints = new Dictionary<string, byte[]> { ["Plain"] = TextureMatch.Print(plain) };
        Assert.Null(TextureMatch.Find(TextureMatch.Print(plain), prints));
    }

    // Five meshes. Two materials share the name "Gun" and show different images, and "Rail" shows the image of
    // "Hull". The images have no names, as after a save by a tool that drops them.
    private const string UnnamedJson = """
        {
          "asset": { "version": "2.0" },
          "scene": 0,
          "scenes": [ { "nodes": [0] } ],
          "nodes": [ { "mesh": 0 } ],
          "meshes": [ { "primitives": [
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 },
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 1 },
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 2 },
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 3 },
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 4 } ] } ],
          "materials": [
            { "name": "Hull", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } },
            { "name": "Gun", "pbrMetallicRoughness": { "baseColorTexture": { "index": 1 } } },
            { "name": "Gun", "pbrMetallicRoughness": { "baseColorTexture": { "index": 2 } } },
            { "name": "Glass", "alphaMode": "BLEND", "pbrMetallicRoughness": { "baseColorTexture": { "index": 3 } } },
            { "name": "Rail", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } } ],
          "textures": [ { "source": 0 }, { "source": 1 }, { "source": 2 }, { "source": 3 } ],
          "images": [
            { "bufferView": 4, "mimeType": "image/png" }, { "bufferView": 4, "mimeType": "image/png" },
            { "bufferView": 4, "mimeType": "image/png" }, { "name": "Glass_a", "bufferView": 4, "mimeType": "image/png" } ],
          "buffers": [ { "byteLength": 106 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 72, "byteLength": 24 }, { "buffer": 0, "byteOffset": 96, "byteLength": 6 },
            { "buffer": 0, "byteOffset": 102, "byteLength": 4 } ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5123, "count": 3, "type": "SCALAR" } ]
        }
        """;

    [Fact]
    public void Model_WithoutImageNames_KeepsOneKeyPerImage_AndIsMatchedByPicture()
    {
        int decoded = 0;
        var model = GltfLoader.Parse(GltfLoaderTests.BuildGlb(UnnamedJson, GltfLoaderTests.TriangleBin()), _ => Picture(64, ++decoded));

        // A material name that stands for one image is its key, also for another material that shows the image.
        // A name that stands for several images gets the image number.
        Assert.Equal(["Hull", "Gun · image 2", "Gun · image 3", "Glass_a", "Hull"], model.Materials.Select(m => m.TextureKey));

        var prints = TextureMatch.Prints(model);
        Assert.Equal(["Hull", "Gun · image 2", "Gun · image 3"], prints.Keys);
        Assert.Equal("Hull", TextureMatch.Find(TextureMatch.Print(Picture(256, 1)), prints));
        Assert.Equal("Gun · image 3", TextureMatch.Find(TextureMatch.Print(Picture(256, 3)), prints));
        // No file name of the game fits these keys, which is why the picture decides.
        Assert.Null(ModelCatalog.TextureKey(prints.Keys, "IGM068_381mm_50_quad_OTTO_a.dd0"));
    }
}
