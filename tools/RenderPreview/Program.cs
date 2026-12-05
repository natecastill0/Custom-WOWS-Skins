// Development tool: renders pattern sheets and software-rasterized hull previews to PNG files.
using WorldOfSkins.Core;

if (args.Length == 2 && args[0] == "icon")
{
    IconWriter.Write(args[1]);
    return;
}

if (args.Length == 3 && args[0] == "regions")
{
    // Region check for a source texture: prints the colour areas and writes the mask and a repainted sheet.
    byte[] bytes = File.ReadAllBytes(args[1]);
    var source = bytes.Length > 4 && bytes[0] == 'D' && bytes[1] == 'D' ? Dds.Decode(bytes) : Png.Decode(bytes);
    Directory.CreateDirectory(args[2]);
    var regions = PaintRegions.Detect(source);
    foreach (var region in regions)
        Console.WriteLine($"{region.Color} {region.Share * 100,5:F1}% {(region.Paint ? "paint" : "keep")}");
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var mask = PaintRegions.Mask(source, regions);
    var maskImage = new PixelBuffer(source.Width, source.Height);
    for (int i = 0; i < mask.Length; i++)
    {
        byte v = (byte)(mask[i] * 255);
        maskImage.Data[i * 4] = v; maskImage.Data[i * 4 + 1] = v; maskImage.Data[i * 4 + 2] = v; maskImage.Data[i * 4 + 3] = 255;
    }
    File.WriteAllBytes(Path.Combine(args[2], "regions-mask.png"), Png.Encode(maskImage.Resize(1024, 1024 * source.Height / source.Width)));
    var masked = new SkinRecipe { Plating = 0, RegionMask = true, Regions = regions };
    var repainted = SkinRenderer.Render(masked, source.Width, source.Height, source, 2);
    Console.WriteLine($"mask and repaint at {source.Width} x {source.Height}: {clock.ElapsedMilliseconds} ms");
    File.WriteAllBytes(Path.Combine(args[2], "regions-repaint.png"), Png.Encode(repainted.Resize(1024, 1024 * source.Height / source.Width)));
    File.WriteAllBytes(Path.Combine(args[2], "regions-source.png"), Png.Encode(source.Resize(1024, 1024 * source.Height / source.Width)));

    // The same repaint with stamps and a grade: a generated emblem on a white background, placed four times.
    var emblem = new PixelBuffer(400, 400);
    for (int y = 0; y < 400; y++)
    {
        for (int x = 0; x < 400; x++)
        {
            double dx = x - 199.5, dy = y - 199.5;
            bool disc = dx * dx + dy * dy < 170 * 170, bar = disc && Math.Abs(dy + dx * 0.4) < 26;
            var c = bar ? new Rgb(24, 28, 36) : disc ? new Rgb(214, 170, 40) : new Rgb(255, 255, 255);
            int o = (y * 400 + x) * 4;
            emblem.Data[o] = c.B; emblem.Data[o + 1] = c.G; emblem.Data[o + 2] = c.R; emblem.Data[o + 3] = 255;
        }
    }
    var cut = Stamps.Cutout(emblem, true);
    Console.WriteLine($"emblem cut to {cut.Width} x {cut.Height}");
    masked.Stamps =
    [
        new SkinStamp("emblem", 1200 / 4096.0, 3799 / 4096.0, 290 / 4096.0), new SkinStamp("emblem", 3000 / 4096.0, 3799 / 4096.0, 290 / 4096.0),
        new SkinStamp("emblem", 1200 / 4096.0, 3356 / 4096.0, 270 / 4096.0, Flip: true), new SkinStamp("emblem", 3000 / 4096.0, 3356 / 4096.0, 270 / 4096.0, Flip: true),
    ];
    masked.Saturation = 1.3; masked.Gamma = 0.78; masked.Contrast = 1.1;
    clock.Restart();
    var stamped = SkinRenderer.Render(masked, source.Width, source.Height, source, 2, stampImage: _ => cut);
    Console.WriteLine($"with stamps and grade: {clock.ElapsedMilliseconds} ms");
    File.WriteAllBytes(Path.Combine(args[2], "regions-stamped.png"), Png.Encode(stamped.Resize(1024, 1024 * source.Height / source.Width)));
    return;
}

if (args.Length is 3 or 4 && args[0] == "islands")
{
    // Builds the UV island map of each texture of a model. With a source texture, draws clipped stamps on it.
    var ship = GltfLoader.Load(args[1], _ => null);
    Directory.CreateDirectory(args[2]);
    string? stem = args.Length == 4 ? Path.GetFileNameWithoutExtension(args[3]) : null;
    string? wanted = null;
    foreach (string key in ship.Materials.Where(m => !m.Blend).Select(m => m.TextureKey).Distinct())
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var map = IslandMap.Build(ship, p => p.Material?.TextureKey == key);
        int used = 0;
        var sizes = new int[map.Count + 1];
        for (int y = 0; y < map.Size; y++)
            for (int x = 0; x < map.Size; x++) { int id = map.IdAt(x, y); sizes[id]++; if (id != 0) used++; }
        int large = sizes.Skip(1).Count(n => n >= map.Size * map.Size / 1000);
        Console.WriteLine($"{key}: {map.Count} islands, {large} over 0.1% of the texture, {100.0 * used / (map.Size * map.Size):0.0}% used, {clock.ElapsedMilliseconds} ms");
        if (stem is not null && (stem.StartsWith(key, StringComparison.OrdinalIgnoreCase)) && (wanted is null || key.Length > wanted.Length)) wanted = key;
    }
    wanted ??= ship.Materials.Where(m => !m.Blend).Select(m => m.TextureKey).First();
    var islands = IslandMap.Build(ship, p => p.Material?.TextureKey == wanted);
    var picture = new PixelBuffer(islands.Size, islands.Size);
    for (int y = 0; y < islands.Size; y++)
    {
        for (int x = 0; x < islands.Size; x++)
        {
            int id = islands.IdAt(x, y), d = (y * islands.Size + x) * 4;
            uint h = (uint)id * 2654435761u;
            picture.Data[d] = id == 0 ? (byte)16 : (byte)(64 + (h & 0xBF));
            picture.Data[d + 1] = id == 0 ? (byte)16 : (byte)(64 + ((h >> 8) & 0xBF));
            picture.Data[d + 2] = id == 0 ? (byte)16 : (byte)(64 + ((h >> 16) & 0xBF));
            picture.Data[d + 3] = 255;
        }
    }
    File.WriteAllBytes(Path.Combine(args[2], "islands.png"), Png.Encode(picture));
    Console.WriteLine($"island picture: {wanted}");
    if (args.Length == 4)
    {
        var source = Dds.Decode(File.ReadAllBytes(args[3]));
        var emblem = new PixelBuffer(256, 256);
        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                int d = (y * 256 + x) * 4;
                bool disc = (x - 128) * (x - 128) + (y - 128) * (y - 128) < 120 * 120, bar = Math.Abs(y - 128) < 18 && Math.Abs(x - 128) < 90;
                emblem.Data[d] = (byte)(bar ? 30 : disc ? 40 : 255); emblem.Data[d + 1] = (byte)(bar ? 30 : disc ? 40 : 255);
                emblem.Data[d + 2] = (byte)(bar ? 30 : disc ? 210 : 255); emblem.Data[d + 3] = 255;
            }
        }
        var cut = Stamps.Cutout(emblem, true);
        var recipe = new SkinRecipe { Pattern = PatternKind.Dazzle, Blend = BlendMode.Tint, Opacity = 0 };
        recipe.Regions = PaintRegions.Detect(source);
        // A grid of stamps, so some sit across island borders.
        var stamps = new List<SkinStamp>();
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 6; i++) stamps.Add(new SkinStamp("emblem", (i + 0.5) / 6, (j + 0.5) / 4, 0.2));
        recipe.Stamps = stamps.ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var byIsland = SkinRenderer.Render(recipe, source.Width, source.Height, source, 1, stampImage: _ => cut, islands: islands);
        Console.WriteLine($"24 stamps clipped to islands: {clock.ElapsedMilliseconds} ms");
        recipe.Stamps = stamps.Select(s => s with { AcrossParts = true }).ToArray();
        var free = SkinRenderer.Render(recipe, source.Width, source.Height, source, 1, stampImage: _ => cut);
        int side = 1536;
        File.WriteAllBytes(Path.Combine(args[2], "stamps-by-island.png"), Png.Encode(byIsland.Resize(side, side * source.Height / source.Width)));
        File.WriteAllBytes(Path.Combine(args[2], "stamps-unclipped.png"), Png.Encode(free.Resize(side, side * source.Height / source.Width)));
    }
    return;
}

if (args.Length is 3 or 4 && args[0] == "glb")
{
    // Loads a binary glTF model and renders it with its own textures and with a generated skin on one texture.
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var ship = GltfLoader.Load(args[1], bytes =>
    {
        try
        {
            var decoded = Png.Decode(bytes);
            int longest = Math.Max(decoded.Width, decoded.Height);
            return longest <= 1024 ? decoded : decoded.Resize(decoded.Width * 1024 / longest, decoded.Height * 1024 / longest);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { return null; }
    });
    Console.WriteLine($"loaded in {watch.ElapsedMilliseconds} ms: {ship.Parts.Count} parts, {ship.TriangleCount} triangles, bounds {ship.Min} .. {ship.Max}");
    var materials = ship.Materials;
    Console.WriteLine($"{materials.Count} materials, {materials.Count(m => m.BaseColor is not null)} with base colour, {materials.Count(m => m.Normal is not null)} with normal map, " +
                      $"{materials.Count(m => m.MetallicRoughness is not null)} with metallic-roughness, {materials.Count(m => m.Blend)} blended");
    var keys = materials.Select(m => m.TextureKey).Distinct().ToList();
    Console.WriteLine($"{keys.Count} texture keys: {string.Join(", ", keys.Take(8))} ...");
    Console.WriteLine($"parts without normals: {ship.Parts.Count(p => p.Normals.Count == 0)}");
    Directory.CreateDirectory(args[2]);
    var plain = new SkinRecipe();
    var skin = SkinRenderer.Render(new SkinRecipe { Pattern = PatternKind.Dazzle, Scale = 0.6 }, 2048, 2048, null, 2);
    if (args.Length == 4)
    {
        // Optional source texture: paint the pattern on its hull paint only, as the app does after an import.
        var original = Dds.Decode(File.ReadAllBytes(args[3])).Resize(2048, 2048);
        var masked = new SkinRecipe { Pattern = PatternKind.Dazzle, Scale = 0.6, Plating = 0, RegionMask = true, Regions = PaintRegions.Detect(original) };
        skin = SkinRenderer.Render(masked, 2048, 2048, original, 2);
    }
    File.WriteAllBytes(Path.Combine(args[2], "glb-own.png"), Png.Encode(Rasterize(ship, skin, plain, 1800, 800, 35, 18)));
    File.WriteAllBytes(Path.Combine(args[2], "glb-skin.png"), Png.Encode(Rasterize(ship, skin, plain, 1800, 800, 35, 18, keys[0])));
    File.WriteAllBytes(Path.Combine(args[2], "glb-skin-side.png"), Png.Encode(Rasterize(ship, skin, plain, 1800, 520, 90, 2, keys[0])));
    Console.WriteLine($"rendered in {watch.ElapsedMilliseconds} ms total");
    return;
}

if (args.Length == 3 && args[0] == "meshes")
{
    // Lists the flags of the mesh list for a binary glTF model, writes the model without the hidden parts
    // (the armour model), the untextured parts, and the duplicates, and loads the written file again.
    static PixelBuffer? Tiny(byte[] bytes) => new(2, 2);
    byte[] file = File.ReadAllBytes(args[1]);
    var ship = GltfLoader.Parse(file, Tiny);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var meshes = MeshCleanup.Describe(ship);
    Console.WriteLine($"{meshes.Count} parts described in {watch.ElapsedMilliseconds} ms, {ship.Parts.Count(p => p.Hidden)} hidden at load");
    var lower = MeshCleanup.LowerLods(meshes);
    var duplicates = MeshCleanup.Duplicates(meshes);
    var untextured = MeshCleanup.Untextured(meshes);
    Console.WriteLine($"armour {meshes.Count(m => m.Armor)}, with a level of detail {meshes.Count(m => m.Lod is not null)}, lower levels {lower.Count}, "
        + $"duplicates {duplicates.Count}, overlapping {meshes.Count(m => m.Overlaps)}, untextured {untextured.Count}");
    foreach (var mesh in meshes.Where(m => MeshCleanup.Flags(m).Count > 0).Take(16))
        Console.WriteLine($"  {mesh.NodePath} | {mesh.Material} | {mesh.Triangles} triangles | {string.Join(", ", MeshCleanup.Flags(mesh))}");

    var hide = duplicates.Concat(untextured).Concat(meshes.Where(m => ship.Parts[m.Index].Hidden).Select(m => m.Index)).ToHashSet();
    watch.Restart();
    var cleaned = MeshCleanup.RemoveFromGlb(file, hide.Select(i => ship.Parts[i].Source!.Value));
    Console.WriteLine($"removed {cleaned.PrimitivesRemoved} primitives in {watch.ElapsedMilliseconds} ms, compacted {cleaned.Compacted}: "
        + $"{file.Length / 1048576.0:0.0} MB -> {cleaned.File.Length / 1048576.0:0.0} MB");
    Directory.CreateDirectory(args[2]);
    File.WriteAllBytes(Path.Combine(args[2], "cleaned.glb"), cleaned.File);
    File.WriteAllText(Path.Combine(args[2], "cleaned.removed.txt"),
        MeshCleanup.RemovedList(Path.GetFileName(args[1]), meshes.Where(m => hide.Contains(m.Index))));

    var again = GltfLoader.Parse(cleaned.File, Tiny);
    var kept = ship.Parts.Where((_, i) => !hide.Contains(i)).ToList();
    bool same = again.Parts.Count == kept.Count && again.TriangleCount == kept.Sum(p => p.TriangleCount)
        && again.Parts.Zip(kept).All(pair =>
            pair.First.NodePath == pair.Second.NodePath
            && pair.First.Positions.SequenceEqual(pair.Second.Positions) && pair.First.Uvs.SequenceEqual(pair.Second.Uvs)
            && pair.First.Indices.SequenceEqual(pair.Second.Indices) && pair.First.Material?.Name == pair.Second.Material?.Name
            && pair.First.Material?.BaseColorImage == pair.Second.Material?.BaseColorImage);
    Console.WriteLine($"loaded again: {again.Parts.Count} parts, {again.TriangleCount} triangles, {again.Materials.Count} materials; "
        + $"same geometry and materials as the kept parts: {same}");
    return;
}

if (args.Length == 3 && args[0] == "surfaces")
{
    // Check of the areas a model gives its textures: for each texture of the model, the parts of the ship its
    // pieces are drawn on, and a generated pattern on the areas found by colour alone and on the areas found with
    // the model. "demo" in place of a .glb file uses a generated ship whose hull sides, deck, and roofs share
    // one grey paint.
    Directory.CreateDirectory(args[2]);
    ShipModel ship;
    if (args[1] == "demo")
    {
        ship = DemoShip();
    }
    else
    {
        ship = GltfLoader.Load(args[1], bytes =>
        {
            try
            {
                var decoded = Png.Decode(bytes);
                int longest = Math.Max(decoded.Width, decoded.Height);
                return longest <= 2048 ? decoded : decoded.Resize(decoded.Width * 2048 / longest, decoded.Height * 2048 / longest);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { return null; }
        });
    }
    Console.WriteLine($"{ship.Parts.Count} parts, {ship.TriangleCount} triangles, bounds {ship.Min} .. {ship.Max}, "
        + $"waterline at {SurfaceMap.Waterline(ship.Min.Y, ship.Max.Y):0.###}");
    var sorted = SurfaceMap.Classify(ship);
    Console.WriteLine("triangles: " + string.Join(", ", sorted.Values.SelectMany(v => v).GroupBy(v => v).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));

    static Rgb Tone(ShipSurface surface) => surface switch
    {
        ShipSurface.HullSides => new Rgb(60, 130, 220),
        ShipSurface.Structures => new Rgb(240, 200, 60),
        ShipSurface.Decks => new Rgb(150, 100, 60),
        ShipSurface.Equipment => new Rgb(200, 70, 200),
        ShipSurface.Underwater => new Rgb(200, 50, 40),
        _ => new Rgb(30, 30, 30),
    };

    var byColor = new Dictionary<string, PixelBuffer>();
    var byModel = new Dictionary<string, PixelBuffer>();
    var parts = new Dictionary<string, PixelBuffer>();
    int number = 0;
    foreach (var material in ship.Materials.Where(m => !m.Blend && m.BaseColor is not null).GroupBy(m => m.TextureKey).Select(g => g.First()))
    {
        string key = material.TextureKey;
        var texture = material.BaseColor!;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var map = SurfaceMap.Build(ship, part => part.Material is { Blend: false } m && m.TextureKey == key);
        long built = clock.ElapsedMilliseconds;
        string file = $"{++number:00}-{string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'))}";
        Console.WriteLine($"\n{key}: {texture.Width} x {texture.Height}, map in {built} ms"
            + (map is null ? ", no triangles in the texture" : ": " + string.Join(", ", map.Surfaces.Select(v => $"{SurfaceMap.Name(v)} {map.Share(v) * 100:0}%"))));

        var plain = PaintRegions.Detect(texture);
        Console.WriteLine("  by colour:");
        foreach (var region in plain)
            Console.WriteLine($"    {ColorNames.Describe(region.Color),-28} {region.Color} {region.Share * 100,5:F1}% {(region.Paint ? "paint" : "keep")}");
        var recipe = new SkinRecipe { Pattern = PatternKind.Dazzle, Scale = 0.6, Plating = 0, RegionMask = true, Regions = plain };
        byColor[key] = SkinRenderer.Render(recipe, texture.Width, texture.Height, texture, 2);
        File.WriteAllBytes(Path.Combine(args[2], file + "-by-color.png"), Png.Encode(byColor[key]));
        if (map is null) continue;

        var named = PaintRegions.Detect(texture, map);
        Console.WriteLine("  with the model:");
        foreach (var region in named)
            Console.WriteLine($"    {region.Label,-28} {region.Color} {region.Share * 100,5:F1}% {(region.Paint ? "paint" : "keep")}");
        recipe.Regions = named;
        byModel[key] = SkinRenderer.Render(recipe, texture.Width, texture.Height, texture, 2, surfaces: map);
        File.WriteAllBytes(Path.Combine(args[2], file + "-by-model.png"), Png.Encode(byModel[key]));

        // The parts of the ship over the dimmed texture. Texture space the model does not use stays dark.
        var picture = new PixelBuffer(texture.Width, texture.Height);
        for (int y = 0; y < texture.Height; y++)
        {
            for (int x = 0; x < texture.Width; x++)
            {
                int o = (y * texture.Width + x) * 4;
                int cx = Math.Min(map.Size - 1, x * map.Size / texture.Width), cy = Math.Min(map.Size - 1, y * map.Size / texture.Height);
                var tone = map.Used(cx, cy) ? Tone(map.At(cx, cy)) : new Rgb(0, 0, 0);
                double keep = map.Used(cx, cy) ? 0.35 : 0.25;
                picture.Data[o] = (byte)(texture.Data[o] * keep + tone.B * (1 - keep) * (map.Used(cx, cy) ? 1 : 0));
                picture.Data[o + 1] = (byte)(texture.Data[o + 1] * keep + tone.G * (1 - keep) * (map.Used(cx, cy) ? 1 : 0));
                picture.Data[o + 2] = (byte)(texture.Data[o + 2] * keep + tone.R * (1 - keep) * (map.Used(cx, cy) ? 1 : 0));
                picture.Data[o + 3] = 255;
            }
        }
        parts[key] = picture;
        File.WriteAllBytes(Path.Combine(args[2], file + "-parts.png"), Png.Encode(picture));
        File.WriteAllBytes(Path.Combine(args[2], file + "-source.png"), Png.Encode(texture));
    }

    var none = new PixelBuffer(4, 4);
    var bare = new SkinRecipe();
    foreach (var (name, skins) in new[] { ("source", new Dictionary<string, PixelBuffer>()), ("parts", parts), ("by-color", byColor), ("by-model", byModel) })
    {
        File.WriteAllBytes(Path.Combine(args[2], $"ship-{name}-quarter.png"), Png.Encode(Rasterize(ship, none, bare, 1800, 800, 35, 18, skins: skins)));
        File.WriteAllBytes(Path.Combine(args[2], $"ship-{name}-top.png"), Png.Encode(Rasterize(ship, none, bare, 1800, 700, 60, 62, skins: skins)));
    }
    Console.WriteLine("\nblue: hull sides, yellow: superstructure, brown: decks, purple: guns and equipment, red: underwater hull");
    return;
}

if (args.Length is 3 or 4 && args[0] == "ship")
{
    // Whole-ship check: every colour texture of a folder that a built-in profile knows becomes a sheet, filled with
    // generated pattern images and stamps. Writes each sheet and, with a model, the ship seen from three sides.
    Directory.CreateDirectory(args[2]);
    var images = new Dictionary<string, PixelBuffer>
    {
        ["hull_pattern.png"] = Plaid(512, new Rgb(214, 96, 132), new Rgb(248, 214, 222), new Rgb(120, 40, 80)),
        ["deck_pattern.png"] = Plaid(384, new Rgb(96, 62, 44), new Rgb(150, 104, 70), new Rgb(60, 36, 28)),
        ["super_pattern.png"] = Plaid(448, new Rgb(84, 150, 190), new Rgb(232, 240, 244), new Rgb(30, 70, 120)),
        ["gun_pattern.png"] = Plaid(320, new Rgb(196, 160, 60), new Rgb(240, 226, 170), new Rgb(90, 70, 20)),
    };
    var emblem = new PixelBuffer(300, 400);
    for (int y = 0; y < 400; y++)
    {
        for (int x = 0; x < 300; x++)
        {
            double dx = x - 149.5, dy = y - 139.5;
            bool head = dx * dx + dy * dy < 90 * 90, body = y > 230 && Math.Abs(dx) < 110 - (y - 230) * 0.2, eye = Math.Abs(Math.Abs(dx) - 35) < 12 && Math.Abs(dy + 10) < 12;
            var c = eye ? new Rgb(20, 20, 30) : head ? new Rgb(250, 214, 180) : body ? new Rgb(40, 60, 160) : new Rgb(255, 255, 255);
            int o = (y * 300 + x) * 4;
            emblem.Data[o] = c.B; emblem.Data[o + 1] = c.G; emblem.Data[o + 2] = c.R; emblem.Data[o + 3] = 255;
        }
    }
    var cut = Stamps.Cutout(emblem, true);

    var recipe = new SkinRecipe { Name = "Whole ship" };
    var sources = new List<(SheetProfile Sheet, PixelBuffer Texture)>();
    foreach (string file in Directory.GetFiles(args[1]).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
    {
        if (SkinFiles.Classify(file) != SkinFileKind.Texture || GameTextureSet.LargestSibling(file) != file) continue;
        if (ShipProfiles.ForTexture(file) is not { } known) continue;
        var sheet = known.Ship.CreateSheet(recipe, known.Sheet, file);
        if (known.Sheet.StampFile is not null) sheet.Stamps = known.Sheet.Stamps.Select(p => p.ToStamp(known.Sheet.StampFile)).ToArray();
        if (sources.Count == 0)
        {
            recipe.SetSheet(0, sheet);
            recipe.Saturation = known.Ship.Saturation; recipe.Gamma = known.Ship.Gamma; recipe.Contrast = known.Ship.Contrast;
        }
        else
        {
            recipe.AddSheet(sheet);
        }
        sources.Add((known.Sheet, Dds.Decode(File.ReadAllBytes(file))));
    }
    // Give each slot its image, by the name of the slot.
    recipe.Images = recipe.Images.Select(slot =>
        slot with { Path = images.Keys.First(name => SkinFiles.PatternSlot([slot], name) == 0) }).ToArray();
    foreach (var (label, colour) in ShipProfiles.Lepanto.MatchColors(recipe, path => images[path]))
        Console.WriteLine($"colour from the patterns for {label}: {colour}");
    Console.WriteLine($"{recipe.SheetCount} sheets, {recipe.Images.Length} pattern images; saved file is {recipe.ToJson().Length} characters");

    var rendered = new Dictionary<string, PixelBuffer>();
    for (int i = 0; i < sources.Count; i++)
    {
        var (sheet, texture) = sources[i];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = SkinRenderer.Render(recipe.ForSheet(i), texture.Width, texture.Height, texture, 2, stampImage: _ => cut, fillImage: path => images.GetValueOrDefault(path));
        long full = clock.ElapsedMilliseconds;
        clock.Restart();
        int half = Math.Max(4, texture.Width / 4);
        SkinRenderer.Render(recipe.ForSheet(i), half, half * texture.Height / texture.Width, texture, 1, stampImage: _ => cut, fillImage: path => images.GetValueOrDefault(path));
        Console.WriteLine($"{sheet.Label}: {texture.Width} x {texture.Height}, {full} ms at full size, {clock.ElapsedMilliseconds} ms at a quarter");
        rendered[sheet.Stem] = result;
        int side = Math.Min(1536, texture.Width);
        File.WriteAllBytes(Path.Combine(args[2], $"sheet-{i}-{sheet.Stem}.png"), Png.Encode(result.Resize(side, side * texture.Height / texture.Width)));
    }

    if (args.Length == 4)
    {
        var ship = GltfLoader.Load(args[3], bytes =>
        {
            try
            {
                var decoded = Png.Decode(bytes);
                int longest = Math.Max(decoded.Width, decoded.Height);
                return longest <= 1024 ? decoded : decoded.Resize(decoded.Width * 1024 / longest, decoded.Height * 1024 / longest);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { return null; }
        });
        var skins = new Dictionary<string, PixelBuffer>();
        var keys = ship.Materials.Select(m => m.TextureKey).Distinct().ToList();
        foreach (var (stem, sheet) in rendered)
        {
            if (ModelCatalog.TextureKey(keys, stem + ".dds") is { } key)
                skins[key] = sheet.Width <= 2048 ? sheet : sheet.Resize(2048, 2048 * sheet.Height / sheet.Width);
        }
        Console.WriteLine($"model textures that take a sheet: {string.Join(", ", skins.Keys)}");
        var plain = new SkinRecipe();
        var none = new PixelBuffer(4, 4);
        File.WriteAllBytes(Path.Combine(args[2], "ship-quarter.png"), Png.Encode(Rasterize(ship, none, plain, 1800, 800, 35, 18, skins: skins)));
        File.WriteAllBytes(Path.Combine(args[2], "ship-side.png"), Png.Encode(Rasterize(ship, none, plain, 1800, 520, 90, 2, skins: skins)));
        File.WriteAllBytes(Path.Combine(args[2], "ship-top.png"), Png.Encode(Rasterize(ship, none, plain, 1800, 700, 60, 62, skins: skins)));
    }
    return;
}

if (args.Length >= 3 && args[0] == "mod")
{
    // Preview check for a ship mod folder: the hull models together and every other model alone, as the Models
    // page shows them, with the part files named after the output folder added. The first part of the first
    // hull model is hidden in a second set of pictures.
    var mod = ModelMod.Open(args[1]);
    Directory.CreateDirectory(args[2]);
    var edits = new ModelModEdits { Parts = args.Skip(3).Select(file => new AddedPart { File = file, Texture = PartTexture.Ship }).ToList() };
    var plain = new SkinRecipe();
    var none = new PixelBuffer(4, 4);
    var marker = new PixelBuffer(1, 1, [20, 150, 245, 255]);
    var seen = new HashSet<string>();
    foreach (var model in mod.Models)
    {
        var shown = mod.PreviewModels(model.Key);
        if (!seen.Add(string.Join('|', shown.Select(m => m.Key)))) continue;
        foreach (bool hide in (bool[])[false, true])
        {
            var first = shown.SelectMany(m => m.Parts.Select(p => (Model: m, Part: p))).FirstOrDefault();
            if (hide && first.Part is null) continue;
            edits.Hidden = hide ? [ModelModEdits.HiddenKey(first.Model.Key, first.Part.Name)] : [];
            var preview = mod.Preview(model.Key, edits, _ => null);
            // Meshes of part files in one colour, so their place shows.
            for (int i = 0; i < preview.Parts.Count; i++)
            {
                if (!preview.Parts[i].Added) continue;
                var mesh = preview.Parts[i].Mesh;
                var marked = new MeshPart(SurfaceKind.Textured) { Name = mesh.Name, Material = new PartMaterial { Name = "added", BaseColor = marker } };
                marked.Positions.AddRange(mesh.Positions); marked.Normals.AddRange(mesh.Normals); marked.Uvs.AddRange(mesh.Uvs); marked.Indices.AddRange(mesh.Indices);
                preview.Model.Parts[i] = marked;
            }
            string stem = (shown.Count > 1 ? "hull" : model.Name) + (hide ? "-hidden" : "");
            Console.WriteLine($"{stem}: {shown.Count} model(s), {preview.Parts.Count} meshes ({preview.Parts.Count(p => p.Added)} added, "
                + $"{preview.Model.Parts.Count(p => p.Hidden)} hidden), {preview.Model.VisibleTriangleCount:N0} triangles shown, "
                + FormattableString.Invariant($"bounds {preview.Model.Min} to {preview.Model.Max}"));
            foreach (string note in preview.Notes) Console.WriteLine("  " + note);
            if (preview.Model.VisibleTriangleCount == 0) continue;
            File.WriteAllBytes(Path.Combine(args[2], stem + "-quarter.png"), Png.Encode(Rasterize(preview.Model, none, plain, 1600, 800, 35, 18)));
            File.WriteAllBytes(Path.Combine(args[2], stem + "-side.png"), Png.Encode(Rasterize(preview.Model, none, plain, 1600, 600, 90, 2)));
            File.WriteAllBytes(Path.Combine(args[2], stem + "-top.png"), Png.Encode(Rasterize(preview.Model, none, plain, 1600, 600, 60, 62)));
        }
    }
    return;
}

string outDir = args.Length > 0 ? args[0] : "preview-out";
Directory.CreateDirectory(outDir);

foreach (var kind in Enum.GetValues<PatternKind>())
{
    var recipe = new SkinRecipe { Pattern = kind };
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var image = SkinRenderer.Render(recipe, 2048, 512, null, 3);
    Console.WriteLine($"{kind}: {sw.ElapsedMilliseconds} ms");
    File.WriteAllBytes(Path.Combine(outDir, $"pattern-{kind}.png"), Png.Encode(image));
}

var palettes = Palettes.All;
int index = 0;
foreach (var hull in Enum.GetValues<HullClass>())
{
    var recipe = new SkinRecipe { Hull = hull, Pattern = (PatternKind)(2 + index), Seed = 7 + index };
    var p = palettes[index * 3 % palettes.Count];
    recipe.Color1 = p.A; recipe.Color2 = p.B; recipe.Color3 = p.C; recipe.Color4 = p.D;
    var texture = SkinRenderer.Render(recipe, 2048, 512, null, 2);
    var model = ShipBuilder.Build(hull);
    Console.WriteLine($"{hull}: {model.TriangleCount} triangles, bounds {model.Min} .. {model.Max}");
    File.WriteAllBytes(Path.Combine(outDir, $"ship-{hull}.png"), Png.Encode(Rasterize(model, texture, recipe, 1400, 620, 35, 18)));
    File.WriteAllBytes(Path.Combine(outDir, $"ship-{hull}-side.png"), Png.Encode(Rasterize(model, texture, recipe, 1400, 420, 90, 2)));
    index++;
}

// A tiling test pattern: a ground colour with light bands and thin dark lines in both directions.
/// <summary>
/// A generated ship with a texture layout of its own, for the check of the areas: the cruiser hull of the app,
/// with its plating and deck on one texture and everything that stands on the deck on another. The hull sides,
/// the deck, the walls, and the roofs share one grey paint, so colour alone cannot tell them apart.
/// </summary>
static ShipModel DemoShip()
{
    var source = ShipBuilder.Build(HullClass.Cruiser);
    const int plating = 2 * 72 * 3 * 2, deckStrip = 144;
    float length = source.Max.X - source.Min.X, minY = source.Min.Y, maxY = source.Max.Y;
    float beam = Math.Max(Math.Abs(source.Min.Z), Math.Abs(source.Max.Z)) * 2;

    static float Lerp(float from, float to, float t) => from + (to - from) * Math.Clamp(t, 0f, 1f);
    var hullImage = new PixelBuffer(1024, 1024);
    var houseImage = new PixelBuffer(512, 512);
    var hullMaterial = new PartMaterial { Name = "Demo_Hull", BaseColorImage = "Demo_Hull", BaseColor = hullImage, Metallic = 0, Roughness = 0.7f };
    var houseMaterial = new PartMaterial { Name = "Demo_DeckHouse", BaseColorImage = "Demo_DeckHouse", BaseColor = houseImage, Metallic = 0, Roughness = 0.7f };
    var hull = new MeshPart(SurfaceKind.Textured) { Name = "Demo_Hull", Material = hullMaterial };
    var house = new MeshPart(SurfaceKind.Textured) { Name = "Demo_DeckHouse", Material = houseMaterial };
    // The plating ends at the highest point of the deck edge.
    float hullTop = 0;
    var camo = source.Parts.Single(p => p.Kind == SurfaceKind.Camo);
    for (int t = 0; t < plating * 3; t++) hullTop = Math.Max(hullTop, camo.Positions[camo.Indices[t] * 3 + 1]);

    foreach (var part in source.Parts)
    {
        for (int t = 0; t * 3 + 2 < part.Indices.Count; t++)
        {
            var p = new System.Numerics.Vector3[3];
            for (int k = 0; k < 3; k++)
            {
                int i = part.Indices[t * 3 + k];
                p[k] = new(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
            }
            var normal = System.Numerics.Vector3.Cross(p[1] - p[0], p[2] - p[0]);
            if (normal.Length() <= 0) continue;
            normal = System.Numerics.Vector3.Normalize(normal);
            var middle = (p[0] + p[1] + p[2]) / 3;
            bool transom = part.Kind is SurfaceKind.Camo or SurfaceKind.Antifoul && Math.Abs(normal.X) > 0.9f && middle.X < 0.02f * length;
            bool ofHull = part.Kind == SurfaceKind.Antifoul || (part.Kind == SurfaceKind.Camo && (t < plating || transom))
                || (part.Kind == SurfaceKind.Deck && t < deckStrip);
            var target = ofHull ? hull : house;
            int first = target.VertexCount;
            foreach (var corner in p)
            {
                float along = (corner.X - source.Min.X) / length, across = corner.Z / beam + 0.5f;
                float u, v;
                if (ofHull && part.Kind == SurfaceKind.Deck) (u, v) = (Lerp(0.02f, 0.98f, along), Lerp(0.54f, 0.76f, across));
                else if (ofHull && transom) (u, v) = (Lerp(0.02f, 0.14f, across), Lerp(0.95f, 0.80f, (corner.Y - minY) / (hullTop - minY)));
                else if (ofHull) (u, v) = (Lerp(0.02f, 0.98f, along), middle.Z >= 0
                    ? Lerp(0.25f, 0.03f, (corner.Y - minY) / (hullTop - minY)) : Lerp(0.50f, 0.28f, (corner.Y - minY) / (hullTop - minY)));
                else if (Math.Abs(normal.Y) >= Math.Max(Math.Abs(normal.X), Math.Abs(normal.Z))) (u, v) = (Lerp(0.02f, 0.98f, along), Lerp(0.74f, 0.97f, across));
                else if (Math.Abs(normal.Z) >= Math.Abs(normal.X)) (u, v) = (Lerp(0.02f, 0.98f, along), Lerp(0.40f, 0.03f, corner.Y / maxY));
                else (u, v) = (Lerp(0.02f, 0.30f, across), Lerp(0.70f, 0.45f, corner.Y / maxY));
                target.AddVertex(corner.X, corner.Y, corner.Z, u, v);
            }
            target.Indices.AddRange([first, first + 1, first + 2]);
        }
    }

    var grey = new Rgb(112, 136, 148);
    void Paint(PixelBuffer image, Func<double, double, Rgb> colour)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                var c = colour((x + 0.5) / image.Width, (y + 0.5) / image.Height);
                int o = (y * image.Width + x) * 4;
                image.Data[o] = c.B; image.Data[o + 1] = c.G; image.Data[o + 2] = c.R; image.Data[o + 3] = 255;
            }
        }
    }
    Rgb Plates(double u, double v, double every) =>
        u * every % 1 < 0.04 || v * every % 1 < 0.04 ? new Rgb((byte)(grey.R * 0.8), (byte)(grey.G * 0.8), (byte)(grey.B * 0.8)) : grey;
    // Height above the keel at a row of a piece of the texture whose top is the deck edge.
    Rgb Side(double u, double v, double top, double bottom)
    {
        double height = minY + (bottom - v) / (bottom - top) * (hullTop - minY);
        if (height < -0.4) return new Rgb(124, 43, 39);
        if (height < 0.7) return new Rgb(22, 22, 24);
        // Draft marks at the bow.
        if (u is > 0.90 and < 0.905 && height < 3.5) return new Rgb(232, 232, 228);
        return Plates(u, v, 24);
    }
    Paint(hullImage, (u, v) =>
        v is >= 0.02 and < 0.26 ? Side(u, v, 0.03, 0.25)
        : v is >= 0.27 and < 0.51 ? Side(u, v, 0.28, 0.50)
        : v is >= 0.53 and < 0.77 ? Plates(u, v, 24)
        : v is >= 0.79 and < 0.96 && u < 0.15 ? Side(u, v, 0.80, 0.95)
        : new Rgb(40, 42, 44));
    Paint(houseImage, (u, v) => v is >= 0.02 and < 0.41 || (v is >= 0.44 and < 0.71 && u < 0.31) || v is >= 0.73 and < 0.98 ? Plates(u, v, 16) : new Rgb(40, 42, 44));

    var model = new ShipModel { HasAuthoredUvs = true };
    model.Parts.Add(hull);
    model.Parts.Add(house);
    model.ComputeBounds();
    return model;
}

static PixelBuffer Plaid(int size, Rgb ground, Rgb light, Rgb line)
{
    var image = new PixelBuffer(size, size);
    for (int y = 0; y < size; y++)
    {
        for (int x = 0; x < size; x++)
        {
            double u = (double)x / size, v = (double)y / size;
            bool bandX = u * 4 % 1 < 0.35, bandY = v * 4 % 1 < 0.35;
            bool lineX = Math.Abs(u * 4 % 1 - 0.7) < 0.03, lineY = Math.Abs(v * 4 % 1 - 0.7) < 0.03;
            var c = lineX || lineY ? line : bandX && bandY ? light : bandX || bandY ? new Rgb((byte)((ground.R + light.R) / 2), (byte)((ground.G + light.G) / 2), (byte)((ground.B + light.B) / 2)) : ground;
            int o = (y * size + x) * 4;
            image.Data[o] = c.B; image.Data[o + 1] = c.G; image.Data[o + 2] = c.R; image.Data[o + 3] = 255;
        }
    }
    return image;
}

static PixelBuffer Rasterize(ShipModel model, PixelBuffer camo, SkinRecipe recipe, int width, int height, double yawDeg, double pitchDeg,
    string? skinKey = null, IReadOnlyDictionary<string, PixelBuffer>? skins = null)
{
    var image = new PixelBuffer(width, height);
    for (int i = 0; i < image.Data.Length; i += 4) { image.Data[i] = 58; image.Data[i + 1] = 44; image.Data[i + 2] = 34; image.Data[i + 3] = 255; }
    var depth = new double[width * height];
    Array.Fill(depth, double.MinValue);
    // Models whose long axis is Z are turned so the same camera angles apply.
    if (model.Max.Z - model.Min.Z > model.Max.X - model.Min.X) yawDeg -= 90;
    double yaw = yawDeg * Math.PI / 180, pitch = pitchDeg * Math.PI / 180;
    double cxm = (model.Min.X + model.Max.X) / 2, cym = (model.Min.Y + model.Max.Y) / 2, czm = (model.Min.Z + model.Max.Z) / 2;
    double extent = Math.Max(model.Max.X - model.Min.X, model.Max.Z - model.Min.Z);
    double scale = width * 0.92 / extent;

    (double X, double Y, double Z) Transform(float x, float y, float z)
    {
        double px = x - cxm, py = y - cym, pz = z - czm;
        double rx = px * Math.Sin(yaw) - pz * Math.Cos(yaw);
        double rz = px * Math.Cos(yaw) + pz * Math.Sin(yaw);
        double ry = py * Math.Cos(pitch) - rz * Math.Sin(pitch);
        double rd = py * Math.Sin(pitch) + rz * Math.Cos(pitch);
        return (width / 2.0 + rx * scale, height / 2.0 - ry * scale, rd);
    }

    foreach (var part in model.Parts)
    {
        if (part.Hidden || part.Material is { Blend: true }) continue;
        var own = part.Kind != SurfaceKind.Textured ? null
            : skins is not null && skins.TryGetValue(part.Material!.TextureKey, out var sheet) ? sheet
            : part.Material!.TextureKey == skinKey ? camo : part.Material.BaseColor;
        for (int t = 0; t < part.Indices.Count; t += 3)
        {
            int ia = part.Indices[t], ib = part.Indices[t + 1], ic = part.Indices[t + 2];
            var a = Transform(part.Positions[ia * 3], part.Positions[ia * 3 + 1], part.Positions[ia * 3 + 2]);
            var b = Transform(part.Positions[ib * 3], part.Positions[ib * 3 + 1], part.Positions[ib * 3 + 2]);
            var c = Transform(part.Positions[ic * 3], part.Positions[ic * 3 + 1], part.Positions[ic * 3 + 2]);
            double nx = (b.Y - a.Y) * (c.Z - a.Z) - (b.Z - a.Z) * (c.Y - a.Y);
            double ny = (b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z);
            double nz = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl < 1e-12) continue;
            double light = 0.35 + 0.65 * Math.Abs((nx * 0.3 - ny * 0.75 + nz * 0.55) / nl);
            double area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (Math.Abs(area) < 1e-9) continue;
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))), x1 = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))), y1 = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    double w0 = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    double w1 = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    double d = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                    int di = y * width + x;
                    if (d <= depth[di]) continue;
                    depth[di] = d;
                    double r, g, bl;
                    if (part.Kind == SurfaceKind.Camo || own is not null)
                    {
                        var texture = own ?? camo;
                        double u = w0 * part.Uvs[ia * 2] + w1 * part.Uvs[ib * 2] + w2 * part.Uvs[ic * 2];
                        double v = w0 * part.Uvs[ia * 2 + 1] + w1 * part.Uvs[ib * 2 + 1] + w2 * part.Uvs[ic * 2 + 1];
                        int tx = (int)((u - Math.Floor(u)) * texture.Width) % texture.Width, ty = (int)((v - Math.Floor(v)) * texture.Height) % texture.Height;
                        int ti = (ty * texture.Width + tx) * 4;
                        bl = texture.Data[ti]; g = texture.Data[ti + 1]; r = texture.Data[ti + 2];
                    }
                    else if (part.Kind == SurfaceKind.Textured) { r = g = bl = 128; }
                    else if (part.Kind == SurfaceKind.Deck) { r = recipe.DeckColor.R; g = recipe.DeckColor.G; bl = recipe.DeckColor.B; }
                    else if (part.Kind == SurfaceKind.Antifoul) { r = 120; g = 40; bl = 36; }
                    else { r = 52; g = 56; bl = 60; }
                    image.Data[di * 4] = (byte)(bl * light); image.Data[di * 4 + 1] = (byte)(g * light); image.Data[di * 4 + 2] = (byte)(r * light);
                }
            }
        }
    }
    return image;
}
