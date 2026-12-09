using System.Buffers.Binary;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public sealed class Bc7Tests
{
    /// <summary>Writes values into a 128-bit block from bit 0 up, as the BC7 format lays them out.</summary>
    private sealed class BlockBits
    {
        private readonly byte[] _block = new byte[16];
        private int _at;

        public BlockBits Put(int value, int count)
        {
            for (int i = 0; i < count; i++, _at++)
            {
                if (((value >> i) & 1) != 0) _block[_at / 8] |= (byte)(1 << (_at % 8));
            }
            return this;
        }

        public byte[] Done()
        {
            Assert.Equal(128, _at);
            return _block;
        }
    }

    private static (int R, int G, int B, int A) Pixel(byte[] pixels, int i) => (pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4], pixels[i * 4 + 3]);

    [Fact]
    public void DecodeBlock_Mode6_FromTheBitLayout()
    {
        // Mode 6: endpoints of 7 bits and a p-bit each, in the order R0 R1 G0 G1 B0 B1 A0 A1, then 4-bit indices.
        var bits = new BlockBits().Put(0b1000000, 7)
            .Put(50, 7).Put(100, 7)   // R: 100 and 201 with the p-bits
            .Put(10, 7).Put(120, 7)   // G: 20 and 241
            .Put(0, 7).Put(64, 7)     // B: 0 and 129
            .Put(127, 7).Put(127, 7)  // A: 254 and 255
            .Put(0, 1).Put(1, 1);
        bits.Put(0, 3); // pixel 0 is an anchor: 3 bits
        for (int i = 1; i < 16; i++) bits.Put(i == 1 ? 8 : 15, 4);
        var pixels = new byte[64];
        Bc7.DecodeBlock(bits.Done(), pixels);

        Assert.Equal((100, 20, 0, 254), Pixel(pixels, 0));
        Assert.Equal((201, 241, 129, 255), Pixel(pixels, 15));
        // Index 8 has the weight 34 of 64.
        static int Mix(int a, int b) => ((64 - 34) * a + 34 * b + 32) >> 6;
        Assert.Equal((Mix(100, 201), Mix(20, 241), Mix(0, 129), Mix(254, 255)), Pixel(pixels, 1));
    }

    [Theory]
    [InlineData(0, new[] { 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1 }, 15)]
    [InlineData(13, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1 }, 15)]
    [InlineData(17, new[] { 0, 1, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, 2)]
    public void DecodeBlock_Mode3_UsesTheShapeOfTwoSubsets(int shape, int[] subsets, int anchor)
    {
        // Mode 3: shape, endpoints of 7 bits and a p-bit each for R, G, B of two subsets, then 2-bit indices; the first
        // pixel and the anchor of the second subset take 1 bit.
        var bits = new BlockBits().Put(0b1000, 4).Put(shape, 6)
            .Put(5, 7).Put(5, 7).Put(100, 7).Put(100, 7)
            .Put(10, 7).Put(10, 7).Put(50, 7).Put(50, 7)
            .Put(15, 7).Put(15, 7).Put(25, 7).Put(25, 7)
            .Put(0, 1).Put(0, 1).Put(1, 1).Put(1, 1);
        for (int i = 0; i < 16; i++) bits.Put(0, i == 0 || i == anchor ? 1 : 2);
        var pixels = new byte[64];
        Bc7.DecodeBlock(bits.Done(), pixels);

        for (int i = 0; i < 16; i++)
        {
            var expected = subsets[i] == 0 ? (10, 20, 30, 255) : (201, 101, 51, 255);
            Assert.Equal(expected, Pixel(pixels, i));
        }
    }

    private static PixelBuffer Gradient(int size)
    {
        var image = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;
                image.Data[o] = (byte)(x * 255 / (size - 1));
                image.Data[o + 1] = (byte)(y * 255 / (size - 1));
                image.Data[o + 2] = (byte)((x + y) * 255 / (2 * size - 2));
                image.Data[o + 3] = 255;
            }
        }
        return image;
    }

    private static PixelBuffer Noise(int size, int seed, bool alpha)
    {
        var random = new Random(seed);
        var image = new PixelBuffer(size, size);
        random.NextBytes(image.Data);
        if (!alpha)
        {
            for (int i = 3; i < image.Data.Length; i += 4) image.Data[i] = 255;
        }
        return image;
    }

    private static double[] Rmse(PixelBuffer a, PixelBuffer b)
    {
        var sums = new double[4];
        for (int i = 0; i < a.Data.Length; i++)
        {
            double d = a.Data[i] - b.Data[i];
            sums[i % 4] += d * d;
        }
        return sums.Select(s => Math.Sqrt(s / (a.Width * a.Height))).ToArray();
    }

    [Fact]
    public void Encode_Gradient_StaysClose_AndKeepsAlpha()
    {
        var image = Gradient(64);
        var decoded = Bc7.Decode(Bc7.Encode(image), 64, 64);

        // The colors of a block lie on a plane here, and a block holds colors on one or two lines: a small error remains.
        Assert.All(Rmse(image, decoded).Take(3), e => Assert.True(e < 2.5, $"error {e:0.00}"));
        Assert.All(Enumerable.Range(0, 64 * 64), i => Assert.Equal(255, decoded.Data[i * 4 + 3]));
    }

    [Fact]
    public void Encode_Noise_StaysWithinTheLimitsOfTheFormat()
    {
        var opaque = Noise(64, 3, alpha: false);
        var decoded = Bc7.Decode(Bc7.Encode(opaque), 64, 64);
        // Random pixels have no line to follow: the error stays below a quarter of the range.
        Assert.All(Rmse(opaque, decoded).Take(3), e => Assert.True(e < 64, $"error {e:0.00}"));
        Assert.All(Enumerable.Range(0, 64 * 64), i => Assert.Equal(255, decoded.Data[i * 4 + 3]));

        var withAlpha = Noise(32, 5, alpha: true);
        Assert.All(Rmse(withAlpha, Bc7.Decode(Bc7.Encode(withAlpha), 32, 32)), e => Assert.True(e < 64, $"error {e:0.00}"));
    }

    [Fact]
    public void Encode_FlatBlocks_AreExact()
    {
        var image = new PixelBuffer(8, 8);
        for (int i = 0; i < 64; i++)
        {
            image.Data[i * 4] = 128; image.Data[i * 4 + 1] = 64; image.Data[i * 4 + 2] = 200; image.Data[i * 4 + 3] = 255;
        }
        Assert.Equal(image.Data, Bc7.Decode(Bc7.Encode(image), 8, 8).Data);
    }
}

public sealed class SurfaceFinishTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "wos-finish-" + Guid.NewGuid().ToString("N"));

    public SurfaceFinishTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    /// <summary>
    /// A file as the game ships a normal map: a DX10 header with BC7 (DXGI 98), the number of streaming files and
    /// the marker at offset 32, and a mip chain when <paramref name="mips"/> is set.
    /// </summary>
    private static byte[] Bc7File(PixelBuffer image, bool mips, int parts = 3)
    {
        var levels = new List<PixelBuffer> { image };
        if (mips)
        {
            while (levels[^1].Width > 1 || levels[^1].Height > 1) levels.Add(levels[^1].Half());
        }
        var header = new byte[148];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x20534444);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), mips ? 0x21007u : 0x1007u);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), image.Height);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), mips ? levels.Count : 0);
        if (mips)
        {
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(32), parts);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(36), 0x44444851);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), 0x4);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(84), 0x30315844);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(108), mips ? 0x401008u : 0x1000u);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(128), 98);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(132), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(140), 1);
        using var ms = new MemoryStream();
        ms.Write(header);
        foreach (var level in levels) ms.Write(Bc7.Encode(level));
        return ms.ToArray();
    }

    /// <summary>A normal map: tilted normals in red and green, a mask that varies in blue, and opaque alpha.</summary>
    private static PixelBuffer NormalMap(int size)
    {
        var image = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;
                image.Data[o] = (byte)((x / 4 + y / 4) % 2 == 0 ? 40 : 220);
                image.Data[o + 1] = (byte)(128 + 30 * Math.Sin(y * 0.3));
                image.Data[o + 2] = (byte)(128 + 30 * Math.Cos(x * 0.2));
                image.Data[o + 3] = 255;
            }
        }
        return image;
    }

    private static PixelBuffer Level(byte[] file, int headerSize, int width, int height, int skip)
    {
        int offset = headerSize;
        for (int i = 0; i < skip; i++) offset += Bc7.LevelSize(Math.Max(1, width >> i), Math.Max(1, height >> i));
        return Bc7.Decode(file.AsSpan(offset), Math.Max(1, width >> skip), Math.Max(1, height >> skip));
    }

    [Fact]
    public void Decode_Bc7File_ReadsTheTopLevel()
    {
        var image = NormalMap(32);
        var decoded = Dds.Decode(Bc7File(image, mips: false));
        Assert.Equal((32, 32), (decoded.Width, decoded.Height));
        Assert.True(Dds.TryGetFormat(Bc7File(image, mips: false), out var format));
        Assert.Equal(DdsFormat.Bc7, format);
    }

    [Fact]
    public void EditLike_Bc7_KeepsTheHeader_AndTheBlocksLeftAlone()
    {
        var original = Bc7File(NormalMap(64), mips: true);
        // Red and green change on the left half only.
        var edited = Dds.EditLike(original, level =>
        {
            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width / 2; x++)
                {
                    int o = (y * level.Width + x) * 4;
                    level.Data[o + 1] = (byte)(255 - level.Data[o + 1]);
                    level.Data[o + 2] = (byte)(255 - level.Data[o + 2]);
                }
            }
            return level;
        });

        Assert.Equal(original.Length, edited.Length);
        Assert.Equal(original.AsSpan(0, 148).ToArray(), edited.AsSpan(0, 148).ToArray());
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(edited.AsSpan(32)));

        // On the top level the blocks of the right half keep their bytes, row by row.
        for (int by = 0; by < 16; by++)
        {
            int start = 148 + (by * 16 + 8) * 16;
            Assert.Equal(original.AsSpan(start, 8 * 16).ToArray(), edited.AsSpan(start, 8 * 16).ToArray());
        }
        // Blue and alpha stay close in the blocks that were encoded again, and exact elsewhere.
        var before = Level(original, 148, 64, 64, 0);
        var after = Level(edited, 148, 64, 64, 0);
        double blue = 0;
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int o = (y * 64 + x) * 4;
                Assert.Equal(255, after.Data[o + 3]);
                if (x >= 32) Assert.Equal(before.Data.AsSpan(o, 4).ToArray(), after.Data.AsSpan(o, 4).ToArray());
                else blue += Math.Abs(after.Data[o] - before.Data[o]);
            }
        }
        Assert.True(blue / (32 * 64) < 24, $"mean change of blue {blue / (32 * 64):0.0}");
        // The changed half reads as changed.
        Assert.True(Math.Abs(after.Data[2] - (255 - before.Data[2])) < 24);
    }

    [Fact]
    public void EditLike_Bc1_KeepsBlueAndAlphaWhereNothingChanged()
    {
        var map = new PixelBuffer(32, 32);
        for (int i = 0; i < 32 * 32; i++)
        {
            map.Data[i * 4] = (byte)(i % 32 < 16 ? 0 : 255);
            map.Data[i * 4 + 1] = 30;
            map.Data[i * 4 + 2] = 90;
            map.Data[i * 4 + 3] = 255;
        }
        var original = Dds.EncodeGame(map, DdsFormat.Bc1, mipChain: true, parts: 3);
        var unchanged = Dds.EditLike(original, level => level);
        Assert.Equal(original, unchanged);
    }

    [Fact]
    public void FormatOf_AnOriginalThatCannotBeWritten_StopsTheBuild()
    {
        // A DXT3 file: the encoder writes BC1, BC3, BC7, and BGRA only, and never converts a game file.
        var dxt3 = Dds.EncodeGame(new PixelBuffer(16, 16), DdsFormat.Bc3, mipChain: true, parts: 0);
        BinaryPrimitives.WriteUInt32LittleEndian(dxt3.AsSpan(84), 0x33545844);
        string path = Path.Combine(_temp, "Test_n.dds");
        File.WriteAllBytes(path, dxt3);
        var plan = GameTextureSet.Plan(16, 16, [path]);

        Assert.False(Dds.TryGetFormat(dxt3, out _));
        var error = Assert.Throws<NotSupportedException>(() => GameTextureSet.FormatOf(plan));
        Assert.Contains("Test_n.dds", error.Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => GameTextureSet.Build(new PixelBuffer(16, 16), plan, DdsFormat.Bc1));
        Assert.Throws<NotSupportedException>(() => SurfaceFinish.EditGroup([path], level => level));
    }

    [Fact]
    public void EditLike_Bc6h_IsRefusedWithAClearMessage()
    {
        var file = Bc7File(new PixelBuffer(8, 8), mips: false);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(128), 95);
        var error = Assert.Throws<NotSupportedException>(() => Dds.EditLike(file, level => level));
        Assert.Contains("95", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("C:/Game/res/BSC010_Emerald_1943_a.dd0", "_mg", "C:/Game/res/BSC010_Emerald_1943_mg.dd0")]
    [InlineData(@"C:\Game\res\BSC010_Emerald_1943_a.dds", "_n", @"C:\Game\res\BSC010_Emerald_1943_n.dds")]
    [InlineData("content/gameplay/uk/ship/cruiser/textures/BSC010_a.dds", "_mg", "content/gameplay/uk/ship/cruiser/textures/BSC010_mg.dds")]
    [InlineData("BSC010_Emerald_1943.dds", "_mg", null)]
    public void MapPath_SwapsTheSuffixOfTheColorTexture(string color, string suffix, string? expected) =>
        Assert.Equal(expected, SurfaceFinish.MapPath(color, suffix));

    /// <summary>A color texture with a grey left half and a red right half, and its two areas.</summary>
    private static (PixelBuffer Color, PaintRegion[] Regions) TwoAreas(int size)
    {
        var color = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int o = (y * size + x) * 4;
                bool left = x < size / 2;
                color.Data[o] = (byte)(left ? 120 : 30);
                color.Data[o + 1] = (byte)(left ? 120 : 30);
                color.Data[o + 2] = (byte)(left ? 120 : 200);
                color.Data[o + 3] = 255;
            }
        }
        PaintRegion[] regions = [new(new Rgb(120, 120, 120), true, 0.5), new(new Rgb(200, 30, 30), false, 0.5)];
        return (color, regions);
    }

    private static PixelBuffer GlossMap(int size)
    {
        var map = new PixelBuffer(size, size);
        for (int i = 0; i < size * size; i++)
        {
            map.Data[i * 4] = (byte)(i % 7 * 30);
            map.Data[i * 4 + 1] = 40;
            map.Data[i * 4 + 2] = 100;
            map.Data[i * 4 + 3] = 255;
        }
        return map;
    }

    [Fact]
    public void GlossMetal_ChangesRedAndGreenOfThePaintOnly()
    {
        var (color, regions) = TwoAreas(64);
        regions[0] = regions[0] with { Gloss = 0.5, Metal = -0.5 };
        var original = GlossMap(64);
        var map = SurfaceFinish.GlossMetal(new PixelBuffer(64, 64, (byte[])original.Data.Clone()), color, regions);

        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int o = (y * 64 + x) * 4;
                Assert.Equal(original.Data[o], map.Data[o]);
                Assert.Equal(original.Data[o + 3], map.Data[o + 3]);
                if (x < 28)
                {
                    Assert.Equal(178, map.Data[o + 2]);
                    Assert.Equal(20, map.Data[o + 1]);
                }
                else if (x > 36)
                {
                    Assert.Equal(original.Data.AsSpan(o, 4).ToArray(), map.Data.AsSpan(o, 4).ToArray());
                }
            }
        }
    }

    [Fact]
    public void Shift_KeepsTheVariationOfTheMap()
    {
        Assert.Equal(255, SurfaceFinish.Shift(100, 1, 1));
        Assert.Equal(0, SurfaceFinish.Shift(100, -1, 1));
        Assert.Equal(100, SurfaceFinish.Shift(100, 0.7, 0));
        Assert.True(SurfaceFinish.Shift(60, 0.5, 1) < SurfaceFinish.Shift(120, 0.5, 1));
    }

    [Fact]
    public void Depth_TiltsTheNormalsAtTheEdgesOfTheFill_AndKeepsBlueAndAlpha()
    {
        var (color, regions) = TwoAreas(64);
        regions[0] = regions[0] with { Depth = 1 };
        // The skin paints dark stripes over the grey half.
        var skin = new PixelBuffer(64, 64, (byte[])color.Data.Clone());
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 24; x++)
            {
                if (x / 6 % 2 == 0) continue;
                int o = (y * 64 + x) * 4;
                skin.Data[o] = skin.Data[o + 1] = skin.Data[o + 2] = 20;
            }
        }
        var original = NormalMap(64);
        var map = SurfaceFinish.Depth(new PixelBuffer(64, 64, (byte[])original.Data.Clone()), color, skin, regions);

        int changed = 0;
        for (int i = 0; i < 64 * 64; i++)
        {
            Assert.Equal(original.Data[i * 4], map.Data[i * 4]);
            Assert.Equal(original.Data[i * 4 + 3], map.Data[i * 4 + 3]);
            if (i % 64 > 40) Assert.Equal(original.Data.AsSpan(i * 4, 4).ToArray(), map.Data.AsSpan(i * 4, 4).ToArray());
            if (map.Data[i * 4 + 2] != original.Data[i * 4 + 2]) changed++;
        }
        Assert.True(changed > 64 * 8, $"{changed} pixels changed");

        // Without a change of the skin, the normal map stays as it is.
        var flat = SurfaceFinish.Depth(new PixelBuffer(64, 64, (byte[])original.Data.Clone()), color, color, regions);
        Assert.Equal(original.Data, flat.Data);
    }

    [Fact]
    public void EditGroup_WholeChain_DownToOnePixel()
    {
        var (color, regions) = TwoAreas(64);
        regions[0] = regions[0] with { Gloss = 1, Depth = 0.5 };
        string mg = Path.Combine(_temp, "Test_mg.dds"), n = Path.Combine(_temp, "Test_n.dds");
        File.WriteAllBytes(mg, Dds.EncodeGame(GlossMap(64), DdsFormat.Bc1, mipChain: true, parts: 0));
        File.WriteAllBytes(n, Bc7File(NormalMap(64), mips: true, parts: 0));

        var gloss = SurfaceFinish.EditGroup([mg], level => SurfaceFinish.GlossMetal(level, color, regions));
        var normal = SurfaceFinish.EditGroup([n], level => SurfaceFinish.Depth(level, color, color, regions));

        Assert.Equal(new FileInfo(mg).Length, gloss[".dds"].Length);
        Assert.Equal(File.ReadAllBytes(n), normal[".dds"]);
        Assert.Equal(File.ReadAllBytes(mg).AsSpan(0, 128).ToArray(), gloss[".dds"].AsSpan(0, 128).ToArray());
        Assert.True(Dds.Decode(gloss[".dds"]).Data[2] > Dds.Decode(File.ReadAllBytes(mg)).Data[2]);
    }

    [Fact]
    public void MetalRoughness_AndNormal_FollowTheLayoutOfGltf()
    {
        var map = new PixelBuffer(1, 1, [7, 200, 50, 255]);
        Assert.Equal(new byte[] { 200, 205, 0, 255 }, SurfaceFinish.ToMetalRoughness(map).Data);
        var normal = SurfaceFinish.ToNormal(new PixelBuffer(1, 1, [99, 128, 128, 255]));
        Assert.Equal(new byte[] { 255, 128, 128, 255 }, normal.Data);
    }

    [Fact]
    public void Recipe_WithoutFinish_OpensAsBefore_AndSavesNoComputedValues()
    {
        // A skin saved before the finish existed: its areas have no Gloss, Metal, or Depth.
        var saved = new SkinRecipe { Name = "Old", RegionMask = true, Regions = [new PaintRegion(new Rgb(1, 2, 3), true, 0.5)] };
        var node = System.Text.Json.Nodes.JsonNode.Parse(saved.ToJson())!;
        foreach (var area in node["Regions"]!.AsArray())
        {
            foreach (string name in new[] { "Gloss", "Metal", "Depth" }) area!.AsObject().Remove(name);
        }
        string old = node.ToJsonString();
        Assert.DoesNotContain("Gloss", old, StringComparison.Ordinal);
        var recipe = SkinRecipe.FromJson(old);
        var region = Assert.Single(recipe.Regions);
        Assert.Equal((0.0, 0.0, 0.0), (region.Gloss, region.Metal, region.Depth));
        Assert.False(region.ChangesFinish);

        recipe.Regions = [region with { Gloss = 0.25, Depth = 0.5 }];
        string json = recipe.ToJson();
        Assert.DoesNotContain("ChangesFinish", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangesDepth", json, StringComparison.Ordinal);
        var back = SkinRecipe.FromJson(json).Regions.Single();
        Assert.Equal((0.25, 0.0, 0.5), (back.Gloss, back.Metal, back.Depth));
    }
}
