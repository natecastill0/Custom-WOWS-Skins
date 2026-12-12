using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WorldOfSkins.App.ViewModels;
using WorldOfSkins.Core;

namespace WorldOfSkins.App;

public partial class App : Application
{
    private const string SmokeTestSwitch = "--smoke-test";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int smoke = Array.IndexOf(e.Args, SmokeTestSwitch);
        string? smokeFolder = smoke >= 0 ? (smoke + 1 < e.Args.Length ? e.Args[smoke + 1] : "smoke-test") : null;
        if (smokeFolder is null) DispatcherUnhandledException += OnUnhandledException;
        // Errors from tasks nobody awaits, and from threads other than the UI thread, never reach the dispatcher.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppPaths.Log(args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppPaths.Log(ex);
        };

        try
        {
            if (smokeFolder is not null) Controls.ShipViewport.FixedQuality = true;
            // The runner may be a Windows version without the snap layouts menu; the messages are tested on it all the same.
            if (smokeFolder is not null) SnapLayouts.Enabled = true;
            var settings = AppSettings.Load();
            SettingsViewModel.ApplyTheme(smokeFolder is null ? settings.Look : ThemeService.Default);
            var main = new MainViewModel(settings);
            var window = new MainWindow { DataContext = main };
            MainWindow = window;
            window.Show();
            if (smokeFolder is not null) RunSmokeTest(window, main, smokeFolder);
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            if (smokeFolder is not null)
            {
                WriteSmokeResult(smokeFolder, "FAILED\n" + ex);
                Shutdown(1);
                return;
            }
            MessageBox.Show($"World of Skins could not start.\n\n{ex.Message}\n\nDetails were written to:\n{AppPaths.LogFile}",
                "World of Skins", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.Log(e.Exception);
        if (MainWindow?.DataContext is MainViewModel main)
        {
            main.Notify(NoticeKind.Error, "Something went wrong", e.Exception.Message);
            e.Handled = true;
        }
    }

    /// <summary>Stand-in for a hull texture: grey paint with panel lines and a white marking, a dark deck, a red band.</summary>
    private static PixelBuffer SmokeSheet(int size = 512)
    {
        var sheet = new PixelBuffer(size, size);
        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                int x = px * 512 / size, y = py * 512 / size;
                (byte r, byte g, byte b) = y < 280 ? ((byte)115, (byte)137, (byte)148)
                    : y < 410 ? ((byte)61, (byte)64, (byte)64)
                    : ((byte)124, (byte)43, (byte)39);
                if (y < 280 && (x % 64 == 0 || y % 40 == 0)) (r, g, b) = ((byte)(r * 0.7), (byte)(g * 0.7), (byte)(b * 0.7));
                if (x is > 360 and < 470 && y is > 60 and < 120) (r, g, b) = (232, 232, 228);
                int o = (py * size + px) * 4;
                sheet.Data[o] = b; sheet.Data[o + 1] = g; sheet.Data[o + 2] = r; sheet.Data[o + 3] = 255;
            }
        }
        return sheet;
    }

    /// <summary>Stand-in for a deckhouse texture: grey paint with panel lines above a dark roof.</summary>
    /// <summary>
    /// The group of a map as the game ships it in BC7, the format of its normal maps: a DX10 header with DXGI 98, one
    /// level in each streaming file, and the mip chain in the .dds file with the number of streaming files at offset 32.
    /// </summary>
    private static Dictionary<string, byte[]> SmokeBc7Group(PixelBuffer image)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in GameTextureSet.Plan(image.Width, image.Height, []))
        {
            var level = image.Width == file.Width ? image : image.Resize(file.Width, file.Height);
            var levels = new List<PixelBuffer> { level };
            if (file.MipChain)
            {
                while (levels[^1].Width > 1 || levels[^1].Height > 1) levels.Add(levels[^1].Half());
            }
            var header = new byte[148];
            void Put(int at, uint value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(at), value);
            Put(0, 0x20534444); Put(4, 124); Put(8, file.MipChain ? 0x21007u : 0x1007u);
            Put(12, (uint)level.Height); Put(16, (uint)level.Width); Put(28, file.MipChain ? (uint)levels.Count : 0);
            if (file.MipChain && file.Parts > 0) { Put(32, (uint)file.Parts); Put(36, 0x44444851); }
            Put(76, 32); Put(80, 0x4); Put(84, 0x30315844); Put(108, file.MipChain ? 0x401008u : 0x1000u);
            Put(128, 98); Put(132, 3); Put(140, 1);
            using var ms = new MemoryStream();
            ms.Write(header);
            foreach (var mip in levels) ms.Write(Bc7.Encode(mip));
            files[file.Extension] = ms.ToArray();
        }
        return files;
    }

    /// <summary>A map of even values: gloss and metal, or a normal map facing straight out, with a mask in blue.</summary>
    private static PixelBuffer SmokeMap(int size, byte red, byte green)
    {
        var map = new PixelBuffer(size, size);
        for (int i = 0; i < size * size; i++)
        {
            map.Data[i * 4] = (byte)(i % size < size / 2 ? 0 : 255);
            map.Data[i * 4 + 1] = green;
            map.Data[i * 4 + 2] = red;
            map.Data[i * 4 + 3] = 255;
        }
        return map;
    }

    private static PixelBuffer SmokeHouseSheet()
    {
        const int size = 512;
        var sheet = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                (byte r, byte g, byte b) = y < 256 ? ((byte)122, (byte)143, (byte)152) : ((byte)58, (byte)60, (byte)62);
                if (y < 256 && (x % 48 == 0 || y % 32 == 0)) (r, g, b) = ((byte)(r * 0.7), (byte)(g * 0.7), (byte)(b * 0.7));
                int o = (y * size + x) * 4;
                sheet.Data[o] = b; sheet.Data[o + 1] = g; sheet.Data[o + 2] = r; sheet.Data[o + 3] = 255;
            }
        }
        return sheet;
    }

    /// <summary>
    /// Stand-in for a pattern image: navy and orange diagonal bands that repeat at the edges. Pattern images are
    /// sized for 4096-pixel textures, so the bands are wide.
    /// </summary>
    private static PixelBuffer SmokePattern()
    {
        const int size = 1024;
        var tile = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool band = (x + y) % 512 < 256;
                (byte r, byte g, byte b) = band ? ((byte)24, (byte)48, (byte)110) : ((byte)232, (byte)150, (byte)40);
                int o = (y * size + x) * 4;
                tile.Data[o] = b; tile.Data[o + 1] = g; tile.Data[o + 2] = r; tile.Data[o + 3] = 255;
            }
        }
        return tile;
    }

    /// <summary>Stand-in for a stamp image: a red disc with a dark bar on a white background.</summary>
    private static PixelBuffer SmokeEmblem()
    {
        const int size = 200;
        var emblem = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x - 99.5, dy = y - 99.5;
                bool disc = dx * dx + dy * dy < 80 * 80, bar = disc && Math.Abs(dy) < 14;
                (byte r, byte g, byte b) = bar ? ((byte)24, (byte)28, (byte)36) : disc ? ((byte)200, (byte)36, (byte)40) : ((byte)255, (byte)255, (byte)255);
                int o = (y * size + x) * 4;
                emblem.Data[o] = b; emblem.Data[o + 1] = g; emblem.Data[o + 2] = r; emblem.Data[o + 3] = 255;
            }
        }
        return emblem;
    }

    /// <summary>
    /// Stand-in for a ship export: a hull box and a deckhouse box in a binary glTF file, with the long axis on Z.
    /// Each box has its own material and base colour image, as the parts of a ship have in the game. On the hull
    /// texture the port side, starboard side, deck, and underside each have their own area; on the deckhouse
    /// texture the walls and the roof have.
    /// </summary>
    /// <param name="named">
    /// False writes the model as a tool that drops names would: the images have no names and both materials are
    /// called "Ship".
    /// </param>
    private static byte[] SmokeModel(byte[] hullPng, string hullName, byte[] housePng, string houseName, bool named = true)
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var indices = new List<ushort>();

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, float u0, float v0, float u1, float v1)
        {
            // Corners run counter-clockwise seen from the side the normal points to.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0) (b, d) = (d, b);
            int first = positions.Count / 3;
            Vector3[] corners = [a, b, c, d];
            float[] cornerUvs = [u0, v1, u1, v1, u1, v0, u0, v0];
            for (int i = 0; i < 4; i++)
            {
                positions.AddRange([corners[i].X, corners[i].Y, corners[i].Z]);
                normals.AddRange([normal.X, normal.Y, normal.Z]);
            }
            uvs.AddRange(cornerUvs);
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) indices.Add((ushort)(first + i));
        }

        void Box(Vector3 min, Vector3 max, (float U0, float V0, float U1, float V1) port, (float U0, float V0, float U1, float V1) starboard,
            (float U0, float V0, float U1, float V1) top, (float U0, float V0, float U1, float V1) rest)
        {
            Quad(new(min.X, min.Y, min.Z), new(min.X, min.Y, max.Z), new(min.X, max.Y, max.Z), new(min.X, max.Y, min.Z), -Vector3.UnitX, port.U0, port.V0, port.U1, port.V1);
            Quad(new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), Vector3.UnitX, starboard.U0, starboard.V0, starboard.U1, starboard.V1);
            Quad(new(min.X, max.Y, min.Z), new(min.X, max.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), Vector3.UnitY, top.U0, top.V0, top.U1, top.V1);
            Quad(new(min.X, min.Y, min.Z), new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, min.Y, min.Z), -Vector3.UnitY, rest.U0, rest.V0, rest.U1, rest.V1);
            Quad(new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z), -Vector3.UnitZ, rest.U0, rest.V0, rest.U1, rest.V1);
            Quad(new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z), Vector3.UnitZ, rest.U0, rest.V0, rest.U1, rest.V1);
        }

        var walls = (0.04f, 0.04f, 0.96f, 0.46f);
        var roof = (0.04f, 0.54f, 0.96f, 0.96f);
        Box(new(-1.2f, -0.5f, -9f), new(1.2f, 0.7f, 9f), (0.02f, 0.02f, 0.66f, 0.26f), (0.02f, 0.28f, 0.66f, 0.52f),
            (0.02f, 0.56f, 0.98f, 0.78f), (0.02f, 0.82f, 0.98f, 0.98f));
        int hullIndices = indices.Count;
        Box(new(-0.7f, 0.7f, -3f), new(0.7f, 1.7f, 2f), walls, walls, roof, roof);
        int houseIndices = indices.Count - hullIndices;
        // Ship exports carry an armour model: a see-through shell without a texture that lies on the hull.
        // It is hidden when the model is loaded; drawn, it would cover the skin of the hull.
        Box(new(-1.25f, -0.55f, -9.05f), new(1.25f, 0.75f, 9.05f), walls, walls, walls, walls);
        int armourIndices = indices.Count - hullIndices - houseIndices;

        using var bin = new MemoryStream();
        int hullImageOffset, houseImageOffset;
        using (var writer = new BinaryWriter(bin, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            void Pad()
            {
                while (bin.Length % 4 != 0) writer.Write((byte)0);
            }

            foreach (float f in positions) writer.Write(f);
            foreach (float f in normals) writer.Write(f);
            foreach (float f in uvs) writer.Write(f);
            foreach (ushort i in indices) writer.Write(i);
            writer.Flush();
            Pad();
            writer.Flush();
            hullImageOffset = (int)bin.Length;
            writer.Write(hullPng);
            writer.Flush();
            Pad();
            writer.Flush();
            houseImageOffset = (int)bin.Length;
            writer.Write(housePng);
        }
        int vertices = positions.Count / 3;
        int positionBytes = vertices * 12, uvBytes = vertices * 8, indexStart = positionBytes * 2 + uvBytes;
        object Material(string name, int texture) =>
            new { name, pbrMetallicRoughness = new { baseColorTexture = new { index = texture }, metallicFactor = 0.0, roughnessFactor = 0.7 } };
        object Primitive(int indexAccessor, int material) =>
            new { attributes = new Dictionary<string, int> { ["POSITION"] = 0, ["NORMAL"] = 1, ["TEXCOORD_0"] = 2 }, indices = indexAccessor, material };
        string json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = new[] { 0 } } },
            ["nodes"] = new[] { new { mesh = 0 } },
            ["meshes"] = new[] { new { primitives = new[] { Primitive(3, 0), Primitive(4, 1), Primitive(5, 2) } } },
            ["materials"] = new[]
            {
                Material(named ? "Hull" : "Ship", 0), Material(named ? "DeckHouse" : "Ship", 1),
                new { name = "armor_Armor_Hull", alphaMode = "BLEND", doubleSided = true },
            },
            ["textures"] = new[] { new { source = 0 }, new { source = 1 } },
            ["images"] = named
                ? new object[]
                {
                    new { name = hullName, bufferView = 5, mimeType = "image/png" },
                    new { name = houseName, bufferView = 6, mimeType = "image/png" },
                }
                : [new { bufferView = 5, mimeType = "image/png" }, new { bufferView = 6, mimeType = "image/png" }],
            ["buffers"] = new[] { new { byteLength = bin.Length } },
            ["bufferViews"] = new[]
            {
                new { buffer = 0, byteOffset = 0, byteLength = positionBytes },
                new { buffer = 0, byteOffset = positionBytes, byteLength = positionBytes },
                new { buffer = 0, byteOffset = positionBytes * 2, byteLength = uvBytes },
                new { buffer = 0, byteOffset = indexStart, byteLength = hullIndices * 2 },
                new { buffer = 0, byteOffset = indexStart + hullIndices * 2, byteLength = houseIndices * 2 },
                new { buffer = 0, byteOffset = hullImageOffset, byteLength = hullPng.Length },
                new { buffer = 0, byteOffset = houseImageOffset, byteLength = housePng.Length },
                new { buffer = 0, byteOffset = indexStart + (hullIndices + houseIndices) * 2, byteLength = armourIndices * 2 },
            },
            ["accessors"] = new object[]
            {
                new { bufferView = 0, componentType = 5126, count = vertices, type = "VEC3", min = new[] { -1.25f, -0.55f, -9.05f }, max = new[] { 1.25f, 1.7f, 9.05f } },
                new { bufferView = 1, componentType = 5126, count = vertices, type = "VEC3" },
                new { bufferView = 2, componentType = 5126, count = vertices, type = "VEC2" },
                new { bufferView = 3, componentType = 5123, count = hullIndices, type = "SCALAR" },
                new { bufferView = 4, componentType = 5123, count = houseIndices, type = "SCALAR" },
                new { bufferView = 7, componentType = 5123, count = armourIndices, type = "SCALAR" },
            },
        });

        byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
        int jsonPadded = (jsonBytes.Length + 3) & ~3, binPadded = ((int)bin.Length + 3) & ~3;
        using var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(12 + 8 + jsonPadded + 8 + binPadded));
            writer.Write((uint)jsonPadded); writer.Write(0x4E4F534Au); writer.Write(jsonBytes);
            for (int i = jsonBytes.Length; i < jsonPadded; i++) writer.Write((byte)' ');
            writer.Write((uint)binPadded); writer.Write(0x004E4942u); writer.Write(bin.ToArray());
            for (long i = bin.Length; i < binPadded; i++) writer.Write((byte)0);
        }
        return file.ToArray();
    }

    /// <summary>
    /// Writes a ship mod folder of the kind the game extracts: the bow of a ship with a hull and a deckhouse part,
    /// two levels of detail, two materials, and the maps of the hull material. Returns the mod folder.
    /// </summary>
    private static string SmokeMod(string work)
    {
        const string res = "PnFMods/SmokeMod/SMK001_Smoke/ship/";
        string root = Path.Combine(work, "res_mods", "PnFMods", "SmokeMod");
        string ship = Path.Combine(root, "SMK001_Smoke", "ship");
        Directory.CreateDirectory(ship);

        var geometry = new GameGeometry();
        foreach (var (name, z) in new[] { ("BowShape", 4f), ("Bow_lod1Shape", 4f), ("Bow_DeckHouseShape", 5f) })
        {
            var mesh = new GameMesh
            {
                Positions = [new(-1, 0, z), new(1, 0, z), new(1, 2, z), new(-1, 2, z)],
                Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
                Uvs = [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
                Indices = name == "BowShape" ? [0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3] : [0, 1, 2, 0, 2, 3],
            };
            geometry.AddMesh(name, GameVertices.Encode(mesh), mesh.Positions.Length, mesh.Indices);
        }
        File.WriteAllBytes(Path.Combine(ship, "SMK001_Smoke_Bow.geometry"), geometry.ToArray());

        const string rows = "<row0>1.000000 0.000000 0.000000</row0><row1>0.000000 1.000000 0.000000</row1>"
                            + "<row2>0.000000 0.000000 1.000000</row2><row3>0.000000 0.000000 0.000000</row3>";
        static string Set(string name, string material) =>
            $"<renderSet><name>{name}</name><treatAsWorldSpaceObject>false</treatAsWorldSpaceObject><nodes><node>Bow</node></nodes>"
            + $"<material><identifier>SHIPMAT_{material}</identifier><mfm>{res}Smoke_{material}.mfm</mfm></material></renderSet>";
        string visual = "<SMK001_Smoke_Bow.visual><skeleton><node><identifier>Scene Root</identifier><transform>" + rows + "</transform>"
                        + "<node><identifier>Bow</identifier><transform>" + rows + "</transform></node></node></skeleton>"
                        + "<boundingBox><min>-1.000000 0.000000 3.000000</min><max>1.000000 2.000000 6.000000</max></boundingBox>"
                        + "<renderSets>" + Set("BowShape", "Hull") + Set("Bow_lod1Shape", "Hull") + Set("Bow_DeckHouseShape", "DeckHouse") + "</renderSets>"
                        + "<lods><lod><extent>10.000000</extent><castsShadow>true</castsShadow><renderSets><renderSet>BowShape</renderSet>"
                        + "<renderSet>Bow_DeckHouseShape</renderSet></renderSets></lod><lod><extent>400.000000</extent><castsShadow>false</castsShadow>"
                        + "<renderSets><renderSet>Bow_lod1Shape</renderSet></renderSets></lod></lods></SMK001_Smoke_Bow.visual>";
        // Parsed and written again, the description has the line and tab layout of the game's files.
        File.WriteAllBytes(Path.Combine(ship, "SMK001_Smoke_Bow.visual"), BwXml.Parse(System.Text.Encoding.UTF8.GetBytes(visual)).ToArray());

        static PixelBuffer Solid(byte blue, byte green, byte red)
        {
            var image = new PixelBuffer(16, 16);
            for (int i = 0; i < image.Data.Length; i += 4)
            {
                image.Data[i] = blue; image.Data[i + 1] = green; image.Data[i + 2] = red; image.Data[i + 3] = 255;
            }
            return image;
        }
        foreach (string material in new[] { "Hull", "DeckHouse" })
        {
            static string Map(string property, string file) => $"<property>{property}<Texture>{res}{file}</Texture></property>";
            string mfm = $"<Smoke_{material}.mfm><fx>shaders/std_effects/PBS_ship.fx</fx>" + Map("diffuseMap", $"Smoke_{material}_a.dds")
                         + Map("normalMap", $"Smoke_{material}_n.dds") + Map("metallicGlossMap", $"Smoke_{material}_mg.dds")
                         + Map("ambientOcclusionMap", $"Smoke_{material}_ao.dds") + $"</Smoke_{material}.mfm>";
            File.WriteAllBytes(Path.Combine(ship, $"Smoke_{material}.mfm"), BwXml.Parse(System.Text.Encoding.UTF8.GetBytes(mfm)).ToArray());
            File.WriteAllBytes(Path.Combine(ship, $"Smoke_{material}_a.dds"), Dds.Encode(Solid(120, 120, 120), DdsFormat.Bc1));
            File.WriteAllBytes(Path.Combine(ship, $"Smoke_{material}_n.dds"), Dds.Encode(Solid(0, 128, 128), DdsFormat.Bc1));
            File.WriteAllBytes(Path.Combine(ship, $"Smoke_{material}_mg.dds"), Dds.Encode(Solid(0, 40, 150), DdsFormat.Bc1));
            File.WriteAllBytes(Path.Combine(ship, $"Smoke_{material}_ao.dds"), Dds.Encode(Solid(255, 255, 255), DdsFormat.Bc1));
        }
        return root;
    }

    /// <summary>True when the centre of the image has the colour of a hull without a skin or a source texture.</summary>
    private static bool IsBareHull(BitmapSource image)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight / 2, 1, 1), pixel, 4, 0);
        var grey = SkinRenderer.BareHull;
        return pixel[0] == grey.B && pixel[1] == grey.G && pixel[2] == grey.R;
    }

    /// <summary>The colour of an image at a position given in fractions of its width and height.</summary>
    private static Rgb PixelAt(BitmapSource image, double u, double v)
    {
        var pixel = new byte[4];
        int x = Math.Clamp((int)(u * image.PixelWidth), 0, image.PixelWidth - 1), y = Math.Clamp((int)(v * image.PixelHeight), 0, image.PixelHeight - 1);
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return new Rgb(pixel[2], pixel[1], pixel[0]);
    }

    /// <summary>
    /// Number of pixels of a picture in BGRA whose hue lies within <paramref name="reach"/> degrees of
    /// <paramref name="hue"/>. Dark pixels and pixels with little colour are left out.
    /// </summary>
    private static int CountHue(byte[] bgra, double hue, double reach = 35)
    {
        int count = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), spread = max - Math.Min(r, Math.Min(g, b));
            if (max < 90 || spread < 0.3 * max) continue;
            double sector = max == r ? (g - b) / (double)spread : max == g ? (b - r) / (double)spread + 2 : (r - g) / (double)spread + 4;
            double apart = Math.Abs((sector * 60 + 360) % 360 - hue);
            if (Math.Min(apart, 360 - apart) <= reach) count++;
        }
        return count;
    }

    /// <summary>Number of light pixels with little colour in a picture in BGRA: the lines of the wireframe view.</summary>
    private static int CountLight(byte[] bgra)
    {
        int count = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), spread = max - Math.Min(r, Math.Min(g, b));
            if (max >= 128 && spread <= 0.3 * max) count++;
        }
        return count;
    }

    /// <summary>
    /// Number of pixels that differ between two pictures in BGRA by more than <paramref name="tolerance"/> in a
    /// colour channel. Every pixel counts when the pictures differ in size.
    /// </summary>
    private static int CountChanged(byte[] a, byte[] b, int tolerance = 12)
    {
        if (a.Length != b.Length) return Math.Max(a.Length, b.Length) / 4;
        int count = 0;
        for (int i = 0; i + 3 < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) > tolerance || Math.Abs(a[i + 1] - b[i + 1]) > tolerance || Math.Abs(a[i + 2] - b[i + 2]) > tolerance) count++;
        }
        return count;
    }

    private static bool Near(Rgb a, Rgb b, int tolerance) =>
        Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    private static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T element && element.Name == name) return element;
            if (FindByName<T>(child, name) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// Opens every page, walks through the steps of the Studio with generated files, saves screenshots, and exits
    /// with code 0 on success. Started with <c>--smoke-test &lt;folder&gt;</c>. Used by the build pipeline.
    /// </summary>
    private async void RunSmokeTest(Window window, MainViewModel main, string folder)
    {
        DispatcherUnhandledException += (_, e) =>
        {
            WriteSmokeResult(folder, "FAILED\n" + e.Exception);
            e.Handled = true;
            Shutdown(1);
        };
        void Fail(string message)
        {
            WriteSmokeResult(folder, "FAILED\n" + message);
            Shutdown(1);
        }
        try
        {
            var studio = main.Studio;
            Directory.CreateDirectory(folder);
            await Task.Delay(9000);
            foreach (var page in Enum.GetValues<AppPage>())
            {
                main.Page = page;
                await Task.Delay(900);
                Capture(window, Path.Combine(folder, $"{page}.png"));
            }

            // The App theme list on the Settings page: every look, the look of the app selected, and the open list.
            main.Page = AppPage.Settings;
            await Task.Delay(400);
            var themes = FindByName<ComboBox>(window, "ThemePicker");
            if (themes is null || themes.Items.Count != ThemeService.Looks.Count
                || themes.SelectedItem is not string shown || !ThemeService.Looks.Contains(shown) || !LookIsApplied(ThemeService.Default))
            {
                Fail($"The App theme list holds {themes?.Items.Count ?? 0} of {ThemeService.Looks.Count} looks, "
                    + $"shows {themes?.SelectedItem ?? "nothing"}; the applied look is {ThemeService.Current}, with its dictionaries last: {ThemeService.IsCustomActive}.");
                return;
            }
            themes.IsDropDownOpen = true;
            await Task.Delay(700);
            // The list is a window of its own, so it is drawn over the capture when it has opened.
            var themeList = (themes.Template.FindName("PART_Popup", themes) as Popup)?.Child as FrameworkElement;
            Capture(window, Path.Combine(folder, "Settings-themes.png"), themeList);
            themes.IsDropDownOpen = false;

            main.Page = AppPage.Studio;
            studio.Show3D = false;
            await Task.Delay(600);
            Capture(window, Path.Combine(folder, "Studio-texture.png"));
            // The frame of the window. The World of Skins look has a title bar in the content of the window and
            // none of the system; the Windows looks have the one of the system. The pictures of the screen show
            // the frame as the desktop draws it.
            // The window goes to the corner of the screen, so that the pictures of the screen show its top edge.
            window.Left = 0;
            window.Top = 0;
            await Task.Delay(600);
            string ownBar = OwnTitleBarFault(window);
            // The maximize button as Windows sees it. Windows 11 opens the snap layouts menu on the place a window
            // reports as its maximize button; the runner has no pointer, so the messages are sent to the window.
            string snap = SnapLayoutsFault(window);
            // The fonts. The World of Skins look sets its text in the Roboto files built into the app; the Windows
            // looks keep the font of Windows.
            string ownFont = BundledFontFault(window);
            ScreenShot.Save(Path.Combine(folder, "Screen-frame.png"));
            SettingsViewModel.ApplyTheme(ThemeService.WindowsLight);
            studio.Show3D = true;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-light.png"));
            ScreenShot.Save(Path.Combine(folder, "Screen-windows-light.png"));
            bool light = LookIsApplied(ThemeService.WindowsLight);
            string systemBar = SystemTitleBarFault(window);
            if (systemBar.Length == 0 && SnapLayouts.IsActive(window)) systemBar = "the maximize button of the app is still reported to Windows";
            string systemFont = SystemFontFault(window);
            SettingsViewModel.ApplyTheme(ThemeService.WindowsDark);
            await Task.Delay(1500);
            ScreenShot.Save(Path.Combine(folder, "Screen-windows-dark.png"));
            bool dark = LookIsApplied(ThemeService.WindowsDark);
            if (systemBar.Length == 0) systemBar = SystemTitleBarFault(window);
            SettingsViewModel.ApplyTheme(ThemeService.Default);
            await Task.Delay(800);
            if (!light || !dark || !LookIsApplied(ThemeService.Default))
            {
                Fail($"Windows light, Windows dark, and then the look of the app were applied: Windows light took effect {light}, Windows dark {dark}, "
                    + $"the look is now {ThemeService.Current}, theme mode {ThemeMode}, with its dictionaries last: {ThemeService.IsCustomActive}.");
                return;
            }
            if (ownBar.Length == 0) ownBar = OwnTitleBarFault(window);
            // Once more after the frame was taken off and set again: the frame reads the messages of the window too.
            if (snap.Length == 0) snap = SnapLayoutsFault(window);
            if (ownFont.Length == 0) ownFont = BundledFontFault(window);
            if (ownFont.Length > 0 || systemFont.Length > 0)
            {
                Fail($"The fonts failed. World of Skins look: {(ownFont.Length > 0 ? ownFont : "passed")}. "
                    + $"Windows light: {(systemFont.Length > 0 ? systemFont : "passed")}.");
                return;
            }
            // The maximize button of the title bar: the content stays inside the work area of the screen, and
            // the same button brings the window back. The button is pressed and released the way Windows tells
            // the window about it. The picture of the window shows it as it is drawn with the pointer over it.
            string maximized = "the title bar has no maximize button";
            if (FindByName<Button>(window, "MaximizeButton") is { } maximize)
            {
                PressMaximize(window, maximize);
                await Task.Delay(1500);
                maximized = window.WindowState == WindowState.Maximized ? MaximizedFault(window) : "the button did not maximize the window";
                SnapLayouts.SetHover(maximize, true);
                window.UpdateLayout();
                Capture(window, Path.Combine(folder, "Window-maximized.png"));
                ScreenShot.Save(Path.Combine(folder, "Screen-maximized.png"));
                PressMaximize(window, maximize);
                await Task.Delay(1200);
                if (maximized.Length == 0 && window.WindowState != WindowState.Normal) maximized = "the button did not restore the window";
                if (maximized.Length == 0 && ThemeService.GetFrameInset(window) != default) maximized = $"the restored window keeps the inset {ThemeService.GetFrameInset(window)}";
                SendMessage(new WindowInteropHelper(window).Handle, SnapLayouts.PointerLeaveMessage, IntPtr.Zero, IntPtr.Zero);
                if (maximized.Length == 0 && SnapLayouts.GetHover(maximize)) maximized = "the button is drawn with the pointer over it after the pointer left";
            }
            if (ownBar.Length > 0 || systemBar.Length > 0 || maximized.Length > 0 || snap.Length > 0)
            {
                Fail($"The frame of the window failed. World of Skins look: {(ownBar.Length > 0 ? ownBar : "passed")}. "
                    + $"Windows looks: {(systemBar.Length > 0 ? systemBar : "passed")}. Maximized: {(maximized.Length > 0 ? maximized : "passed")}. "
                    + $"Maximize button for the snap layouts menu: {(snap.Length > 0 ? snap : "passed")}.");
                return;
            }

            // The switch above the preview hides the skin. A built-in hull without a source texture turns plain grey.
            var skinImage = studio.Texture;
            studio.ShowSkin = false;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-bare.png"));
            bool greyHull = studio.Texture is { } hidden && !ReferenceEquals(hidden, skinImage) && IsBareHull(hidden);
            studio.ShowSkin = true;
            await Task.Delay(600);
            if (!greyHull || skinImage is null || !ReferenceEquals(studio.Texture, skinImage))
            {
                Fail($"Show skin did not hide and bring back the skin of a built-in hull: grey while hidden {greyHull}.");
                return;
            }

            string work = Path.Combine(Path.GetTempPath(), "WorldOfSkins-smoke");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);

            // One source texture without a model: areas by colour, then a pattern image for the painted areas.
            string sheet = Path.Combine(work, "hull_sheet.png");
            File.WriteAllBytes(sheet, Png.Encode(SmokeSheet()));
            if (!await studio.ImportTextureFileAsync(sheet))
            {
                Fail("The generated source texture did not load.");
                return;
            }
            studio.Step = StudioStep.Look;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-regions.png"));
            int regionCount = studio.AreaRows.Count, painted = studio.AreaRows.Count(r => r.IsPainted);
            // An area without a name of its own is called by its colour, and the hex value follows in its detail
            // line. The texture lies outside an unpacked game folder, so its path in res_mods is a guess.
            bool pathGuessed = studio.PathsNeedCheck;
            var customSection = FindByName<Expander>(window, "CustomAreasSection");
            bool customFolded = customSection is { IsVisible: true, IsExpanded: false };
            if (studio.AreaRows.Count == 0 || studio.AreaRows.Any(r => r.Title.StartsWith('#') || !r.Detail.Contains('#')) || !customFolded)
            {
                Fail("The area list failed. Areas are named by colour with the hex value in the detail line: "
                    + $"{string.Join(", ", studio.AreaRows.Select(r => $"{r.Title} ({r.Detail})"))}. "
                    + $"The section of the areas added by hand starts closed: {customFolded}.");
                return;
            }

            string pattern = Path.Combine(work, "hull_pattern.png");
            File.WriteAllBytes(pattern, Png.Encode(SmokePattern()));
            if (!await studio.AddPatternFileAsync(pattern) || studio.ImageItems.Count != 1
                || !studio.AreaRows.Any(r => r.Fill?.Kind == FillKind.Image))
            {
                Fail($"The pattern image did not become the fill of the painted areas. Images {studio.ImageItems.Count}.");
                return;
            }
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-pattern.png"));

            // Areas added by hand. A rectangle is drawn in the Texture view and takes an image fitted to it; a drag
            // moves it, a corner sizes it, a press beside it clears the selection. An area over the whole texture
            // takes a single colour and lies below the rectangle.
            {
                bool was3D = studio.Show3D;
                string art = Path.Combine(work, "area_art.png");
                File.WriteAllBytes(art, Png.Encode(SmokeEmblem()));
                studio.AddWholeAreaCommand.Execute(null);
                int whole = studio.SelectedArea;
                bool wholeAdded = studio.CustomAreaRows.Count == 1 && studio.CustomAreaRows[0].Title == "Whole texture";
                window.UpdateLayout();
                // The section of the areas added by hand opens with the first of them.
                wholeAdded = wholeAdded && customSection is { IsExpanded: true };
                if (wholeAdded)
                {
                    var wholeRow = studio.CustomAreaRows[0];
                    wholeRow.Fill = wholeRow.Options[^1];
                    wholeRow.Tint = new Rgb(30, 110, 60);
                }
                studio.IsDrawingArea = true;
                bool armed = studio.IsDrawingArea && studio.ShowFlat;
                bool drawing = studio.GrabArea(0.125, 0.125);
                studio.DragArea(0.3, 0.2);
                studio.DragArea(0.375, 0.375);
                studio.EndAreaDrag();
                int drawn = studio.SelectedArea;
                var box = drawn >= 0 ? studio.Recipe.Areas[drawn].Bounds() : default;
                bool drew = armed && drawing && !studio.IsDrawingArea && drawn == whole + 1 && studio.CustomAreaRows.Count == 2
                    && Math.Abs(box.X - 0.125) < 0.003 && Math.Abs(box.Y - 0.125) < 0.003 && Math.Abs(box.Width - 0.25) < 0.003 && Math.Abs(box.Height - 0.25) < 0.003;
                bool imageSet = drew && await studio.SetAreaImageAsync(drawn, art) && studio.ImageItems.Count == 2
                    && studio.CustomAreaRows[1] is { IsImage: true, Placing: AreaRow.PlaceStretch, KeepDetail: false };
                // Move by a drag inside, then size by the lower right corner.
                bool inside = studio.GrabArea(0.2, 0.2);
                studio.DragArea(0.45, 0.4);
                studio.EndAreaDrag();
                box = drawn >= 0 ? studio.Recipe.Areas[drawn].Bounds() : default;
                bool movedArea = inside && Math.Abs(box.X - 0.375) < 0.003 && Math.Abs(box.Y - 0.325) < 0.003 && Math.Abs(box.Width - 0.25) < 0.003;
                bool corner = studio.GrabArea(0.625, 0.575);
                studio.DragArea(0.875, 0.825);
                studio.EndAreaDrag();
                box = drawn >= 0 ? studio.Recipe.Areas[drawn].Bounds() : default;
                bool sized = corner && Math.Abs(box.X - 0.375) < 0.003 && Math.Abs(box.Width - 0.5) < 0.003 && Math.Abs(box.Height - 0.5) < 0.003;
                // The pixel boxes of the row follow the drag, and a value typed into one sets the rectangle.
                var areaRow = studio.CustomAreaRows.Count == 2 ? studio.CustomAreaRows[1] : null;
                bool boxes = areaRow is not null && areaRow.PixelLeft == (int)Math.Round(0.375 * studio.SourceWidth)
                    && areaRow.PixelWidth == (int)Math.Round(0.5 * studio.SourceWidth);
                if (areaRow is not null) areaRow.PixelTop = (int)Math.Round(0.375 * studio.SourceHeight);
                box = drawn >= 0 ? studio.Recipe.Areas[drawn].Bounds() : default;
                boxes = boxes && Math.Abs(box.Y - 0.375) < 0.003 && Math.Abs(box.Height - 0.5) < 0.003;
                bool besideArea = !studio.GrabArea(0.05, 0.95) && studio.SelectedArea == -1;
                studio.EndAreaDrag();
                studio.SelectArea(drawn);
                FindByName<ItemsControl>(window, "CustomAreaList")?.BringIntoView();
                await Task.Delay(2500);
                Capture(window, Path.Combine(folder, "Studio-areas.png"));
                // The image is a red disc with a dark bar on white: its centre is the centre of the rectangle, and
                // its white corner the corner. Outside the rectangle the single colour of the whole texture shows.
                var texture = studio.Texture;
                var centre = texture is null ? default : PixelAt(texture, 0.625, 0.625);
                var cornerColor = texture is null ? default : PixelAt(texture, 0.39, 0.39);
                var outside = texture is null ? default : PixelAt(texture, 0.15, 0.15);
                bool painted2 = Near(centre, new Rgb(24, 28, 36), 14) && Near(cornerColor, new Rgb(255, 255, 255), 6) && Near(outside, new Rgb(30, 110, 60), 3);
                // The same square image kept in its proportions, in a rectangle twice as wide as it is high: it sits
                // in the middle, and the single colour of the whole texture shows beside it inside the rectangle.
                // Repeated, the image is no longer drawn once.
                bool inside2 = false, repeated = false;
                Rgb insideCentre = default, insideCorner = default, insideSide = default;
                if (studio.CustomAreaRows.Count == 2 && studio.CustomAreaRows[1] is { } shaped)
                {
                    shaped.PixelHeight = (int)Math.Round(0.25 * studio.SourceHeight);
                    shaped.Placing = AreaRow.PlaceInside;
                    await Task.Delay(2500);
                    Capture(window, Path.Combine(folder, "Studio-areas-inside.png"));
                    texture = studio.Texture;
                    insideCentre = texture is null ? default : PixelAt(texture, 0.625, 0.5);
                    insideCorner = texture is null ? default : PixelAt(texture, 0.51, 0.39);
                    insideSide = texture is null ? default : PixelAt(texture, 0.42, 0.5);
                    inside2 = studio.Recipe.Areas[drawn] is { Fit: true, KeepShape: true }
                        && Near(insideCentre, new Rgb(24, 28, 36), 14) && Near(insideCorner, new Rgb(255, 255, 255), 6)
                        && Near(insideSide, new Rgb(30, 110, 60), 3);
                    shaped.Placing = AreaRow.PlaceRepeat;
                    repeated = studio.Recipe.Areas[drawn] is { Fit: false } && shaped is { Fit: false, KeepShape: false };
                }
                studio.RemoveArea(drawn);
                studio.RemoveArea(whole);
                bool removed = studio.CustomAreaRows.Count == 0 && studio.Recipe.Areas.All(a => !a.Custom);
                studio.Show3D = was3D;
                if (!wholeAdded || !drew || !imageSet || !movedArea || !sized || !boxes || !besideArea || !painted2 || !inside2 || !repeated || !removed)
                {
                    Fail($"Areas added by hand failed. Whole texture added: {wholeAdded}. Rectangle drawn: {drew} (armed {armed}, drag started {drawing}). "
                        + $"Image set: {imageSet}. Moved: {movedArea}. Sized by a corner: {sized}. Pixel boxes: {boxes}. Press beside clears the selection: {besideArea}. "
                        + $"Painted: {painted2} (centre {centre}, corner {cornerColor}, outside {outside}). "
                        + $"Kept in its proportions: {inside2} (centre {insideCentre}, corner {insideCorner}, beside {insideSide}). Repeated: {repeated}. Removed: {removed}.");
                    return;
                }
                await Task.Delay(1500);
            }

            // A coloured test grid is not a game texture: it is refused, and the texture of the skin stays.
            {
                var rainbow = new PixelBuffer(256, 256);
                for (int i = 0; i < 256 * 256; i++)
                {
                    int cell = (i % 256 / 32 + i / 256 / 32) % 3;
                    rainbow.Data[i * 4] = (byte)(cell == 0 ? 255 : 0); rainbow.Data[i * 4 + 1] = (byte)(cell == 1 ? 255 : 0);
                    rainbow.Data[i * 4 + 2] = (byte)(cell == 2 ? 255 : 0); rainbow.Data[i * 4 + 3] = 255;
                }
                string grid = Path.Combine(work, "grid_sheet.png");
                File.WriteAllBytes(grid, Png.Encode(rainbow));
                string? kept = studio.Recipe.BaseTexturePath;
                if (await studio.ImportTextureFileAsync(grid) || studio.Recipe.BaseTexturePath != kept || studio.Recipe.SheetCount != 1)
                {
                    Fail($"A coloured test grid was taken as a texture: {studio.Recipe.BaseTexturePath}, {studio.Recipe.SheetCount} textures.");
                    return;
                }
                // The message about the refused file stays open until it is closed.
                main.NoticeOpen = false;

                // The colour mask of a camouflage carries the name of the ship and is not a texture to paint on.
                string mask = Path.Combine(work, "JSC901_SmokeShip_1945_camo_01.dds");
                File.WriteAllBytes(mask, Dds.Encode(rainbow, DdsFormat.Bc1, true));
                if (await studio.ImportTextureFileAsync(mask) || studio.Recipe.BaseTexturePath != kept || studio.Recipe.SheetCount != 1
                    || !main.NoticeOpen)
                {
                    Fail($"The mask of a camouflage was taken as a texture, or refused without a message: {studio.Recipe.BaseTexturePath}, "
                        + $"{studio.Recipe.SheetCount} textures, message shown {main.NoticeOpen}.");
                    return;
                }
                main.NoticeOpen = false;
            }

            // A stamp with a white background, and a colour grade, on the same texture.
            string emblem = Path.Combine(work, "emblem.png");
            File.WriteAllBytes(emblem, Png.Encode(SmokeEmblem()));
            if (!await studio.AddStampFileAsync(emblem))
            {
                Fail("The generated stamp image did not load.");
                return;
            }
            // A press beside the stamp clears the selection and moves nothing. A press on the stamp selects it,
            // and the drag keeps its distance to the pointer. Undo and redo step over the drag as a whole.
            var placed = studio.StampItems[^1];
            bool beside = studio.GrabStamp(0.9, 0.9);
            studio.DragStamp(0.7, 0.7);
            studio.EndStampDrag();
            bool stayed = !beside && !studio.HasActiveStamp && Math.Abs(placed.X - 0.5) < 1e-6 && Math.Abs(placed.Y - 0.5) < 1e-6;
            bool grabbed = studio.GrabStamp(0.51, 0.5);
            studio.DragStamp(0.41, 0.4);
            studio.DragStamp(0.31, 0.3);
            studio.EndStampDrag();
            bool moved = grabbed && placed.IsActive && Math.Abs(placed.X - 0.3) < 1e-6 && Math.Abs(placed.Y - 0.3) < 1e-6;
            bool undone = studio.UndoStamps() && Math.Abs(studio.StampItems[^1].X - 0.5) < 1e-6;
            bool redone = studio.RedoStamps() && Math.Abs(studio.StampItems[^1].X - 0.3) < 1e-6;
            placed = studio.StampItems[^1];
            placed.Locked = true;
            bool locked = !studio.GrabStamp(0.3, 0.3);
            placed.Locked = false;
            if (!stayed || !moved || !undone || !redone || !locked)
            {
                Fail($"Stamp editing in the Texture view failed. Press beside the stamp left it alone: {stayed}. Drag moved it: {moved}. "
                    + $"Undo: {undone}. Redo: {redone}. A locked stamp is passed over: {locked}.");
                return;
            }
            studio.GrabStamp(0.3, 0.3);
            studio.EndStampDrag();
            studio.Recipe.Saturation = 1.3;
            studio.Recipe.Gamma = 0.8;
            studio.Step = StudioStep.Placement;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-stamps.png"));
            // The selected stamp shows its controls. With no stamp selected the list holds one row for each stamp
            // and a line that asks for a selection.
            {
                bool controlsShown = FindByName<StackPanel>(window, "StampControls") is { IsVisible: true } && !studio.StampsWaitForSelection;
                studio.DeselectStamp();
                await Task.Delay(800);
                bool controlsFolded = FindByName<StackPanel>(window, "StampControls") is { IsVisible: false } && studio.StampsWaitForSelection;
                Capture(window, Path.Combine(folder, "Studio-stamps-list.png"));
                studio.StampItems[^1].ActivateCommand.Execute(null);
                await Task.Delay(400);
                bool controlsBack = FindByName<StackPanel>(window, "StampControls") is { IsVisible: true } && studio.StampItems[^1].IsActive;
                if (!controlsShown || !controlsFolded || !controlsBack)
                {
                    Fail($"The stamp list failed. Controls of the selected stamp shown: {controlsShown}. Hidden with no stamp selected: {controlsFolded}. "
                        + $"Shown again after a click on the row: {controlsBack}.");
                    return;
                }
            }

            // A ship as it comes out of the game files: two textures in an unpacked folder, a model in the models
            // folder that is picked by the texture names, a pattern image, and a stamp image, added in one go.
            studio.NewSkin();
            const string ship = "JSC901_SmokeShip_1945";
            string relativeFolder = "content/gameplay/japan/ship/cruiser/textures";
            string textures = Path.Combine(work, "unpacked", relativeFolder.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(textures);
            var hullSheet = SmokeSheet(1024);
            var houseSheet = SmokeHouseSheet();
            var originals = new Dictionary<string, long>();
            foreach (var (name, image) in new[] { (ship + "_a", hullSheet), (ship + "_DeckHouse_a", houseSheet) })
            {
                foreach (var (extension, bytes) in GameTextureSet.BuildSynthetic(image, DdsFormat.Bc1))
                {
                    File.WriteAllBytes(Path.Combine(textures, name + extension), bytes);
                    originals[$"{relativeFolder}/{name}{extension}"] = bytes.LongLength;
                }
            }
            // The gloss and metal map and the normal map of the hull, next to its color texture. A build writes them
            // only once an area changes them.
            var mapOriginals = new Dictionary<string, byte[]>();
            foreach (var (extension, bytes) in GameTextureSet.BuildSynthetic(SmokeMap(1024, 90, 40), DdsFormat.Bc1))
                mapOriginals[$"{relativeFolder}/{ship}_mg{extension}"] = bytes;
            foreach (var (extension, bytes) in SmokeBc7Group(SmokeMap(1024, 128, 128)))
                mapOriginals[$"{relativeFolder}/{ship}_n{extension}"] = bytes;
            foreach (var (relative, bytes) in mapOriginals)
                File.WriteAllBytes(Path.Combine(work, "unpacked", relative.Replace('/', Path.DirectorySeparatorChar)), bytes);
            string models = Path.Combine(work, "Models");
            Directory.CreateDirectory(models);
            File.WriteAllBytes(Path.Combine(models, "SmokeShip.glb"),
                SmokeModel(Png.Encode(hullSheet), ship, Png.Encode(houseSheet), ship + "_DeckHouse"));
            await studio.SetModelsFolderAsync(models, remember: false);
            await studio.AddFilesAsync([Path.Combine(work, "unpacked"), pattern, emblem]);
            await Task.Delay(4000);
            if (studio.Recipe.SheetCount != 2 || !studio.HasCustomModel || studio.SelectedModelFile?.Name != "SmokeShip"
                || studio.SkinTarget != ship || studio.ExtraSkins.Count != 1 || studio.ImageItems.Count != 1 || studio.StampItems.Count != 1)
            {
                Fail("The dropped files were not sorted as expected. "
                    + $"Textures {studio.Recipe.SheetCount}, models {studio.ModelFiles.Count}, selected {studio.SelectedModelFile?.Name}, "
                    + $"skin target {studio.SkinTarget}, other textures shown {studio.ExtraSkins.Count}, pattern images {studio.ImageItems.Count}, "
                    + $"stamps {studio.StampItems.Count}.");
                return;
            }
            // The model file holds a third box around the hull, with the material of an armour model.
            if (studio.Model.VisibleTriangleCount != 24 || studio.Model.TriangleCount != 36
                || studio.Model.Parts.Any(part => part.Hidden != (part.Material is { } material && GltfLoader.IsArmor(material))))
            {
                Fail($"The armour box of the generated model was not hidden: {studio.Model.VisibleTriangleCount} of "
                    + $"{studio.Model.TriangleCount} triangles shown, 24 of 36 expected.");
                return;
            }
            var picker = FindByName<ComboBox>(window, "SheetPicker");
            if (picker is null || picker.SelectedIndex != 0 || !picker.IsVisible)
            {
                Fail($"The list above the preview does not show the texture being edited: index {picker?.SelectedIndex}, visible {picker?.IsVisible}.");
                return;
            }
            // On the deck, where the stamp shows from above.
            studio.MoveActiveStamp(0.75, 0.67);
            studio.Step = StudioStep.Files;
            await Task.Delay(3000);
            Capture(window, Path.Combine(folder, "Studio-files.png"));
            // Settings hides the explanations under the headings of the Studio and brings them back.
            {
                var filesHelp = FindByName<TextBlock>(window, "FilesHelp");
                bool helpShown = filesHelp is { IsVisible: true } && studio.ShowHelp;
                main.SettingsPage.StudioHelp = false;
                await Task.Delay(800);
                bool helpHidden = filesHelp is { IsVisible: false } && !studio.ShowHelp;
                Capture(window, Path.Combine(folder, "Studio-files-short.png"));
                main.SettingsPage.StudioHelp = true;
                await Task.Delay(400);
                bool helpBack = filesHelp is { IsVisible: true } && studio.ShowHelp;
                if (!helpShown || !helpHidden || !helpBack)
                {
                    Fail($"The explanations of the Studio failed. Shown at first: {helpShown}. Hidden by the setting: {helpHidden}. Shown again: {helpBack}.");
                    return;
                }
            }

            // The mesh list of the model: hull, deckhouse, and the hidden armour box. A click in the middle of the
            // preview meets a shown mesh. With the deckhouse hidden too, the cleaned model file holds the hull alone.
            // The list is in a section that starts closed, as is the section of the models folder. The mesh
            // section opens when a mesh is selected the way a click on the ship selects it.
            bool folded = !studio.MeshesOpen && FindByName<Expander>(window, "MeshSection") is { IsVisible: true, IsExpanded: false }
                && FindByName<Expander>(window, "ModelOptionsSection") is { IsVisible: true, IsExpanded: false };
            var viewport = FindByName<Controls.ShipViewport>(window, "Viewport");
            var meshes = studio.MeshItems;
            int clicked = viewport is null ? -2 : viewport.PartAt(new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2));
            studio.SelectMeshOfPart(1);
            await Task.Delay(600);
            var meshList = FindByName<ListBox>(window, "MeshList");
            bool listed = meshes.Count == 3 && meshes.Select(m => m.Shown).SequenceEqual([true, true, false]) && meshes[2].Info.Armor
                && meshes.All(m => m.Info.DuplicateOf is null) && folded && studio.MeshesOpen && meshList is { IsVisible: true };
            bool selected = listed && ReferenceEquals(studio.SelectedMesh, meshes[1]) && ReferenceEquals(studio.HighlightedPart, studio.Model.Parts[1]);
            meshList?.BringIntoView();
            await Task.Delay(1500);
            Capture(window, Path.Combine(folder, "Studio-meshes.png"));
            if (listed) meshes[1].Shown = false;
            string cleanedPath = Path.Combine(work, "SmokeShip_cleaned.glb");
            bool cleanedSaved = listed && studio.Model.VisibleTriangleCount == 12 && await studio.SaveCleanedModelAsync(cleanedPath);
            var cleanedModel = cleanedSaved ? GltfLoader.Load(cleanedPath, ImageIO.DecodeModelImage) : null;
            bool cleaned = cleanedModel is { Parts.Count: 1, TriangleCount: 12 } && cleanedModel.Materials.Single().Name == "Hull"
                && File.Exists(Path.Combine(work, "SmokeShip_cleaned.removed.txt"))
                && new FileInfo(cleanedPath).Length < new FileInfo(Path.Combine(models, "SmokeShip.glb")).Length;
            await Task.Delay(1200);
            Capture(window, Path.Combine(folder, "Studio-meshes-hidden.png"));
            if (listed) meshes[1].Shown = true;
            studio.SelectedMesh = null;
            if (!listed || clicked is not (0 or 1) || !selected || !cleanedSaved || !cleaned)
            {
                Fail($"The mesh list failed. Sections start closed: {folded}. Three meshes listed with the armour box hidden, in the opened section: {listed} ({meshes.Count} listed, open {studio.MeshesOpen}). "
                    + $"Part under the middle of the preview: {clicked}. Selected and highlighted: {selected}. "
                    + $"Cleaned model saved: {cleanedSaved}. It holds the hull alone and is smaller: {cleaned}.");
                return;
            }

            // The two views of the mesh list that change the preview only: a colour per mesh, and the triangles as
            // lines. Each is read back from the picture the viewport drew, alone, together, and with a selected
            // mesh. Turned off, the textured picture returns, and the skin is the one from before.
            var colorCheck = FindByName<CheckBox>(window, "ColorPerMeshCheck");
            var wireCheck = FindByName<CheckBox>(window, "WireframeCheck");
            colorCheck?.BringIntoView();
            main.NoticeOpen = false;
            await Task.Delay(1500);
            string recipeBefore = studio.Recipe.ToJson();
            var textureBefore = studio.Texture;
            async Task<byte[]> ViewportPicture()
            {
                await Task.Delay(1500);
                return viewport?.Snapshot() is { } picture ? picture.Pixels : [];
            }
            var textured = await ViewportPicture();
            int frame = Math.Max(1, textured.Length / 4);
            double Share(int pixels) => pixels * 100.0 / frame;
            double hullHue = MeshColors.HueOf(0), houseHue = MeshColors.HueOf(1), armourHue = MeshColors.HueOf(2);
            const double tintHue = 216;

            studio.ColorPerMesh = true;
            var colored = await ViewportPicture();
            Capture(window, Path.Combine(folder, "Studio-mesh-colours.png"));
            bool colorSwitch = colorCheck is { IsVisible: true, IsChecked: true } && wireCheck is { IsVisible: true, IsChecked: false }
                && viewport is { MeshColors: true, Wireframe: false };
            double colorChanged = Share(CountChanged(textured, colored));
            double hullShare = Share(CountHue(colored, hullHue)), houseShare = Share(CountHue(colored, houseHue));
            double houseBefore = Share(CountHue(textured, houseHue)), armourShare = Share(CountHue(colored, armourHue));
            bool colorsDrawn = colorChanged >= 1 && hullShare >= 0.5 && houseShare >= 0.2 && houseBefore < houseShare / 4
                && armourShare < hullShare / 10;
            studio.SelectMeshOfPart(1);
            var coloredSelected = await ViewportPicture();
            Capture(window, Path.Combine(folder, "Studio-mesh-colours-selected.png"));
            double colorTint = Share(CountHue(coloredSelected, tintHue)) - Share(CountHue(colored, tintHue));
            studio.SelectedMesh = null;

            studio.Wireframe = true;
            var coloredLines = await ViewportPicture();
            Capture(window, Path.Combine(folder, "Studio-mesh-wireframe-colours.png"));
            double hullLines = Share(CountHue(coloredLines, hullHue)), houseLines = Share(CountHue(coloredLines, houseHue));
            bool bothDrawn = hullLines >= 0.02 && hullLines < hullShare / 3 && houseLines >= 0.01 && houseLines < houseShare / 2;

            studio.ColorPerMesh = false;
            var lines = await ViewportPicture();
            bool wireSwitch = colorCheck is { IsChecked: false } && wireCheck is { IsChecked: true } && viewport is { MeshColors: false, Wireframe: true };
            double wireChanged = Share(CountChanged(textured, lines)), lineShare = Share(CountLight(lines));
            bool linesDrawn = wireChanged >= 0.5 && lineShare >= 0.02 && lineShare < (hullShare + houseShare) / 2
                && Share(CountHue(lines, hullHue)) < hullLines / 4;
            studio.SelectMeshOfPart(1);
            var linesSelected = await ViewportPicture();
            Capture(window, Path.Combine(folder, "Studio-mesh-wireframe.png"));
            double lineTint = Share(CountHue(linesSelected, tintHue)) - Share(CountHue(lines, tintHue));
            studio.SelectedMesh = null;

            studio.Wireframe = false;
            var restored = await ViewportPicture();
            double restoredChanged = Share(CountChanged(textured, restored));
            bool skinKept = studio.Recipe.ToJson() == recipeBefore && ReferenceEquals(studio.Texture, textureBefore)
                && studio.Model.VisibleTriangleCount == 24;
            // The views belong to the Files step: the other steps show the skin whatever the switches say.
            studio.ColorPerMesh = studio.Wireframe = true;
            studio.Step = StudioStep.Look;
            await Task.Delay(600);
            bool filesOnly = viewport is { MeshColors: false, Wireframe: false } && !studio.PreviewMeshColors && !studio.PreviewWireframe;
            studio.ColorPerMesh = studio.Wireframe = false;
            studio.Step = StudioStep.Files;
            await Task.Delay(600);
            if (textured.Length == 0 || !colorSwitch || !colorsDrawn || colorTint < 0.1 || !bothDrawn || !wireSwitch || !linesDrawn
                || lineTint < 0.03 || restoredChanged > 0.2 || !skinKept || !filesOnly)
            {
                Fail($"The views of the mesh list failed. Picture of the viewport: {textured.Length / 4} pixels. "
                    + $"Colour per mesh: switch and viewport set {colorSwitch}; {colorChanged:0.00}% of the picture changed, "
                    + $"{hullShare:0.00}% in the colour of the hull, {houseShare:0.00}% in the colour of the deckhouse ({houseBefore:0.00}% before), "
                    + $"{armourShare:0.00}% in the colour of the hidden armour box; the selected mesh added {colorTint:0.00}% in the tint. "
                    + $"Both views: {hullLines:0.00}% and {houseLines:0.00}% in the two colours, as lines {bothDrawn}. "
                    + $"Wireframe: switch and viewport set {wireSwitch}; {wireChanged:0.00}% changed, {lineShare:0.00}% light lines, drawn {linesDrawn}; "
                    + $"the selected mesh added {lineTint:0.00}% in the tint. Turned off: {restoredChanged:0.00}% differs from the textured picture, "
                    + $"skin unchanged {skinKept}. Off outside the Files step: {filesOnly}.");
                return;
            }
            string meshViews = $"mesh colours {hullShare:0.0}% and {houseShare:0.0}% of the preview, wireframe {lineShare:0.00}%, {restoredChanged:0.00}% differs after";

            // A model saved by another tool can lose its image names. Its textures then take the textures of the
            // skin by their pictures, and each image keeps its own entry although the materials share a name.
            // As in a ship export, the images of this model are the game textures themselves.
            string plainPath = Path.Combine(work, "SmokeShip_plain.glb");
            byte[] Exported(string name) =>
                Png.Encode(Dds.Decode(File.ReadAllBytes(GameTextureSet.LargestSibling(Path.Combine(textures, name + ".dds")))));
            File.WriteAllBytes(plainPath, SmokeModel(Exported(ship + "_a"), ship, Exported(ship + "_DeckHouse_a"), ship + "_DeckHouse", named: false));
            await studio.AddFilesAsync([plainPath]);
            await Task.Delay(2500);
            var plainLabels = studio.SheetItems.Select(item => item.ModelLabel).ToList();
            bool byPicture = studio.HasCustomModel && studio.SkinTargets.SequenceEqual(["Ship · image 1", "Ship · image 2"])
                && plainLabels.SequenceEqual([
                    "Shown on the model as Ship · image 1, matched by its picture",
                    "Shown on the model as Ship · image 2, matched by its picture"])
                && studio.ExtraSkins.Count == 1;
            Capture(window, Path.Combine(folder, "Studio-model-plain.png"));
            await studio.AddFilesAsync([Path.Combine(models, "SmokeShip.glb")]);
            await Task.Delay(2500);
            main.NoticeOpen = false;
            var namedLabels = studio.SheetItems.Select(item => item.ModelLabel).ToList();
            bool byName = namedLabels.SequenceEqual([$"Shown on the model as {ship}", $"Shown on the model as {ship}_DeckHouse"])
                && studio.ExtraSkins.Count == 1 && studio.SelectedModelFile?.Name == "SmokeShip";
            if (!byPicture || !byName)
            {
                Fail($"A model without image names did not take the textures by their pictures: {byPicture} "
                    + $"(entries: {string.Join(", ", studio.SkinTargets)}; labels: {string.Join(" | ", plainLabels)}). "
                    + $"The model with names took them by name again: {byName} ({string.Join(" | ", namedLabels)}).");
                return;
            }
            studio.Step = StudioStep.Look;
            await Task.Delay(1500);
            Capture(window, Path.Combine(folder, "Studio-model.png"));

            // The textures of this ship have no profile, so their areas come from the model: the grey of the hull
            // sides is painted above the waterline and kept below it, and the deck is an area of its own. The
            // areas can be found by colour instead, and taken from the model again.
            string areasByModel;
            {
                bool Follows() => studio.AreasFollowModel
                    && studio.AreaRows.Any(r => r.Title == "Hull sides" && r.IsPainted && r.Fill.Kind == FillKind.Image)
                    && studio.AreaRows.Any(r => r.Title == "Decks" && !r.IsPainted)
                    && studio.AreaRows.Any(r => r.Title.StartsWith("Underwater hull", StringComparison.Ordinal))
                    && studio.AreaRows.Where(r => r.Title.StartsWith("Underwater hull", StringComparison.Ordinal)).All(r => !r.IsPainted);
                bool followed = Follows() && FindByName<StackPanel>(window, "AreaSource") is { IsVisible: true }
                    && studio.AreasNote.StartsWith("The areas follow", StringComparison.Ordinal)
                    && studio.CanFindAreasByColor && !studio.CanTakeAreasFromModel;
                areasByModel = string.Join(", ", studio.AreaRows.Select(r => $"{r.Title} ({(r.IsPainted ? "painted" : "kept")})"));
                var house = studio.Recipe.SheetAt(1).Regions;
                bool houseFollows = house.Any(r => r.Surface == ShipSurface.Structures && r.Paint && r.Fill == FillKind.Image)
                    && !house.Any(r => r.Paint && r.Color.Luma < 0.3);
                studio.AreasByColorCommand.Execute(null);
                await Task.Delay(2000);
                main.NoticeOpen = false;
                bool byColor = !studio.AreasFollowModel && studio.CanTakeAreasFromModel && !studio.CanFindAreasByColor
                    && studio.AreaRows.Count > 0 && studio.AreaRows.All(r => r.Detail.Contains('#'));
                string areasByColor = string.Join(", ", studio.AreaRows.Select(r => r.Title));
                // The pictures show the note on the source of the areas with its button, and the rows below it.
                FindByName<StackPanel>(window, "AreaSource")?.BringIntoView();
                await Task.Delay(500);
                Capture(window, Path.Combine(folder, "Studio-areas-by-color.png"));
                studio.AreasFromModelCommand.Execute(null);
                await Task.Delay(2000);
                main.NoticeOpen = false;
                bool again = Follows();
                FindByName<StackPanel>(window, "AreaSource")?.BringIntoView();
                await Task.Delay(500);
                Capture(window, Path.Combine(folder, "Studio-areas-by-model.png"));
                if (!followed || !houseFollows || !byColor || !again)
                {
                    Fail($"The areas of a texture did not follow the model. Hull texture with the model: {followed} ({areasByModel}; note: {studio.AreasNote}). "
                        + $"Deckhouse texture: {houseFollows} ({string.Join(", ", house.Select(r => $"{r.Label ?? r.Color.ToHex()} {(r.Paint ? "painted" : "kept")}"))}). "
                        + $"Found by color on request: {byColor} ({areasByColor}). Taken from the model again: {again}.");
                    return;
                }
            }

            // The fixed camera positions of the preview without the sea, then the same ship at sea.
            foreach (var preset in new[] { Controls.ViewPreset.Side, Controls.ViewPreset.Top, Controls.ViewPreset.Bow })
            {
                studio.RequestView(preset);
                await Task.Delay(1500);
                Capture(window, Path.Combine(folder, $"Studio-view-{preset}.png"));
            }
            bool water = studio.ShowWater;
            studio.ShowWater = true;
            studio.RequestView(Controls.ViewPreset.Quarter);
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-sea.png"));
            studio.ShowWater = water;
            studio.RequestView(Controls.ViewPreset.Quarter);
            await Task.Delay(800);

            // With the skin hidden, no texture of the skin is on the model, and it shows the images stored in it.
            studio.ShowSkin = false;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-model-bare.png"));
            bool modelBare = studio.PreviewSkinTarget is null && studio.ExtraSkins.Count == 0;
            studio.ShowSkin = true;
            await Task.Delay(1500);
            if (!modelBare || studio.PreviewSkinTarget != ship || studio.ExtraSkins.Count != 1)
            {
                Fail("Show skin did not hide and bring back the skin on the model: "
                    + $"hidden {modelBare}, skin target {studio.PreviewSkinTarget}, other textures shown {studio.ExtraSkins.Count}.");
                return;
            }

            // The stamp is centred on the port side and reaches over the starboard side's area of the texture.
            int hullParts = studio.IslandCount;
            studio.StampItems[^1].Size = 0.3;
            studio.MoveActiveStamp(0.3, 0.2);
            studio.Step = StudioStep.Placement;
            studio.Show3D = false;
            await Task.Delay(3000);
            Capture(window, Path.Combine(folder, "Studio-clip.png"));
            studio.SelectSheet(1);
            await Task.Delay(2500);
            int houseParts = studio.IslandCount;
            if (picker.SelectedIndex != 1)
            {
                Fail($"The list above the preview shows index {picker.SelectedIndex} after the deckhouse texture was selected.");
                return;
            }
            if (hullParts != 4 || houseParts != 2 || studio.SkinTarget != ship + "_DeckHouse")
            {
                Fail($"The generated model has 4 hull parts and 2 deckhouse parts; {hullParts} and {houseParts} were found. Skin target {studio.SkinTarget}.");
                return;
            }
            // An image fitted to a quarter of the deckhouse texture, to be found in the built file.
            int houseArea = studio.AddArea(0.5, 0.5, 0.5, 0.5);
            if (houseArea < 0 || !await studio.SetAreaImageAsync(houseArea, pattern) || studio.ImageItems.Count != 1)
            {
                Fail($"An area with an image was not added to the deckhouse texture: area {houseArea}, pattern images {studio.ImageItems.Count}.");
                return;
            }
            studio.SelectSheet(0);
            studio.Show3D = true;

            // Build: a folder and a ZIP, each with res_mods and every file of both textures at its original size.
            studio.Step = StudioStep.Build;
            string output = Path.Combine(work, "out");
            string zip = Path.Combine(work, "smoke_res_mods.zip");
            // The build bar: its first value, whether a value went back, and one capture at the first step past the start.
            string? buildStep = null;
            double firstProgress = -1, lastProgress = -1;
            bool backwards = false;
            void WatchBuild(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(StudioViewModel.BuildStatus) || !studio.IsBuilding) return;
                if (firstProgress < 0) firstProgress = studio.BuildProgress;
                backwards |= studio.BuildProgress < lastProgress;
                lastProgress = studio.BuildProgress;
                if (buildStep is not null || studio.BuildProgress <= 0) return;
                buildStep = studio.BuildStatus;
                window.UpdateLayout();
                Capture(window, Path.Combine(folder, "Studio-building.png"));
            }
            studio.PropertyChanged += WatchBuild;
            bool savedFolder = await studio.BuildToFolderAsync(output);
            studio.PropertyChanged -= WatchBuild;
            if (!savedFolder || !await studio.BuildZipAsync(zip))
            {
                Fail("The build did not finish.\n" + studio.BuildLog);
                return;
            }
            if (buildStep is null || !buildStep.StartsWith("Texture ", StringComparison.Ordinal) || firstProgress != 0 || backwards
                || studio.IsBuilding || studio.BuildProgress < 1)
            {
                Fail($"The build bar starts at 0, names the texture being built, never goes back, and ends full and hidden. "
                    + $"First value {firstProgress:0.00}, step captured: {buildStep ?? "none"}, went back {backwards}, "
                    + $"still building {studio.IsBuilding}, last value {studio.BuildProgress:0.00}.");
                return;
            }
            foreach (var (relative, length) in originals)
            {
                var written = new FileInfo(Path.Combine(output, "res_mods", relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!written.Exists || written.Length != length)
                {
                    Fail($"{relative}: expected {length} bytes in the output folder, found {(written.Exists ? written.Length : 0)}.\n" + studio.BuildLog);
                    return;
                }
            }
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                var entries = archive.Entries.ToDictionary(e => e.FullName, e => e.Length);
                if (entries.Count != originals.Count || originals.Any(o => !entries.TryGetValue("res_mods/" + o.Key, out long length) || length != o.Value))
                {
                    Fail($"The ZIP holds {string.Join(", ", entries.Keys)}; expected {string.Join(", ", originals.Keys)} below res_mods.");
                    return;
                }
            }
            // The built file of the deckhouse texture holds the fitted image: a navy band of the pattern
            // image at this place, and the grey paint of the texture outside the rectangle.
            var builtHouse = Dds.Decode(File.ReadAllBytes(Path.Combine(output, "res_mods",
                relativeFolder.Replace('/', Path.DirectorySeparatorChar), ship + "_DeckHouse_a.dds")));
            Rgb BuiltAt(double u, double v)
            {
                int o = ((int)(v * builtHouse.Height) * builtHouse.Width + (int)(u * builtHouse.Width)) * 4;
                return new Rgb(builtHouse.Data[o + 2], builtHouse.Data[o + 1], builtHouse.Data[o]);
            }
            if (!Near(BuiltAt(0.6465, 0.666), new Rgb(24, 48, 110), 18) || Near(BuiltAt(0.25, 0.75), new Rgb(24, 48, 110), 40))
            {
                Fail($"The built deckhouse texture does not hold the fitted image: {BuiltAt(0.6465, 0.666)} inside the area, {BuiltAt(0.25, 0.75)} outside.");
                return;
            }
            await Task.Delay(1500);
            Capture(window, Path.Combine(folder, "Studio-build.png"));
            // The paths of these textures were read from their unpacked folder, so the list of paths is closed.
            // The path of the first texture of this test was a guess. The build log is in a closed section.
            {
                var pathsSection = FindByName<Expander>(window, "PathsSection");
                var logSection = FindByName<Expander>(window, "BuildLogSection");
                bool pathsFolded = !studio.PathsNeedCheck && pathsSection is { IsVisible: true, IsExpanded: false };
                bool logFolded = logSection is { IsVisible: true, IsExpanded: false };
                if (!pathGuessed || !pathsFolded || !logFolded)
                {
                    Fail($"The sections of the Build step failed. A texture outside an unpacked game folder asks for a check of its path: {pathGuessed}. "
                        + $"The paths read from an unpacked folder are in a closed section: {pathsFolded}. The build log is in a closed section: {logFolded}.");
                    return;
                }
            }
            int builtFiles = studio.BuildFiles.Count;
            string buildLog = studio.BuildLog;

            // A copy of a stamp and its removal, the skin opened again from its saved form, and a texture removed.
            studio.StampItems[0].DuplicateCommand.Execute(null);
            int withCopy = studio.StampItems.Count;
            studio.StampItems[^1].RemoveCommand.Execute(null);
            if (withCopy != 2 || studio.StampItems.Count != 1)
            {
                Fail($"A stamp and its copy make 2 stamps, and 1 after the copy is removed; {withCopy} and {studio.StampItems.Count} were found.");
                return;
            }
            string saved = studio.Recipe.ToJson();
            studio.NewSkin();
            if (studio.Recipe.SheetCount != 1 || studio.HasBaseTexture || studio.StampItems.Count != 0 || studio.ImageItems.Count != 0)
            {
                Fail("A new skin still holds files of the one before.");
                return;
            }
            // A skin that is still loading when a new skin is started leaves the new skin as it is.
            var superseded = studio.LoadRecipeAsync(SkinRecipe.FromJson(saved));
            studio.NewSkin();
            await superseded;
            await Task.Delay(500);
            if (studio.Recipe.SheetCount != 1 || studio.HasBaseTexture || studio.HasCustomModel || studio.StampItems.Count != 0
                || studio.ImageItems.Count != 0)
            {
                Fail("A skin opened before a new skin was started filled the new skin. "
                    + $"Textures {studio.Recipe.SheetCount}, base texture {studio.HasBaseTexture}, model {studio.HasCustomModel}, "
                    + $"stamps {studio.StampItems.Count}, pattern images {studio.ImageItems.Count}.");
                return;
            }
            await studio.LoadRecipeAsync(SkinRecipe.FromJson(saved));
            await Task.Delay(6000);
            if (studio.Recipe.SheetCount != 2 || !studio.HasBaseTexture || !studio.HasCustomModel || studio.ExtraSkins.Count != 1
                || studio.StampItems.Count != 1 || studio.ImageItems.Count != 1 || studio.IslandCount != 4)
            {
                Fail("The saved skin did not open as it was saved. "
                    + $"Textures {studio.Recipe.SheetCount}, model {studio.HasCustomModel}, other textures shown {studio.ExtraSkins.Count}, "
                    + $"stamps {studio.StampItems.Count}, pattern images {studio.ImageItems.Count}, hull parts {studio.IslandCount}.");
                return;
            }
            studio.Step = StudioStep.Files;
            studio.SheetItems[1].RemoveCommand.Execute(null);
            await Task.Delay(2500);
            if (studio.Recipe.SheetCount != 1 || studio.ExtraSkins.Count != 0 || studio.SkinTarget != ship)
            {
                Fail($"Removing the deckhouse texture leaves the hull; textures {studio.Recipe.SheetCount}, other textures shown {studio.ExtraSkins.Count}, skin target {studio.SkinTarget}.");
                return;
            }
            Capture(window, Path.Combine(folder, "Studio-reopened.png"));

            // The textures of the model: the deckhouse is missing from the skin now. Its row tints its mesh, a
            // search of the unpacked folder adds it, and one fill is set for the paint of both textures.
            string modelTextures;
            {
                var items = studio.ModelTextureItems;
                bool texturesListed = items.Count == 2 && items[0].Key == ship && items[0].IsAdded && items[1].Key == ship + "_DeckHouse" && !items[1].IsAdded
                    && studio.ModelTexturesSummary.StartsWith("1 of 2 textures", StringComparison.Ordinal);
                studio.SelectedModelTexture = items.Count == 2 ? items[1] : null;
                var marked = studio.MarkedTextureParts;
                bool tinted = marked is { Count: 1 } && marked.Single().Material?.TextureKey == ship + "_DeckHouse";
                FindByName<Expander>(window, "ModelTexturesSection")?.BringIntoView();
                await Task.Delay(1500);
                Capture(window, Path.Combine(folder, "Studio-model-textures.png"));

                int found = await studio.AddMissingTexturesAsync(Path.Combine(work, "unpacked"));
                await Task.Delay(4000);
                main.NoticeOpen = false;
                bool added = found == 1 && studio.Recipe.SheetCount == 2 && studio.ModelTextureItems.All(i => i.IsAdded)
                    && studio.ModelTexturesSummary.StartsWith("The skin covers all 2", StringComparison.Ordinal) && studio.ExtraSkins.Count == 1;

                studio.TickAddedTexturesCommand.Execute(null);
                studio.BulkFill = studio.BulkFillOptions[0];
                studio.ApplyBulkFillCommand.Execute(null);
                await Task.Delay(2500);
                main.NoticeOpen = false;
                bool kept = Enumerable.Range(0, studio.Recipe.SheetCount).All(i => !studio.Recipe.SheetAt(i).Regions.Any(r => r.Paint));
                studio.BulkFill = studio.BulkFillOptions.First(o => o.Paint && o.Kind == FillKind.Pattern);
                studio.ApplyBulkFillCommand.Execute(null);
                await Task.Delay(2500);
                main.NoticeOpen = false;
                bool paintedAgain = Enumerable.Range(0, studio.Recipe.SheetCount)
                    .All(i => studio.Recipe.SheetAt(i).Regions.Any(r => r.Paint && r.Fill == FillKind.Pattern))
                    && studio.ModelTextureItems.All(i => i.Fill?.Name == "Generated pattern");
                FindByName<Expander>(window, "ModelTexturesSection")?.BringIntoView();
                await Task.Delay(1500);
                Capture(window, Path.Combine(folder, "Studio-model-textures-filled.png"));
                modelTextures = string.Join(", ", studio.ModelTextureItems.Select(i => $"{i.Key} {i.Status} ({i.Fill?.Name})"));
                if (!texturesListed || !tinted || !added || !kept || !paintedAgain)
                {
                    Fail($"The textures of the model failed. Listed with the deckhouse missing: {texturesListed} ({string.Join(", ", items.Select(i => $"{i.Key} {i.Status}"))}; "
                        + $"{studio.ModelTexturesSummary}). Its mesh tinted: {tinted} ({marked?.Count ?? 0} meshes). Added from the folder: {added} ({found}). "
                        + $"Paint of both kept: {kept}. Painted with the pattern again: {paintedAgain} ({modelTextures}).");
                    return;
                }
            }

            // Gloss, metal, and depth of the paint of the hull: the maps of the game next to its texture are changed,
            // shown in the preview, and written by a build with the headers and sizes of the originals.
            string finish;
            {
                studio.Step = StudioStep.Look;
                studio.SheetItems[0].SelectCommand.Execute(null);
                await Task.Delay(2500);
                bool offered = studio.CanSetFinish && studio.CanSetDepth && studio.FinishNote.Contains("_n", StringComparison.Ordinal);
                var row = studio.AreaRows.FirstOrDefault(r => r.ShowFinish && r.ShowDepth);
                if (row is not null)
                {
                    row.Gloss = 0.6;
                    row.Metal = 0.4;
                    row.Depth = 0.8;
                }
                await Task.Delay(6000);
                bool previewed = studio.SurfaceMaps.TryGetValue(ship, out var maps) && maps.MetalRough is not null && maps.Normal is not null;
                FindByName<FrameworkElement>(window, "AreaList")?.BringIntoView();
                await Task.Delay(1500);
                Capture(window, Path.Combine(folder, "Studio-finish.png"));

                string finishZip = Path.Combine(work, "finish.zip");
                bool built = await studio.BuildZipAsync(finishZip);
                main.NoticeOpen = false;
                var written = new List<string>();
                bool same = built;
                double glossBefore = 0, glossAfter = 0;
                if (built)
                {
                    using var archive = System.IO.Compression.ZipFile.OpenRead(finishZip);
                    foreach (var (relative, original) in mapOriginals)
                    {
                        var entry = archive.GetEntry("res_mods/" + relative);
                        if (entry is null) { same = false; continue; }
                        using var stream = entry.Open();
                        using var copy = new MemoryStream();
                        stream.CopyTo(copy);
                        var bytes = copy.ToArray();
                        written.Add(Path.GetFileName(relative));
                        int header = relative.Contains("_n.", StringComparison.Ordinal) ? 148 : 128;
                        same &= bytes.Length == original.Length && bytes.AsSpan(0, header).SequenceEqual(original.AsSpan(0, header));
                        if (relative.EndsWith("_mg.dd0", StringComparison.Ordinal))
                        {
                            var before = Dds.Decode(original);
                            var after = Dds.Decode(bytes);
                            for (int i = 0; i < before.Width * before.Height; i++)
                            {
                                glossBefore += before.Data[i * 4 + 2];
                                glossAfter += after.Data[i * 4 + 2];
                            }
                        }
                    }
                }
                finish = $"maps offered {offered}, previewed {previewed}, written {string.Join(" ", written)}, gloss {glossBefore / (1024.0 * 1024):0} to {glossAfter / (1024.0 * 1024):0}";
                if (row is not null)
                {
                    row.Gloss = 0;
                    row.Metal = 0;
                    row.Depth = 0;
                }
                if (!offered || row is null || !previewed || !same || written.Count != mapOriginals.Count || glossAfter <= glossBefore)
                {
                    Fail($"Gloss, metal, and depth of the hull failed: {finish}. Headers and sizes of the originals kept: {same}. Area with the sliders: {row is not null}.\n{studio.BuildLog}");
                    return;
                }
            }

            // The picture of the Studio preview before the Models page draws a model of its own with the same
            // graphics device. It is compared with the picture after the visit, at the end.
            bool studioWater = studio.ShowWater;
            studio.ShowWater = false;
            studio.AutoRotate = false;
            studio.Show3D = true;
            var studioBefore = await ViewportPicture();

            // The Models page with a generated ship mod folder: a part is hidden, two part files are added, and
            // the mod is written, read back, opened again, and restored. The 3D preview shows each change before
            // the write.
            var mods = main.Models;
            string modRoot = SmokeMod(work);
            string bowVisual = Path.Combine(modRoot, "SMK001_Smoke", "ship", "SMK001_Smoke_Bow.visual");
            string bowGeometry = Path.ChangeExtension(bowVisual, ".geometry");
            byte[] gameVisual = File.ReadAllBytes(bowVisual), gameGeometry = File.ReadAllBytes(bowGeometry);
            string plate = Path.Combine(work, "plate.obj");
            File.WriteAllText(plate, "v -0.5 1 -4\nv 0.5 1 -4\nv 0.5 2 -4\nv -0.5 2 -4\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nf 1/1 2/2 3/3 4/4\n");
            main.Page = AppPage.Models;
            // The folder is read off the interface thread: the call returns while the read is still running.
            var opening = mods.OpenAsync(modRoot, announce: false);
            bool readInBackground = mods.IsOpening && !opening.IsCompleted;
            bool modOpened = await opening && !mods.IsOpening;
            await Task.Delay(500);
            var deckHouse = mods.SelectedModel?.Parts.FirstOrDefault(p => p.Name == "Bow_DeckHouse");
            bool modListed = modOpened && mods.Models.Count == 1 && mods.SelectedModel is { Parts.Count: 2 } && deckHouse is not null && !mods.IsDirty
                          && FindByName<ItemsControl>(window, "PartList") is { IsVisible: true, Items.Count: 2 };

            // The preview is built off the interface thread. It shows the hull and the deckhouse of the bow.
            async Task<bool> PreviewBuilt(ShipModel? last)
            {
                for (int tries = 0; tries < 150; tries++)
                {
                    if (!mods.PreviewBusy && mods.PreviewModel is { } built && !ReferenceEquals(built, last)) return true;
                    await Task.Delay(100);
                }
                return false;
            }
            var modViewport = FindByName<Controls.ShipViewport>(window, "ModelViewport");
            async Task<byte[]> ModelPicture()
            {
                await Task.Delay(1500);
                return modViewport?.Snapshot() is { } picture ? picture.Pixels : [];
            }
            bool previewBuilt = await PreviewBuilt(null);
            var firstPreview = mods.PreviewModel;
            int firstVersion = mods.PreviewVersion, firstTriangles = firstPreview?.VisibleTriangleCount ?? 0;
            string firstCaption = mods.PreviewCaption;
            bool previewShown = previewBuilt && mods.PreviewOpen && modViewport is { IsVisible: true } && firstPreview is { Parts.Count: 2 }
                             && firstTriangles > 0 && firstCaption.StartsWith("Hull of SMK001_Smoke · 1 model · ", StringComparison.Ordinal)
                             && !mods.HasPreviewNotes && mods.PreviewMarked is null
                             && FindByName<TextBlock>(window, "PreviewCaptionText") is { IsVisible: true, Text: var shownCaption } && shownCaption == firstCaption;

            // A hidden part leaves the picture at once: the model on screen is the same one, with the mesh marked.
            if (deckHouse is not null) deckHouse.Hidden = true;
            bool hiddenInPlace = firstPreview is not null && ReferenceEquals(mods.PreviewModel, firstPreview) && mods.PreviewVersion == firstVersion + 1
                              && firstPreview.Parts.Count(p => p.Hidden) == 1 && firstPreview.VisibleTriangleCount < firstTriangles
                              && mods.PreviewCaption != firstCaption;

            bool addedShip = await mods.AddPartFileAsync(Path.Combine(models, "SmokeShip.glb")), addedPlate = await mods.AddPartFileAsync(plate);
            await Task.Delay(500);

            // The part files are built into the preview where a write puts them: two meshes of the ship model, whose
            // armour box is hidden, and the plate. They are tinted amber while Mark added parts is on. A click on a
            // mesh picks its row in the lists, and the picked mesh takes the blue tint.
            bool previewRebuilt = await PreviewBuilt(firstPreview);
            var addedPreview = mods.PreviewModel;
            int markedCount = mods.PreviewMarked?.Count ?? 0;
            bool previewAdded = previewRebuilt && addedPreview is { Parts.Count: 5 } && addedPreview.Parts.Count(p => p.Hidden) == 1
                             && markedCount == 3 && !mods.HasPreviewNotes;
            var markedPicture = await ModelPicture();
            Capture(window, Path.Combine(folder, "Models-preview.png"));
            int modFrame = Math.Max(1, markedPicture.Length / 4);
            const double amberHue = 27;
            mods.MarkAdded = false;
            var unmarkedPicture = await ModelPicture();
            bool marksOff = mods.PreviewMarked is null && FindByName<CheckBox>(window, "MarkAddedCheck") is { IsVisible: true, IsChecked: false };
            mods.MarkAdded = true;
            double amberOn = CountHue(markedPicture, amberHue) * 100.0 / modFrame, amberOff = CountHue(unmarkedPicture, amberHue) * 100.0 / modFrame;
            double marksChanged = CountChanged(markedPicture, unmarkedPicture) * 100.0 / modFrame;
            int partUnderMiddle = modViewport is null ? -2 : modViewport.PartAt(new Point(modViewport.ActualWidth / 2, modViewport.ActualHeight / 2));
            int plateIndex = addedPreview?.Parts.FindIndex(p => p.Name.StartsWith("plate", StringComparison.Ordinal)) ?? -1;
            int shipIndex = addedPreview?.Parts.FindIndex(p => p.Name.StartsWith("SmokeShip", StringComparison.Ordinal)) ?? -1;
            bool rowsPicked = false;
            double pickedTint = 0;
            if (previewAdded && addedPreview is not null && plateIndex >= 0 && shipIndex >= 0 && mods.Added.Count == 2)
            {
                mods.SelectPreviewPart(plateIndex);
                bool platePicked = mods.Added[1].IsSelected && !mods.Added[0].IsSelected && ReferenceEquals(mods.PreviewSelected, addedPreview.Parts[plateIndex]);
                mods.SelectPreviewPart(0);
                bool hullPicked = !mods.Added[1].IsSelected && mods.SelectedModel is { } shownModel && shownModel.Parts.Count(p => p.IsSelected) == 1
                               && ReferenceEquals(mods.PreviewSelected, addedPreview.Parts[0]);
                mods.SelectPreviewPart(shipIndex);
                bool shipPicked = mods.Added[0].IsSelected && mods.SelectedModel?.Parts.Any(p => p.IsSelected) == false
                               && ReferenceEquals(mods.PreviewSelected, addedPreview.Parts[shipIndex]);
                var pickedPicture = await ModelPicture();
                Capture(window, Path.Combine(folder, "Models-preview-picked.png"));
                pickedTint = (CountHue(pickedPicture, 216) - CountHue(markedPicture, 216)) * 100.0 / modFrame;
                mods.SelectPreviewPart(-1);
                rowsPicked = platePicked && hullPicked && shipPicked && mods.PreviewSelected is null && !mods.Added[0].IsSelected;
            }
            if (!previewShown || !hiddenInPlace || !previewAdded || markedPicture.Length == 0 || !marksOff || amberOn - amberOff < 0.3
                || marksChanged < 0.3 || !rowsPicked || pickedTint < 0.1)
            {
                Fail($"The 3D preview of the Models page failed. Built {previewBuilt} and shown with the two parts of the bow: {previewShown} "
                    + $"({firstPreview?.Parts.Count} meshes, {firstTriangles} triangles, caption \"{firstCaption}\", viewport visible {modViewport?.IsVisible}). "
                    + $"A hidden part leaves the model on screen without a new build: {hiddenInPlace} (version {firstVersion} to {mods.PreviewVersion}). "
                    + $"Built again with the part files: {previewRebuilt}, with their three meshes marked: {previewAdded} "
                    + $"({addedPreview?.Parts.Count} meshes, {markedCount} marked, notes: {string.Join("; ", mods.PreviewNotes)}). "
                    + $"Picture of the preview: {modFrame} pixels, {amberOn:0.00}% amber with the marks and {amberOff:0.00}% without, {marksChanged:0.00}% changed; "
                    + $"marks off in the view model and the check box: {marksOff}. A click on a mesh picks its row: {rowsPicked} "
                    + $"(plate at {plateIndex}, ship model at {shipIndex}); the picked mesh added {pickedTint:0.00}% in the blue tint. "
                    + $"Part under the middle of the preview: {partUnderMiddle}.");
                return;
            }
            string modPreview = $"{mods.PreviewCaption}; folder read in the background {readInBackground}; {markedCount} added meshes marked, {amberOn:0.0}% of the preview amber ({amberOff:0.0}% without the marks), "
                              + $"picked mesh {pickedTint:0.00}% blue, part under the middle {partUnderMiddle}";
            bool modChoices = mods.Added.Count == 2 && mods.IsDirty
                           && mods.Added[0].Hosts.Count == 2 && mods.Added[0].Host?.Label == "Automatic: SMK001_Smoke_Bow"
                           && mods.Added[0].Surface?.Key == AddedPartItem.OwnSurface && mods.Added[0].Surfaces.Count == 3
                           && mods.Added[1].Surfaces.Count == 2 && mods.Added[1].Surface?.Key.EndsWith("Smoke_Hull.mfm", StringComparison.Ordinal) == true;
            Capture(window, Path.Combine(folder, "Models-mod.png"));
            FindByName<ScrollViewer>(window, "ModelsScroll")?.ScrollToEnd();
            await Task.Delay(300);
            Capture(window, Path.Combine(folder, "Models-parts.png"));
            if (!modListed || !addedShip || !addedPlate || !modChoices)
            {
                Fail($"The Models page failed before the write. Mod opened with its model and two parts listed: {modListed} (opened {modOpened}, models {mods.Models.Count}). "
                    + $"Part files added: {addedShip} and {addedPlate}. Lists of the part files filled: {modChoices} "
                    + $"({mods.Added.Count} parts, goes on {mods.Added.FirstOrDefault()?.Host?.Label}, drawn with {mods.Added.FirstOrDefault()?.Surface?.Label}; dirty {mods.IsDirty}).");
                return;
            }

            bool modWrote = await mods.WriteAsync();
            await Task.Delay(400);
            FindByName<ScrollViewer>(window, "ModelsScroll")?.ScrollToEnd();
            await Task.Delay(300);
            Capture(window, Path.Combine(folder, "Models-written.png"));
            var writtenVisual = GameVisual.Load(bowVisual);
            var writtenGeometry = GameGeometry.Load(bowGeometry);
            var addedSets = writtenVisual.RenderSets.Where(r => r.Name.StartsWith("WoS_", StringComparison.Ordinal)).ToList();
            bool partGone = writtenVisual.RenderSets.All(r => GameVisual.PartName(r.Name) != "Bow_DeckHouse");
            bool modMeshes = addedSets.Count == 3 && addedSets.All(r => writtenGeometry.ReadIndices(r.Name) is { Length: > 0 }
                                                                    && writtenVisual.Lods.All(lod => lod.RenderSets.Contains(r.Name)));
            string shipFolder = Path.GetDirectoryName(bowVisual)!;
            var ownMaterials = addedSets.Select(r => r.Mfm).Where(m => m.Contains("/wos_", StringComparison.Ordinal)).Distinct().ToList();
            bool modMaterials = ownMaterials.Count == 2 && ownMaterials.All(m =>
            {
                string stem = Path.Combine(shipFolder, Path.GetFileNameWithoutExtension(m));
                return File.Exists(stem + ".mfm") && File.Exists(stem + "_a.dds") && Dds.Decode(File.ReadAllBytes(stem + "_a.dds")).Width >= 4
                       && File.Exists(stem + "_n.dds") && File.Exists(stem + "_mg.dds") && File.Exists(stem + "_ao.dds");
            }) && addedSets.Any(r => r.Mfm.EndsWith("Smoke_Hull.mfm", StringComparison.Ordinal));
            string mainScript = Path.Combine(modRoot, "Main.py");
            bool modScripts = File.Exists(mainScript) && File.ReadAllText(mainScript).Contains("contentSdk.registerShipMod('SMK001_Smoke')", StringComparison.Ordinal)
                           && File.Exists(Path.Combine(work, "res_mods", "PnFModsLoader.py"));
            if (!modWrote || !partGone || !modMeshes || !modMaterials || !modScripts || mods.IsDirty || mods.Log.Count < 3)
            {
                Fail($"The write of the Models page failed: modWrote {modWrote}. Hidden part out of the description: {partGone}. "
                    + $"Three added meshes at every level of detail: {modMeshes} ({addedSets.Count} added). Materials and textures of the part with images: {modMaterials} ({ownMaterials.Count} materials). "
                    + $"Main.py and PnFModsLoader.py: {modScripts}. Shown as written: {!mods.IsDirty}.\n" + string.Join('\n', mods.Log));
                return;
            }
            string modLog = string.Join('\n', mods.Log);

            bool modReopened = await mods.OpenAsync(modRoot, announce: false);
            bool modRemembered = modReopened && !mods.IsDirty && mods.Added.Count == 2
                              && mods.SelectedModel?.Parts.FirstOrDefault(p => p.Name == "Bow_DeckHouse") is { Hidden: true }
                              && mods.Added[0].Surface?.Key == AddedPartItem.OwnSurface;
            bool modRestored = await mods.RestoreAsync();
            bool asTheGame = gameVisual.AsSpan().SequenceEqual(File.ReadAllBytes(bowVisual)) && gameGeometry.AsSpan().SequenceEqual(File.ReadAllBytes(bowGeometry))
                             && !Directory.EnumerateFiles(shipFolder, "wos_*").Any() && !Directory.Exists(Path.Combine(modRoot, ModelMod.WorkFolder));
            if (!modRemembered || !modRestored || !asTheGame || !mods.IsDirty)
            {
                Fail($"The Models page failed after the write. The mod opened again shows the written changes: {modRemembered}. "
                    + $"Restore ran: {modRestored}, the files are those of the game again: {asTheGame}, the changes show as not written: {mods.IsDirty}.");
                return;
            }

            // The Game page with a generated game folder: two indexes, one in each layout, name the model files of
            // two ships, a gun, and a texture in two packages. The model files of the ships are copied out, a
            // second run leaves them alone, and the model of the gun comes along when the equipment is asked for.
            var game = main.Game;
            string gameRoot = Path.Combine(work, "game"), indexes = GamePackages.IndexFolder(gameRoot, "1234567");
            string packed = Path.Combine(gameRoot, "res_packages"), extracted = Path.Combine(work, "geometry");
            Directory.CreateDirectory(indexes);
            Directory.CreateDirectory(packed);
            const string bowPath = "content/gameplay/usa/ship/battleship/ASB901_Smoke_1945/ASB901_Smoke_1945_Bow.geometry";
            const string cruiserPath = "content/gameplay/japan/ship/cruiser/JSC902_Smoke_1940/JSC902_Smoke_1940.geometry";
            const string gunPath = "content/gameplay/usa/gun/main/AGM901_Smoke/AGM901_Smoke.geometry";
            File.WriteAllBytes(Path.Combine(indexes, "ships.idx"), PackageWriter.Write(Path.Combine(packed, "ships_0001.pkg"),
            [
                (bowPath, gameGeometry),
                (gunPath, gameVisual),
                ("content/gameplay/usa/ship/battleship/ASB901_Smoke_1945/textures/ASB901_Smoke_1945_a.dds", new byte[640]),
            ]));
            File.WriteAllBytes(Path.Combine(indexes, "old.idx"), PackageWriter.Write(Path.Combine(packed, "old_0001.pkg"), [(cruiserPath, gameVisual)], legacy: true));
            main.Page = AppPage.Game;
            bool gameUsed = game.Use(gameRoot);
            string question = "";
            var firstRun = await game.ExtractAsync(extracted, asked => { question = asked; return true; });
            await Task.Delay(400);
            FindByName<ScrollViewer>(window, "GameScroll")?.ScrollToEnd();
            await Task.Delay(400);
            Capture(window, Path.Combine(folder, "Game-extracted.png"));
            string OnDisk(string path) => Path.Combine(extracted, path.Replace('/', Path.DirectorySeparatorChar));
            bool Holds(string path, byte[] bytes) => File.Exists(OnDisk(path)) && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(OnDisk(path)));
            bool shipsOut = firstRun is { Written: 2, Unchanged: 0, Failed.Count: 0, SizeDiffers.Count: 0, Cancelled: false }
                         && Holds(bowPath, gameGeometry) && Holds(cruiserPath, gameVisual) && !File.Exists(OnDisk(gunPath))
                         && Directory.EnumerateFiles(extracted, "*", SearchOption.AllDirectories).Count() == 3;
            bool shipsShown = question.Contains("2 files") && question.Contains(extracted) && !game.IsExtracting && game.ExtractLog.Count == 1
                           && main.Settings.GeometryFolder == extracted
                           && FindByName<ItemsControl>(window, "ExtractLog") is { IsVisible: true, Items.Count: 1 }
                           && FindByName<TextBlock>(window, "ExtractFolder") is { Text: var shownFolder } && shownFolder == extracted;
            string gameLog = string.Join('\n', game.ExtractLog);
            var secondRun = await game.ExtractAsync(extracted);
            game.IncludeEquipment = true;
            var declined = await game.ExtractAsync(extracted, _ => false);
            var thirdRun = await game.ExtractAsync(extracted);
            game.IncludeEquipment = false;
            bool runsAgain = secondRun is { Written: 0, Unchanged: 2, Failed.Count: 0 } && declined is null
                          && thirdRun is { Written: 1, Unchanged: 2, Failed.Count: 0 } && Holds(gunPath, gameVisual);
            gameLog += "\n" + string.Join('\n', game.ExtractLog);
            if (!gameUsed || !shipsOut || !shipsShown || !runsAgain)
            {
                Fail($"The extraction of ship models on the Game page failed. The generated game folder was taken: {gameUsed}. "
                    + $"The first run wrote the two ship files and nothing else: {shipsOut} ({firstRun}). The page shows the run: {shipsShown}, asked \"{question}\". "
                    + $"A second run left the files alone, a declined run did nothing, and a run with the equipment wrote the gun: {runsAgain} ({secondRun}; {thirdRun}).");
                return;
            }

            main.Page = AppPage.Studio;
            await Task.Delay(400);

            // The Studio preview shows its own model again: the Models page drew another one in between.
            var studioAfter = await ViewportPicture();
            Capture(window, Path.Combine(folder, "Studio-after-models.png"));
            double studioChanged = CountChanged(studioBefore, studioAfter) * 100.0 / Math.Max(1, studioBefore.Length / 4);
            studio.ShowWater = studioWater;
            if (studioBefore.Length == 0 || studioChanged > 1)
            {
                Fail($"The Studio preview changed after the Models page drew its preview: {studioChanged:0.00}% of {studioBefore.Length / 4} pixels differ.");
                return;
            }

            if (Controls.ShipViewport.LastError is { } error)
            {
                Fail("3D preview: " + error);
                return;
            }
            if (Controls.ShipViewport.Status is null)
            {
                Fail("3D preview did not render a frame.");
                return;
            }
            WriteSmokeResult(folder, "OK\n" + Controls.ShipViewport.Status + $"\nregions {regionCount}, painted {painted}"
                + $"\nmodels {studio.ModelFiles.Count}, hull parts {hullParts}, deckhouse parts {houseParts}"
                + $"\nareas from the model: {areasByModel}"
                + $"\ntextures of the model: {modelTextures}"
                + $"\ngloss, metal, and depth: {finish}"
                + $"\n{meshViews}"
                + $"\nbuilt {builtFiles} files\n" + buildLog
                + "\nmodel preview: " + modPreview + $"; Studio preview {studioChanged:0.00}% differs after"
                + "\nmodel mod\n" + modLog
                + "\ngame packages\n" + gameLog);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            WriteSmokeResult(folder, "FAILED\n" + ex);
            Shutdown(1);
        }
    }

    /// <summary>
    /// True when a look is the applied one: the theme mode it stands for, and the palette of the World of Skins look
    /// present for that look only.
    /// </summary>
    private bool LookIsApplied(string look)
    {
        bool palette = TryFindResource("WosWindowBackgroundBrush") is SolidColorBrush;
        if (ThemeService.Current != look) return false;
        return look switch
        {
            ThemeService.Custom => ThemeMode == ThemeMode.Dark && ThemeService.IsCustomActive && palette,
            ThemeService.WindowsLight => ThemeMode == ThemeMode.Light && !palette,
            ThemeService.WindowsDark => ThemeMode == ThemeMode.Dark && !palette,
            _ => ThemeMode == ThemeMode.System && !palette,
        };
    }

    /// <summary>
    /// Distance in device pixels from the top edge of a window to the top of its content: the height of the title
    /// bar and frame of the system, or zero for a window that draws its own title bar.
    /// </summary>
    private static double? TopFrame(Window window) =>
        window.Content is FrameworkElement { IsLoaded: true } root && ThemeService.OuterBounds(window) is { } outer
            ? root.PointToScreen(new Point(0, 0)).Y - outer.Top
            : null;

    /// <summary>Says what is wrong with the title bar the window draws in the World of Skins look, or nothing.</summary>
    private static string OwnTitleBarFault(Window window)
    {
        if (!ThemeService.GetAppFrame(window)) return "the window is not marked as drawing its own title bar";
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(window) is null) return "the window still has the frame of the system";
        if (FindByName<Grid>(window, "TitleBar") is not { IsVisible: true } bar) return "the title bar is not shown";
        if (Math.Abs(bar.ActualHeight - ThemeService.TitleBarHeight) > 0.5) return $"the title bar is {bar.ActualHeight:0.#} high";
        foreach (string name in new[] { "MinimizeButton", "MaximizeButton", "CloseButton" })
        {
            if (FindByName<Button>(window, name) is not { IsVisible: true, ActualWidth: > 30 }) return $"{name} is not shown";
        }
        if (FindByName<Image>(window, "TitleIcon") is not { Source: not null }) return "the title bar has no icon";
        return TopFrame(window) is { } top && Math.Abs(top) <= 1 ? "" : $"the content starts {TopFrame(window):0.#} pixels below the top edge of the window";
    }

    /// <summary>
    /// Says what is wrong with the fonts of the World of Skins look, or nothing. The weights Regular, Medium, and
    /// Bold have to come from the font files of the app, at the normal width from the Roboto files and at the
    /// condensed width from the Roboto Condensed files. The window has to hand the font down to its content, and
    /// the name in the title bar has to be condensed and bold.
    /// </summary>
    private static string BundledFontFault(Window window)
    {
        if (window.TryFindResource(ThemeService.FontKey) is not FontFamily family) return $"the look has no font under the key {ThemeService.FontKey}";
        foreach (var (stretch, name) in new[] { (FontStretches.Normal, ThemeService.BundledFont), (FontStretches.Condensed, $"{ThemeService.BundledFont} Condensed") })
        {
            foreach (var weight in new[] { FontWeights.Normal, FontWeights.Medium, FontWeights.Bold })
            {
                string wanted = $"the width {stretch} and the weight {weight}";
                var face = new Typeface(family, FontStyles.Normal, weight, stretch);
                if (!face.TryGetGlyphTypeface(out var glyphs)) return $"no font file for {wanted}";
                // The Medium files carry the weight in their family name, as fonts for Windows do.
                var found = glyphs.FamilyNames.Values;
                if (!found.Any(n => n == name || n == $"{name} Medium")) return $"{wanted} are drawn with the font {string.Join(" / ", found)}, not {name}";
                if (glyphs.Weight != weight || glyphs.Stretch != stretch) return $"{wanted} are drawn with a font file of the width {glyphs.Stretch} and the weight {glyphs.Weight}";
                if (glyphs.StyleSimulations != StyleSimulations.None) return $"{wanted} are drawn with a simulated style";
            }
        }
        if (!ReferenceEquals(window.FontFamily, family)) return $"the window has the font {window.FontFamily.Source}";
        if (FindByName<TextBlock>(window, "TitleVersion") is not { } version) return "the title bar has no version text";
        if (!ReferenceEquals(version.FontFamily, family) || version.FontStretch != FontStretches.Normal)
        {
            return $"the text of the window has the font {version.FontFamily.Source} at the width {version.FontStretch}";
        }
        if (FindByName<TextBlock>(window, "TitleName") is not { } title) return "the title bar has no name";
        return ReferenceEquals(title.FontFamily, family) && title.FontStretch == FontStretches.Condensed && title.FontWeight == FontWeights.Bold
            ? ""
            : $"the name in the title bar has the font {title.FontFamily.Source} at the width {title.FontStretch} and the weight {title.FontWeight}";
    }

    /// <summary>
    /// Says what is wrong with the fonts in a Windows look, or nothing: every text has the font of Windows at its
    /// normal width.
    /// </summary>
    private static string SystemFontFault(Window window)
    {
        string system = SystemFonts.MessageFontFamily.Source;
        if (window.ReadLocalValue(Control.FontFamilyProperty) != DependencyProperty.UnsetValue) return "the window still sets a font of its own";
        if (window.TryFindResource(ThemeService.FontKey) is not FontFamily family) return $"no font under the key {ThemeService.FontKey}";
        if (family.Source != system) return $"the key {ThemeService.FontKey} gives the font {family.Source}, and the font of Windows is {system}";
        if (window.TryFindResource(ThemeService.HeadingStretchKey) is not FontStretch stretch || stretch != FontStretches.Normal)
        {
            return $"the key {ThemeService.HeadingStretchKey} does not give the normal width";
        }
        if (window.FontFamily.Source != system) return $"the window has the font {window.FontFamily.Source}, and the font of Windows is {system}";
        if (FindByName<TextBlock>(window, "TitleVersion") is { } version && version.FontFamily.Source != system) return $"the text of the window has the font {version.FontFamily.Source}";
        return "";
    }

    /// <summary>
    /// Says what is wrong with the maximize button as Windows sees it in the World of Skins look, or nothing.
    /// Windows asks a window what lies under the pointer; the answer over the button has to be the maximize
    /// button, and over the button beside it something else. The pointer messages Windows sends for that place
    /// then have to show on the button, because WPF sends it none.
    /// </summary>
    private static string SnapLayoutsFault(Window window)
    {
        if (FindByName<Button>(window, "MaximizeButton") is not { IsVisible: true } maximize
            || FindByName<Button>(window, "MinimizeButton") is not { IsVisible: true } minimize) return "the title bar has no maximize or minimize button";
        if (!SnapLayouts.IsActive(window)) return "the messages of the window are not read";
        IntPtr handle = new WindowInteropHelper(window).Handle, on = new(SnapLayouts.HitMaximize), at = Centre(maximize);
        long hit = SendMessage(handle, SnapLayouts.HitTestMessage, IntPtr.Zero, at).ToInt64();
        if (hit != SnapLayouts.HitMaximize) return $"the window answers {hit} for the place of the maximize button, not {SnapLayouts.HitMaximize}";
        long beside = SendMessage(handle, SnapLayouts.HitTestMessage, IntPtr.Zero, Centre(minimize)).ToInt64();
        if (beside == SnapLayouts.HitMaximize) return "the window answers with the maximize button for the place of the minimize button";
        SendMessage(handle, SnapLayouts.PointerMoveMessage, on, at);
        if (!SnapLayouts.GetHover(maximize) || SnapLayouts.GetPressed(maximize)) return "the button does not show the pointer over it";
        SendMessage(handle, SnapLayouts.ButtonDownMessage, on, at);
        if (!SnapLayouts.GetPressed(maximize)) return "the button does not show that it is held down";
        // The pointer leaves with the button held down: the release that follows is no click.
        SendMessage(handle, SnapLayouts.PointerLeaveMessage, IntPtr.Zero, IntPtr.Zero);
        if (SnapLayouts.GetHover(maximize) || SnapLayouts.GetPressed(maximize)) return "the button keeps its state after the pointer left";
        var state = window.WindowState;
        SendMessage(handle, SnapLayouts.ButtonUpMessage, on, at);
        if (window.WindowState != state) return "a release without a press changed the window";
        SendMessage(handle, SnapLayouts.PointerLeaveMessage, IntPtr.Zero, IntPtr.Zero);
        return SnapLayouts.GetHover(maximize) ? "the button keeps its state after the pointer left a second time" : "";
    }

    /// <summary>Presses and releases the maximize button with the messages Windows sends for the place it is reported at.</summary>
    private static void PressMaximize(Window window, Button maximize)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle, on = new(SnapLayouts.HitMaximize), at = Centre(maximize);
        SendMessage(handle, SnapLayouts.ButtonDownMessage, on, at);
        SendMessage(handle, SnapLayouts.ButtonUpMessage, on, at);
    }

    /// <summary>The middle of an element on the screen, packed as a window message holds a point.</summary>
    private static IntPtr Centre(FrameworkElement element)
    {
        var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        return new IntPtr(((int)point.Y << 16) | ((int)point.X & 0xFFFF));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>Says what is wrong with the frame of the window in a Windows look, or nothing.</summary>
    private static string SystemTitleBarFault(Window window)
    {
        if (ThemeService.GetAppFrame(window)) return "the window is still marked as drawing its own title bar";
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(window) is not null) return "the window still has no frame of the system";
        if (FindByName<Grid>(window, "TitleBar") is { IsVisible: true }) return "the title bar of the app is still shown";
        return TopFrame(window) is { } top && top >= 20 ? "" : $"the content starts {TopFrame(window):0.#} pixels below the top edge of the window, so the title bar of the system is missing";
    }

    /// <summary>
    /// Says what is wrong with a maximized window that draws its own title bar, or nothing: its content has to lie
    /// inside the work area of the screen and fill it.
    /// </summary>
    private static string MaximizedFault(Window window)
    {
        if (window.Content is not FrameworkElement root) return "the window has no content";
        var dpi = VisualTreeHelper.GetDpi(root);
        var area = SystemParameters.WorkArea;
        var corner = root.PointToScreen(new Point(0, 0));
        var far = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
        double left = area.Left * dpi.DpiScaleX, top = area.Top * dpi.DpiScaleY, right = area.Right * dpi.DpiScaleX, bottom = area.Bottom * dpi.DpiScaleY;
        bool fits = Math.Abs(corner.X - left) <= 2 && Math.Abs(corner.Y - top) <= 2 && Math.Abs(far.X - right) <= 2 && Math.Abs(far.Y - bottom) <= 2;
        return fits ? "" : $"the content covers {corner.X:0},{corner.Y:0} to {far.X:0},{far.Y:0} and the work area is {left:0},{top:0} to {right:0},{bottom:0}, "
            + $"with the inset {ThemeService.GetFrameInset(window)} and the window at {ThemeService.OuterBounds(window)}";
    }

    /// <summary>
    /// Saves a picture of the content of the window. <paramref name="popup"/> is the content of an open drop-down
    /// list or menu: it lives in a window of its own and is drawn at its place over the picture.
    /// </summary>
    private static void Capture(Window window, string file, FrameworkElement? popup = null)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            // The content has no background of its own. Behind it goes the colour of the window, or a stand-in
            // when the window is see-through for a backdrop drawn by the system.
            var backdrop = window.Background is SolidColorBrush { Color.A: 255 } solid ? solid.Color : Color.FromRgb(0x20, 0x20, 0x20);
            context.DrawRectangle(new SolidColorBrush(backdrop), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            context.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            if (popup is not null && popup.ActualWidth > 0 && PresentationSource.FromVisual(popup) is not null)
            {
                var origin = root.PointToScreen(new Point(0, 0));
                var corner = popup.PointToScreen(new Point(0, 0));
                double left = (corner.X - origin.X) / dpi.DpiScaleX, top = (corner.Y - origin.Y) / dpi.DpiScaleY;
                context.DrawRectangle(new VisualBrush(popup), null, new Rect(left, top, popup.ActualWidth, popup.ActualHeight));
            }
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static void WriteSmokeResult(string folder, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "result.txt"), text);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
