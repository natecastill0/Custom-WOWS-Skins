using System.Buffers.Binary;
using System.Text;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public sealed class GamePackagesTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "wos-packages-" + Guid.NewGuid().ToString("N"));
    private string IndexFolder => Path.Combine(_temp, "bin", "1234567", "idx");
    private string PackageFolder => Path.Combine(_temp, "res_packages");
    private string Out => Path.Combine(_temp, "out");

    private const string Bow = "content/gameplay/usa/ship/battleship/ASB001_Test_1945/ASB001_Test_1945_Bow.geometry";
    private const string Stern = "content/gameplay/usa/ship/battleship/ASB001_Test_1945/ASB001_Test_1945_Stern.geometry";
    private const string Gun = "content/gameplay/usa/gun/main/AGM001_Test/AGM001_Test.geometry";
    private const string Texture = "content/gameplay/usa/ship/battleship/ASB001_Test_1945/textures/ASB001_Test_1945_a.dds";
    private const string Stored = "content/gameplay/japan/ship/cruiser/JSC001_Test_1940/JSC001_Test_1940.geometry.raw";

    public GamePackagesTests()
    {
        Directory.CreateDirectory(IndexFolder);
        Directory.CreateDirectory(PackageFolder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private static byte[] Bytes(int seed, int count)
    {
        var data = new byte[count];
        // Repeats, so that deflating makes it smaller.
        for (int i = 0; i < count; i++) data[i] = (byte)(seed + i / 7 % 13);
        return data;
    }

    private static List<(string Path, byte[] Data)> Files() =>
    [
        (Bow, Bytes(1, 4000)),
        (Stern, Bytes(2, 2500)),
        (Gun, Bytes(3, 900)),
        (Texture, Bytes(4, 1200)),
        (Stored, Bytes(5, 300)),
    ];

    private GamePackages Game(bool legacy = false, Func<string, bool>? wanted = null)
    {
        byte[] index = PackageWriter.Write(Path.Combine(PackageFolder, "ships_0001.pkg"), Files(), legacy);
        File.WriteAllBytes(Path.Combine(IndexFolder, "ships.idx"), index);
        return GamePackages.Open(IndexFolder, PackageFolder, wanted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_layouts_of_the_index_give_the_paths_and_the_bytes(bool legacy)
    {
        var game = Game(legacy);

        Assert.Empty(game.Faults);
        Assert.Equal(Files().Select(f => f.Path).Order(StringComparer.Ordinal), game.Files.Select(f => f.Path));
        foreach (var (path, data) in Files())
        {
            var file = game.Files.Single(f => f.Path == path);
            Assert.Equal("ships_0001.pkg", file.Package);
            Assert.Equal(data.Length, file.UnpackedSize);
            Assert.Equal(!path.EndsWith(".raw"), file.IsCompressed);
            Assert.Equal(data, game.Read(file));
        }
        Assert.True(game.Files.Single(f => f.Path == Bow).Size < 4000);
        Assert.Equal(300, game.Files.Single(f => f.Path == Stored).Size);
    }

    [Fact]
    public void Indexes_in_both_layouts_with_shared_folders_give_all_their_files()
    {
        string other = "content/gameplay/japan/ship/cruiser/JSC001_Test_1940/JSC001_Test_1940.geometry";
        string beside = "content/gameplay/usa/ship/battleship/ASB001_Test_1945/ASB001_Test_1945_MidFront.geometry";
        File.WriteAllBytes(Path.Combine(IndexFolder, "old.idx"),
            PackageWriter.Write(Path.Combine(PackageFolder, "old_0001.pkg"), [(other, Bytes(6, 700)), (beside, Bytes(7, 800))], legacy: true));

        var game = Game(wanted: GamePackages.IsShipGeometry);

        Assert.Empty(game.Faults);
        Assert.Equal(new[] { other, Bow, beside, Stern }.Order(StringComparer.Ordinal), game.Files.Select(f => f.Path));
        Assert.Equal(Bytes(6, 700), game.Read(game.Files.Single(f => f.Path == other)));
        Assert.Equal(Bytes(7, 800), game.Read(game.Files.Single(f => f.Path == beside)));
        Assert.Equal(Bytes(1, 4000), game.Read(game.Files.Single(f => f.Path == Bow)));
        Assert.Equal("old_0001.pkg", game.Files.Single(f => f.Path == beside).Package);
        Assert.Equal("ships_0001.pkg", game.Files.Single(f => f.Path == Bow).Package);
    }

    [Fact]
    public void Ship_geometry_is_the_geometry_in_the_ship_folder_of_a_nation()
    {
        Assert.True(GamePackages.IsShipGeometry(Bow));
        Assert.True(GamePackages.IsShipGeometry("content/gameplay/USA/Ship/destroyer/ASD001/ASD001.GEOMETRY"));
        Assert.False(GamePackages.IsShipGeometry(Gun));
        Assert.False(GamePackages.IsShipGeometry(Texture));
        Assert.False(GamePackages.IsShipGeometry("content/gameplay/usa/ship.geometry"));
        Assert.False(GamePackages.IsShipGeometry("spaces/01_map/ship/models.geometry"));
        Assert.True(GamePackages.IsGameplayGeometry(Gun));
        Assert.False(GamePackages.IsGameplayGeometry("spaces/01_map/models.geometry"));
    }

    [Fact]
    public void A_filter_keeps_only_the_wanted_files()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);

        Assert.Equal([Bow, Stern], game.Files.Select(f => f.Path));
    }

    [Fact]
    public void An_index_that_is_not_one_is_listed_and_the_others_are_read()
    {
        File.WriteAllBytes(Path.Combine(IndexFolder, "broken.idx"), Encoding.ASCII.GetBytes("this is not an index file of the game at all"));
        byte[] unknown = PackageWriter.Write(Path.Combine(PackageFolder, "other.pkg"), [("a/b.geometry", Bytes(1, 10))]);
        BinaryPrimitives.WriteUInt32LittleEndian(unknown.AsSpan(4), 0x03000000);
        File.WriteAllBytes(Path.Combine(IndexFolder, "future.idx"), unknown);

        var game = Game();

        Assert.Equal(5, game.Files.Count);
        Assert.Equal(2, game.Faults.Count);
        Assert.Contains(game.Faults, f => f.StartsWith("broken.idx: ") && f.Contains("ISFP"));
        Assert.Contains(game.Faults, f => f.StartsWith("future.idx: ") && f.Contains("0x03000000"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cut_off_index_is_refused(bool legacy)
    {
        byte[] index = PackageWriter.Write(Path.Combine(PackageFolder, "p.pkg"), Files(), legacy);

        for (int length = 0; length < index.Length; length += 37)
        {
            byte[] cut = index[..length];
            try
            {
                // A cut inside the names leaves an index that reads, with shorter names.
                PackageIndex.Parse(cut);
            }
            catch (InvalidDataException)
            {
            }
        }
        Assert.Throws<InvalidDataException>(() => PackageIndex.Parse(index[..40]));
    }

    [Fact]
    public void Pointers_out_of_the_index_are_refused()
    {
        byte[] index = PackageWriter.Write(Path.Combine(PackageFolder, "p.pkg"), Files());
        BinaryPrimitives.WriteUInt64LittleEndian(index.AsSpan(32), ulong.MaxValue);
        Assert.Throws<InvalidDataException>(() => PackageIndex.Parse(index));

        index = PackageWriter.Write(Path.Combine(PackageFolder, "p.pkg"), Files());
        BinaryPrimitives.WriteUInt32LittleEndian(index.AsSpan(16), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => PackageIndex.Parse(index));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/../../b.geometry")]
    [InlineData("C:")]
    [InlineData("bad\u0001name")]
    [InlineData("")]
    public void A_name_that_leads_out_of_a_folder_is_left_out(string name)
    {
        var index = Index(
            [new(1, PackageIndex.RootParent, "content"), new(2, 1, name), new(3, 2, "inside.geometry"), new(4, 1, name), new(5, 1, "kept.geometry")],
            [Location(3), Location(4), Location(5)],
            "p.pkg");

        Assert.Equal(["content/kept.geometry"], GamePackages.Combine([index]).Select(f => f.Path));
    }

    [Theory]
    [InlineData("../p.pkg")]
    [InlineData("sub/p.pkg")]
    [InlineData("C:\\p.pkg")]
    public void A_package_name_with_a_folder_is_left_out(string package)
    {
        var index = Index([new(1, PackageIndex.RootParent, "a.geometry")], [Location(1)], package);

        Assert.Empty(GamePackages.Combine([index]));
    }

    [Fact]
    public void A_loop_of_parents_and_a_missing_parent_are_left_out()
    {
        var index = Index(
            [new(1, 2, "x"), new(2, 1, "y"), new(3, 1, "loop.geometry"), new(4, 99, "orphan.geometry"), new(5, PackageIndex.RootParent, "top.geometry")],
            [Location(3), Location(4), Location(5)],
            "p.pkg");

        Assert.Equal(["top.geometry"], GamePackages.Combine([index]).Select(f => f.Path));
    }

    [Fact]
    public void A_later_index_replaces_the_entry_of_an_earlier_one()
    {
        var first = Index([new(1, PackageIndex.RootParent, "a.geometry")], [new(1, 7, 0, 10, 10, 1, 0)], "old.pkg");
        var second = Index([new(1, PackageIndex.RootParent, "a.geometry")], [new(1, 8, 64, 20, 20, 2, 0)], "new.pkg", volume: 8);

        var file = Assert.Single(GamePackages.Combine([first, second]));
        Assert.Equal(("new.pkg", 64L, 20), (file.Package, file.Offset, file.Size));
    }

    [Fact]
    public void A_file_that_reaches_past_the_end_of_its_package_is_refused()
    {
        var game = Game();
        var bow = game.Files.Single(f => f.Path == Bow);

        Assert.Throws<InvalidDataException>(() => game.Read(bow with { Offset = new FileInfo(Path.Combine(PackageFolder, bow.Package)).Length - 3 }));
        Assert.Throws<FileNotFoundException>(() => game.Read(bow with { Package = "missing.pkg" }));
    }

    [Fact]
    public void Extract_writes_the_files_under_their_game_paths()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        var seen = new List<PackageExportProgress>();

        var result = PackageExport.Extract(game, game.Files, Out, new Collect(seen));

        Assert.Equal((2, 0, 6500L, false), (result.Written, result.Unchanged, result.Bytes, result.Cancelled));
        Assert.Empty(result.Failed);
        Assert.Empty(result.SizeDiffers);
        Assert.Equal(Bytes(1, 4000), File.ReadAllBytes(Path.Combine(Out, Bow.Replace('/', Path.DirectorySeparatorChar))));
        Assert.Equal(Bytes(2, 2500), File.ReadAllBytes(Path.Combine(Out, Stern.Replace('/', Path.DirectorySeparatorChar))));
        Assert.Empty(Directory.EnumerateFiles(Out, "*.part", SearchOption.AllDirectories));
        Assert.Equal([Bow, Stern, ""], seen.Select(p => p.Path));
        Assert.Equal((2, 2), (seen[^1].Done, seen[^1].Total));
    }

    [Fact]
    public void A_second_run_leaves_unchanged_files_and_writes_the_changed_and_the_missing()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        PackageExport.Extract(game, game.Files, Out);
        Assert.Equal(2, PackageExport.CountUnchanged(game.Files, Out));
        string bow = Path.Combine(Out, Bow.Replace('/', Path.DirectorySeparatorChar));
        string stern = Path.Combine(Out, Stern.Replace('/', Path.DirectorySeparatorChar));
        DateTime stamp = File.GetLastWriteTimeUtc(bow);

        var again = PackageExport.Extract(game, game.Files, Out);
        Assert.Equal((0, 2), (again.Written, again.Unchanged));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(bow));

        // The game changed one file, and the other one was deleted from the folder.
        var files = Files();
        files[0] = (Bow, Bytes(9, 4100));
        File.WriteAllBytes(Path.Combine(IndexFolder, "ships.idx"), PackageWriter.Write(Path.Combine(PackageFolder, "ships_0001.pkg"), files));
        game = GamePackages.Open(IndexFolder, PackageFolder, GamePackages.IsShipGeometry);
        File.Delete(stern);
        Assert.Equal(0, PackageExport.CountUnchanged(game.Files, Out));

        var third = PackageExport.Extract(game, game.Files, Out);
        Assert.Equal((2, 0), (third.Written, third.Unchanged));
        Assert.Equal(Bytes(9, 4100), File.ReadAllBytes(bow));
        Assert.Equal(Bytes(2, 2500), File.ReadAllBytes(stern));
    }

    [Fact]
    public void A_file_that_fails_is_listed_and_the_run_goes_on()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        var files = new List<PackedFile> { game.Files[0] with { Package = "missing.pkg" }, game.Files[1] };

        var result = PackageExport.Extract(game, files, Out);

        Assert.Equal(1, result.Written);
        string failed = Assert.Single(result.Failed);
        Assert.StartsWith(Bow + ": ", failed);
        Assert.False(File.Exists(Path.Combine(Out, Bow.Replace('/', Path.DirectorySeparatorChar))));
        Assert.Equal(1, PackageExport.CountUnchanged(files, Out));
    }

    [Fact]
    public void A_file_with_another_size_than_the_index_states_is_written_and_listed()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        var files = new List<PackedFile> { game.Files[0] with { UnpackedSize = 3999 } };

        var result = PackageExport.Extract(game, files, Out);

        Assert.Equal(1, result.Written);
        Assert.Equal($"{Bow}: 4000 bytes, the index states 3999", Assert.Single(result.SizeDiffers));
        Assert.Equal(0, PackageExport.CountUnchanged(files, Out));
    }

    [Fact]
    public void A_stopped_run_keeps_what_it_wrote()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        using var stop = new CancellationTokenSource();

        // Stopped while the first file is under way: that file is finished, the next one is not started.
        var result = PackageExport.Extract(game, game.Files, Out, new Collect([], after: 0, stop), stop.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(1, result.Written);
        Assert.Equal(1, PackageExport.CountUnchanged(game.Files, Out));
        var rest = PackageExport.Extract(game, game.Files, Out);
        Assert.Equal((1, 1, false), (rest.Written, rest.Unchanged, rest.Cancelled));
    }

    [Fact]
    public void A_list_that_cannot_be_read_counts_as_empty()
    {
        var game = Game(wanted: GamePackages.IsShipGeometry);
        PackageExport.Extract(game, game.Files, Out);
        File.WriteAllText(Path.Combine(Out, PackageExport.ListName), "{ not json");

        Assert.Equal(0, PackageExport.CountUnchanged(game.Files, Out));
        Assert.Equal(2, PackageExport.Extract(game, game.Files, Out).Written);
        Assert.Equal(2, PackageExport.CountUnchanged(game.Files, Out));
    }

    private static PackageIndex.Location Location(ulong entry) => new(entry, 7, 0, 4, 4, 0, 0);

    /// <summary>An index with the given tables, by way of the bytes of a written one.</summary>
    private static PackageIndex Index(PackageIndex.Entry[] entries, PackageIndex.Location[] locations, string package, ulong volume = 7)
    {
        var names = entries.Select(e => Encoding.UTF8.GetBytes(e.Name + "\0")).ToList();
        int entryTable = 56, nameTable = entryTable + entries.Length * 32, locationTable = nameTable + names.Sum(n => n.Length);
        int volumeTable = locationTable + locations.Length * 48;
        byte[] packageName = Encoding.UTF8.GetBytes(package + "\0");
        var data = new byte[volumeTable + 24 + packageName.Length];
        var span = data.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, PackageIndex.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], PackageIndex.CurrentVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)entries.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)locations.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(span[32..], (ulong)(entryTable - 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span[40..], (ulong)(locationTable - 16));
        BinaryPrimitives.WriteUInt64LittleEndian(span[48..], (ulong)(volumeTable - 16));
        int nameAt = nameTable;
        for (int i = 0; i < entries.Length; i++)
        {
            int at = entryTable + i * 32;
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 8)..], (ulong)(nameAt - at));
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 16)..], entries[i].Id);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 24)..], entries[i].Parent);
            names[i].CopyTo(span[nameAt..]);
            nameAt += names[i].Length;
        }
        for (int i = 0; i < locations.Length; i++)
        {
            int at = locationTable + i * 48;
            BinaryPrimitives.WriteUInt64LittleEndian(span[at..], locations[i].Entry);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 8)..], locations[i].Volume);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 16)..], (ulong)locations[i].Offset);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 24)..], locations[i].Compression);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 32)..], (uint)locations[i].Size);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 36)..], locations[i].Checksum);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 40)..], (uint)locations[i].UnpackedSize);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(span[(volumeTable + 8)..], 24);
        BinaryPrimitives.WriteUInt64LittleEndian(span[(volumeTable + 16)..], volume);
        packageName.CopyTo(span[(volumeTable + 24)..]);
        return PackageIndex.Parse(data);
    }

    /// <summary>Takes progress on the calling thread, and stops the run after a number of files.</summary>
    private sealed class Collect(List<PackageExportProgress> seen, int after = int.MaxValue, CancellationTokenSource? stop = null) : IProgress<PackageExportProgress>
    {
        public void Report(PackageExportProgress value)
        {
            seen.Add(value);
            if (value.Done >= after) stop?.Cancel();
        }
    }
}
